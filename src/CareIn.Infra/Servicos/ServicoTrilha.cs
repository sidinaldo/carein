using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

public sealed class ServicoTrilha(CareInDbContext db) : IServicoTrilha
{
    public async Task<IReadOnlyList<EventoTrilha>> RecentesAsync(int quantidade, CancellationToken ct) =>
        await db.EventosAcesso.AsNoTracking()
            .OrderByDescending(x => x.Quando).ThenByDescending(x => x.Id)
            .Take(Math.Clamp(quantidade, 1, 500))
            .Select(x => new EventoTrilha(x.Id, x.UsuarioId, x.Acao, x.Alvo, x.Ip, x.Quando))
            .ToListAsync(ct);

    /// <summary>Monta um evento. Só ADICIONA ao contexto: quem chama grava junto com a mudança que
    /// o evento descreve, na mesma transação — trilha e fato nunca discordam.</summary>
    internal static void Registrar(
        CareInDbContext db, TimeProvider relogio, long clinicaId, long? usuarioId, string acao,
        string? alvo = null, string? ip = null) =>
        db.EventosAcesso.Add(new EventoAcesso
        {
            ClinicaId = clinicaId,
            UsuarioId = usuarioId,
            Acao = acao,
            Alvo = alvo,
            Ip = ip is { Length: > 64 } ? ip[..64] : ip,
            Quando = relogio.GetUtcNow().UtcDateTime
        });
}
