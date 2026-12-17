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

    private sealed record Estado(long ClinicaId, int Versao, bool Ativo);

    public async Task<bool> ValeAsync(long usuarioId, long clinicaId, int versao, CancellationToken ct)
    {
        if (!cache.TryGetValue(Chave(usuarioId), out Estado? estado))
        {
            // Sem clínica no contexto ainda (é isto que a estabelece): filtro explícito por id.
            estado = await db.Usuarios.IgnoreQueryFilters().AsNoTracking()
                .Where(u => u.Id == usuarioId)
                .Select(u => new Estado(u.ClinicaId, u.VersaoSessao, u.Ativo && u.Clinica.Ativa))
                .FirstOrDefaultAsync(ct);
            if (estado is not null) cache.Set(Chave(usuarioId), estado, Guarda);
        }

        return estado is not null && estado.Ativo && estado.ClinicaId == clinicaId && estado.Versao == versao;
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
        if (!await conferencia.ValeAsync(usuario, clinica, versao.Value, ctx.HttpContext.RequestAborted))
        {
            log.LogInformation("Sessão encerrada (acesso mudou) para o usuário {Usuario}.", usuario);
            ctx.Fail("Sessão encerrada.");
        }
    }
}
