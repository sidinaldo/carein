using Microsoft.EntityFrameworkCore;
using CareIn.Core.Entidades;
using CareIn.Infra.Persistencia;

namespace CareIn.Infra.Whatsapp;

/// <summary>===================== UM NÚMERO, UMA CONEXÃO QUE RESPONDE =====================
///
/// O mesmo chip pode estar pareado em mais de uma conexão, até de clínicas diferentes (o QR aceita
/// vários aparelhos). Cada uma recebe a mesma mensagem do paciente, e cada uma mandaria a SUA
/// automática: o paciente receberia o mesmo lembrete duas vezes.
///
/// A regra (do Nexora): só a conexão MAIS ANTIGA (menor id) manda automática. Conta só a conectada,
/// de clínica ativa; se ela cai, a próxima assume sozinha. A conversa continua recebendo tudo em todas.
///
/// ⚠️ SEM TENANT: roda na recepção e nos motores, com `IgnoreQueryFilters` e as clínicas explícitas.
/// =====================================================================================</summary>
public static class NumeroQueResponde
{
    /// <summary>O motivo registrado quando a resposta não sai por esta regra.</summary>
    public const string MotivoOutraConexao = "outra conexão com este mesmo número já responde por ele.";

    /// <summary>Esta conexão é a que manda a automática do número dela? Sem número conhecido, sim.</summary>
    public static Task<bool> ResponderAsync(CareInDbContext db, Conexao conexao, CancellationToken ct) =>
        ResponderAsync(db, conexao.Id, conexao.Numero, ct);

    public static async Task<bool> ResponderAsync(CareInDbContext db, long conexaoId, CancellationToken ct)
    {
        var numero = await db.Conexoes.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Id == conexaoId)
            .Select(c => c.Numero)
            .FirstOrDefaultAsync(ct);
        return await ResponderAsync(db, conexaoId, numero, ct);
    }

    private static async Task<bool> ResponderAsync(
        CareInDbContext db, long conexaoId, string? numero, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(numero)) return true;

        var primeira = await db.Conexoes.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Numero == numero && c.Status == StatusConexao.Conectado
                        && db.Clinicas.IgnoreQueryFilters().Any(cl => cl.Id == c.ClinicaId && cl.Ativa))
            .OrderBy(c => c.Id)
            .Select(c => (long?)c.Id)
            .FirstOrDefaultAsync(ct);

        return primeira == null || primeira == conexaoId;
    }
}
