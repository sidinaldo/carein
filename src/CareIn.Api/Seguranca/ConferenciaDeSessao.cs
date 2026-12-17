using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace CareIn.Api.Seguranca;

/// <summary>===================== O TOKEN AINDA VALE? =====================
///
/// Assinatura e validade não bastam: um token de 12 horas continuaria abrindo a clínica depois de a
/// pessoa ser desativada ou mudar de papel. A cada requisição conferimos, contra o banco:
///
///   • o token TEM clínica e usuário (sem eles, recusa e LOGA — nunca segue "vazio");
///   • o usuário existe NAQUELA clínica, está ativo, e a clínica está ativa;
///   • a versão de sessão do token é a do banco (ela sobe quando o acesso muda).
///
/// A resposta fica 30 s em memória para não custar uma consulta por requisição; quem muda o acesso
/// chama <see cref="Esquecer"/> e a mudança vale na hora.
/// ======================================================================</summary>
public sealed class ConferenciaDeSessao(CareInDbContext db, IMemoryCache cache) : IEsquecerSessao
{
    public static readonly TimeSpan Guarda = TimeSpan.FromSeconds(30);

    /// <summary>A chave em `HttpContext.Items` onde ficam as exceções de permissão da sessão
    /// conferida — o `ContextoClinicaHttp` e a política de rota leem dali, sem outra ida ao banco.</summary>
    public const string ItemExcecoes = "carein.excecoes";

    private sealed record Estado(long ClinicaId, int Versao, bool Ativo,
        IReadOnlyDictionary<Permissao, bool>? Excecoes);

    public async Task<bool> ValeAsync(long usuarioId, long clinicaId, int versao, CancellationToken ct) =>
        await ConferirAsync(usuarioId, clinicaId, versao, ct) is not null;

    /// <summary>Nulo = a sessão não vale. Senão, a sessão vale, com as exceções da pessoa (que podem
    /// ser nulas: sem exceção nenhuma).</summary>
    private async Task<Estado?> ConferirAsync(long usuarioId, long clinicaId, int versao, CancellationToken ct)
    {
        if (!cache.TryGetValue(Chave(usuarioId), out Estado? estado))
        {
            // Sem clínica no contexto ainda (é isto que a estabelece): filtro explícito por id.
            var basico = await db.Usuarios.IgnoreQueryFilters().AsNoTracking()
                .Where(u => u.Id == usuarioId)
                .Select(u => new { u.ClinicaId, u.VersaoSessao, Ativo = u.Ativo && u.Clinica.Ativa && u.SenhaHash != null })
                .FirstOrDefaultAsync(ct);
            if (basico is not null)
            {
                var linhas = await db.PermissoesDeUsuario.IgnoreQueryFilters().AsNoTracking()
                    .Where(p => p.UsuarioId == usuarioId && p.ClinicaId == basico.ClinicaId)
                    .Select(p => new { p.Permissao, p.Concedida })
                    .ToListAsync(ct);
                // Nome que não existe mais é ignorado: linha órfã não derruba o login.
                var excecoes = linhas
                    .Select(l => (Gesto: Permissoes.DoNomeDaApi(l.Permissao), l.Concedida))
                    .Where(l => l.Gesto is not null)
                    .ToDictionary(l => l.Gesto!.Value, l => l.Concedida);
                estado = new Estado(basico.ClinicaId, basico.VersaoSessao, basico.Ativo,
                    excecoes.Count == 0 ? null : excecoes);
                cache.Set(Chave(usuarioId), estado, Guarda);
            }
        }

        return estado is not null && estado.Ativo && estado.ClinicaId == clinicaId && estado.Versao == versao
            ? estado : null;
    }

    public void Esquecer(long usuarioId) => cache.Remove(Chave(usuarioId));

    private static string Chave(long usuarioId) => $"sessao:{usuarioId}";

    public static async Task AoValidarTokenAsync(TokenValidatedContext ctx)
    {
        var log = ctx.HttpContext.RequestServices.GetRequiredService<ILogger<ConferenciaDeSessao>>();
        var usuario = ClaimsDoToken.UsuarioDe(ctx.Principal);
        var clinica = ClaimsDoToken.ClinicaDe(ctx.Principal);
        var versao = ClaimsDoToken.VersaoSessaoDe(ctx.Principal);

        if (usuario == 0 || clinica == 0 || versao is null || ClaimsDoToken.PapelDe(ctx.Principal) is null)
        {
            log.LogWarning("Token assinado mas sem clínica, usuário, papel ou versão: recusado.");
            ctx.Fail("Token sem clínica.");
            return;
        }

        var conferencia = ctx.HttpContext.RequestServices.GetRequiredService<ConferenciaDeSessao>();
        var estado = await conferencia.ConferirAsync(usuario, clinica, versao.Value, ctx.HttpContext.RequestAborted);
        if (estado is null)
        {
            log.LogInformation("Sessão encerrada (acesso mudou) para o usuário {Usuario}.", usuario);
            ctx.Fail("Sessão encerrada.");
            return;
        }
        if (estado.Excecoes is not null) ctx.HttpContext.Items[ItemExcecoes] = estado.Excecoes;
    }
}
