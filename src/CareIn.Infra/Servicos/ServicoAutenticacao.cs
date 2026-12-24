using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CareIn.Infra.Servicos;

public sealed class ServicoAutenticacao(
    CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, IEsquecerSessao sessoes, ILogger<ServicoAutenticacao> log)
    : IServicoAutenticacao
{
    /// <summary>O login acontece SEM clínica no contexto — é justamente ele que descobre a clínica.
    /// Por isso a consulta usa `IgnoreQueryFilters()` com o filtro explícito por e-mail, e a trilha
    /// é gravada com a clínica explícita do usuário encontrado.</summary>
    public async Task<RespostaLogin> EntrarAsync(PedidoLogin pedido, OrigemDoAcesso origem, CancellationToken ct)
    {
        var ip = origem.Ip;
        var email = pedido.Email?.Trim().ToLowerInvariant() ?? "";
        var agora = relogio.GetUtcNow().UtcDateTime;

        var usuario = string.IsNullOrEmpty(email) ? null : await db.Usuarios
            .IgnoreQueryFilters()
            .Include(u => u.Clinica)
            .FirstOrDefaultAsync(u => u.Email == email, ct);

        if (usuario is null || !usuario.Ativo || !usuario.Clinica.Ativa || usuario.SenhaHash is null)
        {
            // Gasta o mesmo tempo de PBKDF2: a resposta não pode denunciar se a conta existe.
            HashSenha.Confere(pedido.Senha ?? "", PoliticaLogin.HashDummy);
            log.LogInformation("Login recusado (conta inexistente ou inativa): {Email}",
                PoliticaLogin.MascararEmail(email));
            if (usuario is not null)
            {
                ServicoTrilha.Registrar(db, relogio, usuario.ClinicaId, usuario.Id, AcoesTrilha.LoginFalhou, "inativo", ip);
                await db.SaveChangesAsync(ct);
            }
            return new RespostaLogin(ResultadoLogin.CredenciaisInvalidas);
        }

        if (usuario.BloqueadoAte is { } ate && ate > agora)
        {
            HashSenha.Confere(pedido.Senha ?? "", PoliticaLogin.HashDummy);
            log.LogWarning("Login em conta bloqueada: {Email}", PoliticaLogin.MascararEmail(email));
            ServicoTrilha.Registrar(db, relogio, usuario.ClinicaId, usuario.Id, AcoesTrilha.LoginBloqueado, origem.Navegador, ip);
            await db.SaveChangesAsync(ct);
            return new RespostaLogin(ResultadoLogin.Bloqueado);
        }

        if (!HashSenha.Confere(pedido.Senha ?? "", usuario.SenhaHash))
        {
            usuario.FalhasLogin++;
            if (usuario.FalhasLogin >= PoliticaLogin.MaxFalhasConsecutivas)
            {
                usuario.BloqueadoAte = agora + PoliticaLogin.Bloqueio;
                usuario.FalhasLogin = 0;
                log.LogWarning("Conta bloqueada por falhas seguidas: {Email}", PoliticaLogin.MascararEmail(email));
            }
            ServicoTrilha.Registrar(db, relogio, usuario.ClinicaId, usuario.Id, AcoesTrilha.LoginFalhou, origem.Navegador, ip);
            await db.SaveChangesAsync(ct);
            return new RespostaLogin(ResultadoLogin.CredenciaisInvalidas);
        }

        // UM LOGIN, UMA SESSÃO: entrar aqui encerra a sessão aberta em qualquer outro navegador. A versão
        // sobe com a linha do usuário travada: dois logins no mesmo instante saem com versões diferentes,
        // e só o último vale.
        var senhaConferida = usuario.SenhaHash;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var encerradas = await Sessoes.SubirVersaoAsync(db, usuario, MotivoFimSessao.OutroLogin, agora, ct);
        // Com a linha travada, relê: a senha ou o acesso podem ter mudado enquanto o hash era conferido.
        await db.Entry(usuario).ReloadAsync(ct);
        if (!usuario.Ativo || usuario.SenhaHash != senhaConferida)
        {
            await tx.RollbackAsync(ct);
            return new RespostaLogin(ResultadoLogin.CredenciaisInvalidas);
        }
        usuario.FalhasLogin = 0;
        usuario.BloqueadoAte = null;
        usuario.UltimoAcessoEm = agora;
        db.Sessoes.Add(new SessaoAcesso
        {
            ClinicaId = usuario.ClinicaId, UsuarioId = usuario.Id, Versao = usuario.VersaoSessao,
            InicioEm = agora, ExpiraEm = agora + origem.Validade, Navegador = origem.Navegador,
            Ip = ip is { Length: > 64 } ? ip[..64] : ip
        });
        if (encerradas > 0)
            ServicoTrilha.Registrar(db, relogio, usuario.ClinicaId, usuario.Id, AcoesTrilha.SessaoSubstituida, origem.Navegador, ip);
        ServicoTrilha.Registrar(db, relogio, usuario.ClinicaId, usuario.Id, AcoesTrilha.LoginOk, origem.Navegador, ip);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        sessoes.Encerrar(usuario.Id, usuario.VersaoSessao);

        // Sem clínica no contexto: as exceções da pessoa, pela clínica dela, explícita.
        var excecoes = (await db.PermissoesDeUsuario.IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.UsuarioId == usuario.Id && p.ClinicaId == usuario.ClinicaId)
                .Select(p => new { p.Permissao, p.Concedida }).ToListAsync(ct))
            .Select(l => (Gesto: Permissoes.DoNomeDaApi(l.Permissao), l.Concedida))
            .Where(l => l.Gesto is not null)
            .ToDictionary(l => l.Gesto!.Value, l => l.Concedida);

        return new RespostaLogin(ResultadoLogin.Ok, new UsuarioAutenticado(
            usuario.Id, usuario.ClinicaId, usuario.Nome, usuario.Email, usuario.Papel, usuario.VersaoSessao,
            Resumo(usuario.Clinica), Permissoes.NaApiPara(usuario.Papel, excecoes)));
    }

    public async Task<UsuarioLogado> EuAsync(CancellationToken ct)
    {
        // Filtrado: o usuário do token só é achado dentro da clínica do token.
        var usuario = await db.Usuarios.AsNoTracking().Include(u => u.Clinica)
                          .FirstOrDefaultAsync(u => u.Id == contexto.UsuarioId, ct)
                      ?? throw new NaoEncontradoException();
        return new UsuarioLogado(usuario.Id, usuario.Nome, usuario.Email, Papeis.Texto(usuario.Papel),
            Resumo(usuario.Clinica), Permissoes.NaApiPara(usuario.Papel, contexto.ExcecoesDePermissao));
    }

    public async Task SairAsync(int versao, string? ip, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Id == contexto.UsuarioId, ct) ?? throw new NaoEncontradoException();
        // Só a sessão que pediu: um "Sair" atrasado não derruba quem acabou de entrar em outro lugar.
        if (await Sessoes.SubirVersaoAsync(db, usuario, MotivoFimSessao.Saiu, Agora, ct, soSeVersao: versao) < 0) return;
        ServicoTrilha.Registrar(db, relogio, usuario.ClinicaId, usuario.Id, AcoesTrilha.Logout, null, ip);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        sessoes.Encerrar(usuario.Id, usuario.VersaoSessao);
    }

    public async Task TrocarSenhaAsync(TrocaDeSenha troca, string? ip, CancellationToken ct)
    {
        var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Id == contexto.UsuarioId, ct) ?? throw new NaoEncontradoException();
        if (usuario.SenhaHash is null || !HashSenha.Confere(troca.SenhaAtual ?? "", usuario.SenhaHash))
        {
            ServicoTrilha.Registrar(db, relogio, usuario.ClinicaId, usuario.Id, AcoesTrilha.SenhaTrocaRecusada, null, ip);
            await db.SaveChangesAsync(ct);
            throw new RegraDeNegocioException("A senha atual não confere.");
        }
        var nova = Validacao.Senha(troca.NovaSenha);
        if (nova == troca.SenhaAtual) throw new RegraDeNegocioException("A nova senha precisa ser diferente da atual.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        usuario.SenhaHash = HashSenha.Gerar(nova);
        await Sessoes.SubirVersaoAsync(db, usuario, MotivoFimSessao.SenhaTrocada, Agora, ct);
        ServicoTrilha.Registrar(db, relogio, usuario.ClinicaId, usuario.Id, AcoesTrilha.SenhaTrocada, null, ip);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        sessoes.Encerrar(usuario.Id, usuario.VersaoSessao);
    }

    private DateTime Agora => relogio.GetUtcNow().UtcDateTime;

    private static ClinicaResumo Resumo(Clinica c) => new(c.Id, c.Nome, c.Slug, c.FusoHorario, c.WhatsappOficialLiberado);
}
