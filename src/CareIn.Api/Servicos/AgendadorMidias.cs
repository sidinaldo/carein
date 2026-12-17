using CareIn.Infra.Midia;

namespace CareIn.Api.Servicos;

/// <summary>Roda o `BaixadorMidias` a cada `Midia:IntervaloSegundos` (lote cheio = há mais, e a próxima
/// rodada começa na hora) e, uma vez por hora, a retenção. Uma rodada que falha não derruba o serviço.</summary>
public class AgendadorMidias(IServiceProvider provedor, OpcoesMidia opcoes, ILogger<AgendadorMidias> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var intervalo = TimeSpan.FromSeconds(Math.Max(1, opcoes.IntervaloSegundos));
        var proximaLimpeza = DateTime.UtcNow;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                int pegas;
                do
                {
                    using var escopo = provedor.CreateScope();
                    pegas = await escopo.ServiceProvider.GetRequiredService<BaixadorMidias>().ProcessarLoteAsync(ct);
                }
                while (pegas == BaixadorMidias.Lote && !ct.IsCancellationRequested);

                if (DateTime.UtcNow >= proximaLimpeza)
                {
                    using var escopo = provedor.CreateScope();
                    await escopo.ServiceProvider.GetRequiredService<BaixadorMidias>().LimparExpiradasAsync(ct);
                    proximaLimpeza = DateTime.UtcNow.AddHours(1);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "A rodada de mídias falhou. O agendador segue de pé.");
            }

            try { await Task.Delay(intervalo, ct); }
            catch (OperationCanceledException) { break; }
        }
    }
}
