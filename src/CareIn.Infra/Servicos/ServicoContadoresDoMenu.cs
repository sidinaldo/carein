using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>Os números do menu: SÓ o que pede ação agora (decisão do Muse). Conversas esperando
/// resposta e pacientes na sala esperando ser chamados. Quem não tem o gesto recebe nulo, não zero:
/// o menu não mostra contador do que a pessoa não vê.</summary>
public sealed class ServicoContadoresDoMenu(CareInDbContext db, IContextoClinica contexto, LeitorDeAgenda leitor, TimeProvider relogio)
    : IServicoContadoresDoMenu
{
    public async Task<ContadoresDoMenuDto> ObterAsync(CancellationToken ct)
    {
        int? conversas = null, sala = null;
        if (contexto.Pode(Permissao.AtenderConversas))
            conversas = await db.Conversas.AsNoTracking().CountAsync(c => c.AguardandoDesde != null, ct);

        if (contexto.Pode(Permissao.VerAgenda))
        {
            var fuso = await leitor.FusoAsync(ct);
            var hoje = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(relogio.GetUtcNow().UtcDateTime, fuso));
            var ini = HorarioDaClinica.ParaUtc(hoje.ToDateTime(TimeOnly.MinValue), fuso);
            var fim = HorarioDaClinica.ParaUtc(hoje.AddDays(1).ToDateTime(TimeOnly.MinValue), fuso);
            sala = await db.Consultas.AsNoTracking()
                .CountAsync(c => c.Inicio >= ini && c.Inicio < fim && c.Estado == EstadoConsulta.Aguardando, ct);
        }
        return new ContadoresDoMenuDto(conversas, sala);
    }
}
