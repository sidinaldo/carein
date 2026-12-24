using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>===================== O ACEITE DO CONVITE (ANÔNIMO) =====================
///
/// Roda SEM clínica no contexto: quem abre o link ainda não tem login. A pessoa é achada pelo HASH
/// do token (`IgnoreQueryFilters` + filtro explícito pelo hash), e a trilha é gravada com a clínica
/// dela. Token errado, aceito ou de pessoa desativada = a mesma resposta: "convite inválido".
/// ==============================================================</summary>
public sealed class ServicoConvite(CareInDbContext db, TimeProvider relogio) : IServicoConvite
{
    private const string Invalido = "Convite inválido ou já usado. Peça um novo link a quem convidou.";
    private const string Expirado = "Este convite venceu. Peça um novo link a quem convidou.";

    public async Task<ConviteParaAceitar> ObterAsync(string token, CancellationToken ct)
    {
        var usuario = await AcharAsync(token, ct);
        return new ConviteParaAceitar(usuario.Nome, usuario.Email, usuario.Clinica.Nome, Papeis.Texto(usuario.Papel));
    }

    public async Task AceitarAsync(string token, AceiteConvite aceite, string? ip, CancellationToken ct)
    {
        var usuario = await AcharAsync(token, ct);
        usuario.SenhaHash = HashSenha.Gerar(Validacao.Senha(aceite.Senha));
        usuario.ConviteHash = null;
        usuario.ConviteExpiraEm = null;
        // Quem aceita nunca entrou: não há sessão para encerrar. A versão sobe por garantia.
        usuario.VersaoSessao++;
        ServicoTrilha.Registrar(db, relogio, usuario.ClinicaId, usuario.Id, AcoesTrilha.ConviteAceito, $"usuario:{usuario.Id}", ip);
        await db.SaveChangesAsync(ct);
    }

    private async Task<Usuario> AcharAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 100) throw new NaoEncontradoException(Invalido);
        var hash = ServicoEquipe.HashDoToken(token.Trim());
        var usuario = await db.Usuarios.IgnoreQueryFilters().Include(u => u.Clinica)
            .FirstOrDefaultAsync(u => u.ConviteHash == hash && u.SenhaHash == null, ct);
        if (usuario is null || !usuario.Ativo || !usuario.Clinica.Ativa) throw new NaoEncontradoException(Invalido);
        if (usuario.ConviteExpiraEm <= relogio.GetUtcNow().UtcDateTime) throw new RegraDeNegocioException(Expirado);
        return usuario;
    }
}
