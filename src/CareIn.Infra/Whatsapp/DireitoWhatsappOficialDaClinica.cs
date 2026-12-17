using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Whatsapp;

/// <summary>===================== O OFICIAL LIBERADO, POR CLÍNICA =====================
///
/// Decisão do Muse (2026-12-17): uma chave por clínica (`clinicas.whatsapp_oficial_liberado`),
/// DESLIGADA por padrão e ligada só pelo operador do CareIn. Quando houver plano comercial, a chave
/// passa a derivar do plano — e só esta classe muda; a regra de envio (`OficialForaDoPlano`) e os três
/// lugares que a perguntam ficam como estão.
///
/// Lida AO VIVO, a cada envio pelo número oficial: desligar vale para o próximo envio, sem cache.
/// SEM TENANT (webhook, motores): a clínica vem explícita, com `IgnoreQueryFilters`. Clínica que não
/// existe ou está inativa não envia.
///
/// Fase 4, bloco 5: o oficial DERIVA DO PLANO (`planos.whatsapp_oficial`). A chave da clínica ficou
/// como LIBERAÇÃO INDIVIDUAL do operador (no piloto, o plano não traz o oficial; o operador libera
/// clínica a clínica). Vencer o plano NÃO desliga o oficial: só o envio automático para.
/// =============================================================================</summary>
public sealed class DireitoWhatsappOficialDaClinica(CareInDbContext db) : IDireitoWhatsappOficial
{
    public Task<bool> LiberadoAsync(long clinicaId, CancellationToken ct) =>
        db.Clinicas.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(c => c.Id == clinicaId && c.Ativa
                && (c.WhatsappOficialLiberado
                    || db.AssinaturasClinica.IgnoreQueryFilters().Any(a => a.ClinicaId == c.Id
                        && db.Planos.Any(p => p.Id == a.PlanoId && p.WhatsappOficial))), ct);
}
