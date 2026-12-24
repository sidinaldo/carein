using System.Security.Cryptography;
using System.Text;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>===================== A EQUIPE DA CLÍNICA =====================
///
/// Tudo passa pelo filtro global: id de outra clínica não é encontrado (404), igual a inexistente.
/// A rota já exige `GerenciarEquipe` (indelegável: só o dono); os serviços conferem de novo os casos
/// que nenhuma política resolve — o último dono, o próprio acesso, o gesto indelegável.
///
/// Mudou o ACESSO de alguém (papel, desativação)? `VersaoSessao` sobe e os logins abertos dela caem.
/// Mudou só uma EXCEÇÃO? A sessão continua; o cache da conferência é apagado e o gesto vale na
/// próxima requisição.
/// ==============================================================</summary>
public sealed class ServicoEquipe(
    CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, IEsquecerSessao sessoes) : IServicoEquipe
{
    public static readonly TimeSpan ValidadeConvite = TimeSpan.FromDays(7);

    /// <summary>Quem só cuida dos cadastros precisa do nome e da situação para ligar o profissional ao
    /// login: não recebe e-mail, último acesso nem convite dos colegas.</summary>
    public async Task<IReadOnlyList<MembroEquipe>> ListarAsync(CancellationToken ct)
    {
        var membros = (await db.Usuarios.AsNoTracking().OrderBy(u => u.Nome).ToListAsync(ct)).Select(Dto);
        if (!contexto.Pode(Permissao.GerenciarEquipe))
            membros = membros.Select(m => m with { Email = null, UltimoAcessoEm = null, ConviteExpiraEm = null });
        return membros.ToList();
    }

    public async Task<MembroEquipe> ObterAsync(long id, CancellationToken ct) =>
        Dto(await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct)
            ?? throw new NaoEncontradoException());

    public async Task<MembroEquipe> CriarAsync(NovoMembro novo, CancellationToken ct)
    {
        var email = Validacao.Email(novo.Email);
        var usuario = new Usuario
        {
            // Sem ClinicaId: a guarda do DbContext preenche com a do contexto.
            Nome = Validacao.Nome(novo.Nome),
            Email = email,
            Papel = Validacao.Papel(novo.Papel),
            SenhaHash = HashSenha.Gerar(Validacao.Senha(novo.SenhaInicial)),
            CriadoEm = Agora
        };
        await GarantirEmailLivreAsync(email, ct);

        db.Usuarios.Add(usuario);
        await db.SaveChangesAsync(ct);
        Trilha(AcoesTrilha.UsuarioCriado, $"usuario:{usuario.Id}");
        await db.SaveChangesAsync(ct);
        return Dto(usuario);
    }

    // ==================================================================== convite
    /// <summary>A pessoa entra SEM senha: quem convidou recebe o link (o token, uma vez só) e o
    /// entrega; a pessoa escolhe a própria senha no aceite. Até lá, o login a trata como inexistente.</summary>
    public async Task<ConviteGerado> ConvidarAsync(NovoConvite novo, CancellationToken ct)
    {
        var email = Validacao.Email(novo.Email);
        var usuario = new Usuario
        {
            Nome = Validacao.Nome(novo.Nome),
            Email = email,
            Papel = Validacao.Papel(novo.Papel),
            CriadoEm = Agora
        };
        await GarantirEmailLivreAsync(email, ct);

        var token = NovoToken(usuario);
        db.Usuarios.Add(usuario);
        await db.SaveChangesAsync(ct);
        Trilha(AcoesTrilha.ConviteCriado, $"usuario:{usuario.Id}:{Papeis.Texto(usuario.Papel)}");
        await db.SaveChangesAsync(ct);
        return new ConviteGerado(usuario.Id, token, usuario.ConviteExpiraEm!.Value);
    }

    /// <summary>Um link novo (o antigo deixa de valer). Só para convite não aceito.</summary>
    public async Task<ConviteGerado> RenovarConviteAsync(long id, CancellationToken ct)
    {
        var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw new NaoEncontradoException();
        if (!usuario.ConvitePendente)
            throw new RegraDeNegocioException("Esta pessoa já aceitou o convite.", conflito: true);

        var token = NovoToken(usuario);
        Trilha(AcoesTrilha.ConviteCriado, $"usuario:{usuario.Id}:renovado");
        await db.SaveChangesAsync(ct);
        return new ConviteGerado(usuario.Id, token, usuario.ConviteExpiraEm!.Value);
    }

    private string NovoToken(Usuario usuario) => NovoConvite(usuario, Agora);

    internal static string NovoConvite(Usuario usuario, DateTime agora)
    {
        var token = TokenAleatorio();
        usuario.ConviteHash = HashDoToken(token);
        usuario.ConviteExpiraEm = agora.Add(ValidadeConvite);
        return token;
    }

    /// <summary>256 bits de acaso, no alfabeto que cabe numa URL.</summary>
    internal static string TokenAleatorio() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>SHA-256 basta (o token tem 256 bits de acaso; não há senha a proteger de dicionário).</summary>
    public static string HashDoToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    // ==================================================================== papel e acesso
    public async Task<MembroEquipe> MudarPapelAsync(long id, NovoPapel novo, CancellationToken ct)
    {
        var papel = Validacao.Papel(novo.Papel);
        var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Id == id, ct)
                      ?? throw new NaoEncontradoException();

        if (usuario.Papel == papel) return Dto(usuario);
        if (usuario.Papel == PapelUsuario.Dono) await GarantirOutroDonoAsync(id, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        usuario.Papel = papel;
        await Sessoes.SubirVersaoAsync(db, usuario, MotivoFimSessao.AcessoAlterado, Agora, ct);
        Trilha(AcoesTrilha.PapelAlterado, $"usuario:{usuario.Id}:{Papeis.Texto(papel)}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        sessoes.Encerrar(usuario.Id, usuario.VersaoSessao);
        return Dto(usuario);
    }

    public async Task<MembroEquipe> AlterarAtivoAsync(long id, AlteracaoAtivo alteracao, CancellationToken ct)
    {
        var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw new NaoEncontradoException();
        if (usuario.Ativo == alteracao.Ativo) return Dto(usuario);

        if (!alteracao.Ativo)
        {
            if (usuario.Id == contexto.UsuarioId)
                throw new RegraDeNegocioException("Você não pode desativar o próprio acesso.", conflito: true);
            if (usuario.Papel == PapelUsuario.Dono) await GarantirOutroDonoAsync(id, ct);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        usuario.Ativo = alteracao.Ativo;
        await Sessoes.SubirVersaoAsync(db, usuario, MotivoFimSessao.AcessoAlterado, Agora, ct);
        Trilha(alteracao.Ativo ? AcoesTrilha.UsuarioReativado : AcoesTrilha.UsuarioDesativado, $"usuario:{usuario.Id}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        sessoes.Encerrar(usuario.Id, usuario.VersaoSessao);
        return Dto(usuario);
    }

    private async Task GarantirOutroDonoAsync(long id, CancellationToken ct)
    {
        if (!await db.Usuarios.AnyAsync(u => u.Id != id && u.Ativo && u.SenhaHash != null && u.Papel == PapelUsuario.Dono, ct))
            throw new RegraDeNegocioException(
                "A clínica ficaria sem dono. Promova outra pessoa a dono antes.", conflito: true);
    }

    // ==================================================================== exceções de permissão
    public async Task<PermissoesDoMembro> PermissoesAsync(long id, CancellationToken ct)
    {
        var usuario = await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct)
                      ?? throw new NaoEncontradoException();
        return await PermissoesDtoAsync(usuario, ct);
    }

    public async Task<PermissoesDoMembro> AlterarPermissaoAsync(long id, AlteracaoPermissao alteracao, CancellationToken ct)
    {
        var usuario = await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct)
                      ?? throw new NaoEncontradoException();
        var gesto = Permissoes.DoNomeDaApi(alteracao.Permissao?.Trim())
                    ?? throw new RegraDeNegocioException("Permissão desconhecida.");
        if (usuario.Papel == PapelUsuario.Dono)
            throw new RegraDeNegocioException("O dono já pode tudo; não há o que ligar ou desligar para ele.");
        if (!Permissoes.Delegaveis.Contains(gesto))
            throw new RegraDeNegocioException("Esta permissão é só do dono e não se entrega por pessoa.");

        var nome = Permissoes.NaApi(gesto);
        var linha = await db.PermissoesDeUsuario.FirstOrDefaultAsync(p => p.UsuarioId == id && p.Permissao == nome, ct);
        // Igual ao papel = sem exceção: não guarda linha que não muda nada.
        var concedida = alteracao.Concedida;
        if (concedida == Permissoes.Pode(usuario.Papel, gesto)) concedida = null;

        if (concedida is null)
        {
            if (linha is not null) db.PermissoesDeUsuario.Remove(linha);
        }
        else if (linha is null)
        {
            db.PermissoesDeUsuario.Add(new UsuarioPermissao
            {
                UsuarioId = id, Permissao = nome, Concedida = concedida.Value, CriadoEm = Agora,
                CriadoPor = contexto.UsuarioId == 0 ? null : contexto.UsuarioId
            });
        }
        else linha.Concedida = concedida.Value;

        Trilha(AcoesTrilha.PermissaoAlterada,
            $"usuario:{id}:{nome}:{(concedida is null ? "papel" : concedida.Value ? "ligada" : "desligada")}");
        await db.SaveChangesAsync(ct);
        sessoes.Esquecer(id);
        return await PermissoesDtoAsync(usuario, ct);
    }

    private async Task<PermissoesDoMembro> PermissoesDtoAsync(Usuario usuario, CancellationToken ct)
    {
        var excecoes = (await db.PermissoesDeUsuario.AsNoTracking().Where(p => p.UsuarioId == usuario.Id)
                .Select(p => new { p.Permissao, p.Concedida }).ToListAsync(ct))
            .Select(l => (Gesto: Permissoes.DoNomeDaApi(l.Permissao), l.Concedida))
            .Where(l => l.Gesto is not null)
            .ToDictionary(l => l.Gesto!.Value, l => l.Concedida);

        var gestos = Permissoes.Delegaveis.Select(g => new GestoDaPessoa(
            Permissoes.NaApi(g),
            Permissoes.Pode(usuario.Papel, g),
            Permissoes.Pode(usuario.Papel, g, excecoes),
            usuario.Papel == PapelUsuario.Dono ? null : excecoes.TryGetValue(g, out var c) ? c : null)).ToList();
        return new PermissoesDoMembro(usuario.Id, Papeis.Texto(usuario.Papel), usuario.Papel != PapelUsuario.Dono, gestos);
    }

    // ====================================================================
    private DateTime Agora => relogio.GetUtcNow().UtcDateTime;

    private async Task GarantirEmailLivreAsync(string email, CancellationToken ct)
    {
        // O e-mail é único no sistema todo (é ele que acha a clínica no login).
        if (await db.Usuarios.IgnoreQueryFilters().AnyAsync(u => u.Email == email, ct))
            throw new RegraDeNegocioException("Este e-mail já tem acesso ao CareIn.", conflito: true);
    }

    private void Trilha(string acao, string alvo) =>
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId == 0 ? null : contexto.UsuarioId, acao, alvo);

    private MembroEquipe Dto(Usuario u) =>
        new(u.Id, u.Nome, u.Email, Papeis.Texto(u.Papel), u.Ativo, u.UltimoAcessoEm, Situacao(u),
            u.ConvitePendente ? u.ConviteExpiraEm : null);

    private string Situacao(Usuario u) =>
        !u.Ativo ? "inativo"
        : !u.ConvitePendente ? "ativo"
        : u.ConviteExpiraEm > Agora ? "convite_pendente" : "convite_expirado";
}
