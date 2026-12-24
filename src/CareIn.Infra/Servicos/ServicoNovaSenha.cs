using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>===================== ESQUECI A SENHA, PELO DONO =====================
///
/// O dono GERA o link (rota de `GerenciarEquipe`, dentro da clínica do token) e entrega à pessoa; ela o
/// USA sem login, e aí não há clínica no contexto: o link é achado pelo hash, com `IgnoreQueryFilters`.
/// Usar troca a senha, destrava o login e encerra a sessão aberta da pessoa.
///
/// Gerar, usar e encerrar sessão travam primeiro a linha do usuário, sempre nessa ordem.
/// ======================================================================</summary>
public sealed class ServicoNovaSenha(CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, IEsquecerSessao sessoes)
    : IServicoNovaSenha
{
    public static readonly TimeSpan Validade = TimeSpan.FromHours(1);

    /// <summary>Uma frase só para inexistente, usado, cancelado e vencido: quem tem um link velho não
    /// descobre nada sobre a conta.</summary>
    private const string Invalido = "Este link não vale mais: ele já foi usado, foi trocado por outro ou passou do prazo. Peça um novo ao dono da clínica.";

    private DateTime Agora => relogio.GetUtcNow().UtcDateTime;

    public async Task<LinkNovaSenhaGerado> GerarAsync(long usuarioId, string? ip, string? navegador, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await TravarAsync(usuarioId, ct);
        var usuario = await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == usuarioId, ct) ?? throw new NaoEncontradoException();
        if (usuario.Id == contexto.UsuarioId)
            throw new RegraDeNegocioException("Para trocar a sua própria senha, use Minha conta.", conflito: true);
        if (usuario.ConvitePendente)
            throw new RegraDeNegocioException("Esta pessoa ainda não criou a primeira senha: gere um novo link de convite.", conflito: true);
        if (!usuario.Ativo)
            throw new RegraDeNegocioException("Esta pessoa está desativada. Reative o acesso antes de gerar o link.", conflito: true);

        await Sessoes.CancelarLinksDeSenhaAsync(db, usuario, Agora, ct);
        var token = ServicoEquipe.TokenAleatorio();
        var link = new LinkNovaSenha
        {
            UsuarioId = usuario.Id, TokenHash = ServicoEquipe.HashDoToken(token), CriadoPor = contexto.UsuarioId,
            CriadoEm = Agora, CriadoIp = ip, CriadoNavegador = navegador, ExpiraEm = Agora + Validade
        };
        db.LinksNovaSenha.Add(link);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.LinkNovaSenhaGerado, $"usuario:{usuario.Id}", ip);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new LinkNovaSenhaGerado(usuario.Id, token, link.ExpiraEm);
    }

    public async Task<NovaSenhaParaCriar> ObterAsync(string? token, CancellationToken ct)
    {
        var (_, usuario) = await AcharAsync(token, ct);
        return new NovaSenhaParaCriar(usuario.Nome, usuario.Email, usuario.Clinica.Nome);
    }

    public async Task UsarAsync(string? token, string? senha, string? ip, string? navegador, CancellationToken ct)
    {
        var (link, usuario) = await AcharAsync(token, ct);
        // Conferida antes de gastar o link: senha curta não obriga a pedir outro.
        var hash = HashSenha.Gerar(Validacao.Senha(senha));

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await TravarAsync(usuario.Id, ct);
        var agora = Agora;
        // O UPDATE condicional é o uso único: de dois cliques no mesmo instante, só um passa.
        var usou = await db.LinksNovaSenha.IgnoreQueryFilters()
            .Where(l => l.Id == link.Id && l.ClinicaId == link.ClinicaId && l.UsadoEm == null && l.CanceladoEm == null && l.ExpiraEm > agora)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.UsadoEm, agora).SetProperty(l => l.UsadoIp, ip)
                .SetProperty(l => l.UsadoNavegador, navegador), ct);
        if (usou == 0) throw new NaoEncontradoException(Invalido);

        usuario.SenhaHash = hash;
        usuario.FalhasLogin = 0;
        usuario.BloqueadoAte = null;
        await Sessoes.SubirVersaoAsync(db, usuario, MotivoFimSessao.SenhaTrocada, agora, ct);
        ServicoTrilha.Registrar(db, relogio, usuario.ClinicaId, usuario.Id, AcoesTrilha.LinkNovaSenhaUsado, navegador, ip);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        sessoes.Encerrar(usuario.Id, usuario.VersaoSessao);
    }

    private Task<int> TravarAsync(long usuarioId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM usuarios WHERE id = {usuarioId} FOR UPDATE", ct);

    private async Task<(LinkNovaSenha Link, Usuario Usuario)> AcharAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 100) throw new NaoEncontradoException(Invalido);
        var hash = ServicoEquipe.HashDoToken(token.Trim());
        var agora = Agora;
        var link = await db.LinksNovaSenha.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(l => l.TokenHash == hash && l.UsadoEm == null && l.CanceladoEm == null && l.ExpiraEm > agora, ct);
        if (link is null) throw new NaoEncontradoException(Invalido);
        var usuario = await db.Usuarios.IgnoreQueryFilters().Include(u => u.Clinica)
            .FirstAsync(u => u.Id == link.UsuarioId && u.ClinicaId == link.ClinicaId, ct);
        if (!usuario.Ativo || !usuario.Clinica.Ativa) throw new NaoEncontradoException(Invalido);
        return (link, usuario);
    }
}
