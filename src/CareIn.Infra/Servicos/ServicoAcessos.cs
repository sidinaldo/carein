using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>O histórico de acessos: cada login (quando, de que IP e navegador, como acabou), cada
/// tentativa recusada numa conta da clínica e cada link de nova senha (quem gerou, quando foi usado), do mais novo para o mais antigo. Tudo pelo filtro global:
/// a clínica do token.</summary>
public sealed class ServicoAcessos(CareInDbContext db, IContextoClinica contexto, TimeProvider relogio) : IServicoAcessos
{
    public const int PorPagina = 50;
    private const int UltimaPagina = 100;
    private const string AlvoInativo = "inativo";
    /// <summary>Como a clínica conhece o operador (link sem `CriadoPor`).</summary>
    private const string Suporte = "suporte do CareIn";

    public async Task<HistoricoDeAcessos> HistoricoAsync(long? usuarioId, int pagina, int? versaoAtual, CancellationToken ct)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;
        var pular = (Math.Clamp(pagina, 1, UltimaPagina) - 1) * PorPagina;
        var ate = pular + PorPagina + 1; // um a mais: diz se tem próxima

        var pessoas = await db.Usuarios.AsNoTracking().OrderBy(u => u.Nome)
            .Select(u => new PessoaDoHistorico(u.Id, u.Nome)).ToListAsync(ct);
        var nomes = pessoas.ToDictionary(p => p.Id, p => p.Nome);

        var sessoes = await db.Sessoes.AsNoTracking()
            .Where(s => usuarioId == null || s.UsuarioId == usuarioId)
            .OrderByDescending(s => s.InicioEm).ThenByDescending(s => s.Id).Take(ate).ToListAsync(ct);
        var recusas = await db.EventosAcesso.AsNoTracking()
            .Where(e => e.UsuarioId != null && (usuarioId == null || e.UsuarioId == usuarioId)
                        && (e.Acao == AcoesTrilha.LoginFalhou || e.Acao == AcoesTrilha.LoginBloqueado))
            .OrderByDescending(e => e.Quando).ThenByDescending(e => e.Id).Take(ate).ToListAsync(ct);

        var links = db.LinksNovaSenha.AsNoTracking().Where(l => usuarioId == null || l.UsuarioId == usuarioId);
        var gerados = await links.OrderByDescending(l => l.CriadoEm).ThenByDescending(l => l.Id).Take(ate).ToListAsync(ct);
        var usados = await links.Where(l => l.UsadoEm != null).OrderByDescending(l => l.UsadoEm).ThenByDescending(l => l.Id).Take(ate).ToListAsync(ct);

        var tudo = sessoes.Select(s =>
            {
                var (situacao, texto, fim) = Situacao(s, agora);
                return new AcessoDto($"s{s.Id}", s.UsuarioId, nomes[s.UsuarioId], s.InicioEm, s.Navegador, s.Ip,
                    situacao, texto, fim, s.UsuarioId == contexto.UsuarioId && s.Versao == versaoAtual);
            })
            .Concat(recusas.Select(e =>
            {
                var inativo = e.Alvo == AlvoInativo;
                var (situacao, texto) = inativo ? ("desativado", "Não entrou: o acesso está desativado ou sem senha criada")
                    : e.Acao == AcoesTrilha.LoginBloqueado
                        ? ("bloqueado", $"Não entrou: login travado por {(int)PoliticaLogin.Bloqueio.TotalMinutes} minutos após senhas erradas seguidas")
                        : ("senha_errada", "Não entrou: senha errada");
                return new AcessoDto($"t{e.Id}", e.UsuarioId!.Value, nomes[e.UsuarioId.Value], e.Quando, inativo ? null : e.Alvo, e.Ip,
                    situacao, texto, null, false);
            }))
            .Concat(gerados.Select(l =>
            {
                var (texto, fim) = SituacaoDoLink(l, agora);
                // O IP do operador fica no banco, para auditoria: não é uma conexão da clínica.
                var doOperador = l.CriadoPor is null;
                return new AcessoDto($"g{l.Id}", l.UsuarioId, nomes[l.UsuarioId], l.CriadoEm,
                    doOperador ? "Painel do CareIn" : l.CriadoNavegador, doOperador ? null : l.CriadoIp,
                    "link_gerado", $"Link de nova senha gerado {(l.CriadoPor is { } quem ? $"por {nomes[quem]}" : $"pelo {Suporte}")}: {texto}", fim, false);
            }))
            .Concat(usados.Select(l => new AcessoDto($"u{l.Id}", l.UsuarioId, nomes[l.UsuarioId], l.UsadoEm!.Value, l.UsadoNavegador, l.UsadoIp,
                "link_usado", $"Senha nova criada pelo link que {(l.CriadoPor is { } quem ? nomes[quem] : $"o {Suporte}")} gerou", null, false)))
            .OrderByDescending(a => a.Quando).Skip(pular).Take(PorPagina + 1).ToList();

        return new HistoricoDeAcessos(tudo.Take(PorPagina).ToList(), tudo.Count > PorPagina && pagina < UltimaPagina, pessoas);
    }

    private static (string Texto, DateTime? Fim) SituacaoDoLink(LinkNovaSenha l, DateTime agora) =>
        l.UsadoEm is { } usado ? ("usado", usado)
        : l.CanceladoEm is { } cancelado && cancelado < l.ExpiraEm ? ("cancelado sem uso", cancelado)
        : l.ExpiraEm <= agora ? ("venceu sem uso", l.ExpiraEm)
        : ("aguardando a pessoa usar", null);

    private static (string, string, DateTime?) Situacao(SessaoAcesso s, DateTime agora) => s.Motivo switch
    {
        null when s.ExpiraEm > agora => ("aberta", "Aberta agora", null),
        null or MotivoFimSessao.Expirou => ("expirou", "Encerrada pelo tempo limite", s.EncerradaEm ?? s.ExpiraEm),
        MotivoFimSessao.OutroLogin => ("outro_login", "Encerrada: este login entrou em outro lugar", s.EncerradaEm),
        MotivoFimSessao.Saiu => ("saiu", "Saiu do CareIn", s.EncerradaEm),
        MotivoFimSessao.SenhaTrocada => ("senha_trocada", "Encerrada: a senha foi trocada", s.EncerradaEm),
        _ => ("acesso_alterado", "Encerrada: o acesso foi alterado", s.EncerradaEm)
    };
}
