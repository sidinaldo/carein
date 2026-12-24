using CareIn.Core.Entidades;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>O único jeito de encerrar sessão: sobe a versão do usuário (o token antigo deixa de valer)
/// e fecha a linha aberta dela com o motivo. Pede uma transação aberta por quem chama, e quem chama
/// avisa o `IEsquecerSessao` DEPOIS do commit.</summary>
internal static class Sessoes
{
    /// <summary>Devolve quantas sessões abertas foram encerradas, ou -1 se `soSeVersao` já não é a
    /// versão atual (nada muda).</summary>
    public static async Task<int> SubirVersaoAsync(CareInDbContext db, Usuario usuario, MotivoFimSessao motivo,
        DateTime agora, CancellationToken ct, int? soSeVersao = null)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Encerrar sessão exige uma transação aberta.");

        // O UPDATE soma no banco e trava a linha até o commit: duas subidas ao mesmo tempo nunca dão o
        // mesmo número. `IgnoreQueryFilters` porque o login e o operador rodam sem clínica no contexto.
        var linha = db.Usuarios.IgnoreQueryFilters().Where(u => u.Id == usuario.Id && u.ClinicaId == usuario.ClinicaId);
        var mudou = await linha.Where(u => soSeVersao == null || u.VersaoSessao == soSeVersao)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.VersaoSessao, u => u.VersaoSessao + 1), ct);
        if (mudou == 0) return -1;

        // A entidade acompanha o banco sem marcar a coluna como alterada (senão o SaveChanges a regravaria).
        var versao = db.Entry(usuario).Property(u => u.VersaoSessao);
        versao.CurrentValue = await linha.Select(u => u.VersaoSessao).SingleAsync(ct);
        versao.OriginalValue = versao.CurrentValue;
        versao.IsModified = false;

        // Link de nova senha pendente não sobrevive a uma troca de senha nem a uma mudança de acesso.
        if (motivo is MotivoFimSessao.SenhaTrocada or MotivoFimSessao.AcessoAlterado)
            await CancelarLinksDeSenhaAsync(db, usuario, agora, ct);

        var abertas = db.Sessoes.IgnoreQueryFilters()
            .Where(s => s.UsuarioId == usuario.Id && s.ClinicaId == usuario.ClinicaId && s.EncerradaEm == null);
        // A que já tinha vencido sozinha não foi derrubada por ninguém: fecha no horário em que venceu.
        await abertas.Where(s => s.ExpiraEm <= agora).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.EncerradaEm, x => x.ExpiraEm).SetProperty(x => x.Motivo, MotivoFimSessao.Expirou), ct);
        return await abertas.ExecuteUpdateAsync(s => s
            .SetProperty(x => x.EncerradaEm, agora).SetProperty(x => x.Motivo, motivo), ct);
    }

    public static Task CancelarLinksDeSenhaAsync(CareInDbContext db, Usuario usuario, DateTime agora, CancellationToken ct) =>
        db.LinksNovaSenha.IgnoreQueryFilters()
            .Where(l => l.UsuarioId == usuario.Id && l.ClinicaId == usuario.ClinicaId && l.UsadoEm == null && l.CanceladoEm == null)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.CanceladoEm, agora), ct);
}
