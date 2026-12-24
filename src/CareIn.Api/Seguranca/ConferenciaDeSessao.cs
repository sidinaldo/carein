using CareIn.Api.AoVivo;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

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
/// chama <see cref="Esquecer"/> ou <see cref="Encerrar"/> e a mudança vale na hora.
/// ======================================================================</summary>
public sealed class ConferenciaDeSessao(CareInDbContext db, GuardaDeSessoes guarda, RegistroDeConexoes conexoes) : IEsquecerSessao
{
    /// <summary>A chave em `HttpContext.Items` onde ficam as exceções de permissão da sessão
    /// conferida — o `ContextoClinicaHttp` e a política de rota leem dali, sem outra ida ao banco.</summary>
    public const string ItemExcecoes = "carein.excecoes";

    /// <summary>Onde fica o motivo do fim da sessão até o 401 ser escrito.</summary>
    private const string ItemFim = "carein.fim-de-sessao";

    internal sealed record Estado(long ClinicaId, int Versao, bool Ativo,
        IReadOnlyDictionary<Permissao, bool>? Excecoes);

    public async Task<bool> ValeAsync(long usuarioId, long clinicaId, int versao, CancellationToken ct) =>
        await ConferirAsync(usuarioId, clinicaId, versao, ct) is not null;

    /// <summary>Nulo = a sessão não vale. Senão, a sessão vale, com as exceções da pessoa (que podem
    /// ser nulas: sem exceção nenhuma).</summary>
    private async Task<Estado?> ConferirAsync(long usuarioId, long clinicaId, int versao, CancellationToken ct)
    {
        if (!guarda.TryObter(usuarioId, out var estado, out var senha))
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
                guarda.Guardar(usuarioId, estado, senha);
            }
        }

        return estado is not null && estado.Ativo && estado.ClinicaId == clinicaId && estado.Versao == versao
            ? estado : null;
    }

    public void Esquecer(long usuarioId) => guarda.Esquecer(usuarioId);

    public void Encerrar(long usuarioId, int versaoAtual)
    {
        guarda.Esquecer(usuarioId);
        conexoes.Cortar(usuarioId, versaoAtual);
    }

    /// <summary>Por que a sessão desta versão acabou. Sem linha própria (login de antes desta tabela), a
    /// versão seguinte ter nascido de um login diz que foi ele. Nulo = não sabemos.</summary>
    private async Task<MotivoFimSessao?> MotivoDoFimAsync(long usuarioId, long clinicaId, int versao, CancellationToken ct)
    {
        var linhas = await db.Sessoes.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.UsuarioId == usuarioId && s.ClinicaId == clinicaId && (s.Versao == versao || s.Versao == versao + 1))
            .Select(s => new { s.Versao, s.Motivo }).ToListAsync(ct);
        var propria = linhas.FirstOrDefault(l => l.Versao == versao);
        if (propria is not null) return propria.Motivo;
        return linhas.Count > 0 ? MotivoFimSessao.OutroLogin : null;
    }

    /// <summary>O corpo do 401: `{ erro, motivo }`. Só um token com assinatura nossa chega a ter motivo;
    /// token inventado ou ausente recebe a frase genérica.</summary>
    public static async Task AoRecusarAsync(JwtBearerChallengeContext ctx)
    {
        if (ctx.Response.HasStarted) return;
        var motivo = ctx.AuthenticateFailure is SecurityTokenExpiredException ? MotivoFimSessao.Expirou
            : ctx.HttpContext.Items.TryGetValue(ItemFim, out var m) ? m as MotivoFimSessao? : null;
        ctx.HandleResponse();
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        ctx.Response.Headers.WWWAuthenticate = JwtBearerDefaults.AuthenticationScheme;
        await ctx.Response.WriteAsJsonAsync(new
        {
            erro = motivo switch
            {
                MotivoFimSessao.OutroLogin => "Sua sessão foi encerrada porque este login entrou em outro lugar. Se não foi você, entre de novo e troque a senha.",
                MotivoFimSessao.SenhaTrocada => "Sua sessão foi encerrada porque a senha foi trocada. Entre com a nova senha.",
                MotivoFimSessao.AcessoAlterado => "Sua sessão foi encerrada porque o seu acesso foi alterado. Entre de novo.",
                MotivoFimSessao.Expirou => "Sua sessão passou do tempo limite. Entre de novo.",
                _ => "Sua sessão foi encerrada. Entre de novo."
            },
            motivo = motivo is { } x ? MotivosFimSessao.Texto(x) : null
        });
    }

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
            ctx.HttpContext.Items[ItemFim] = await conferencia.MotivoDoFimAsync(usuario, clinica, versao.Value, ctx.HttpContext.RequestAborted);
            ctx.Fail("Sessão encerrada.");
            return;
        }
        if (estado.Excecoes is not null) ctx.HttpContext.Items[ItemExcecoes] = estado.Excecoes;
    }
}
