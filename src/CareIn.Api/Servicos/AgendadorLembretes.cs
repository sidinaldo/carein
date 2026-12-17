using CareIn.Infra.Servicos;

namespace CareIn.Api.Servicos;

/// <summary>Seção `Lembretes` da configuração.</summary>
public sealed class OpcoesLembretes
{
    /// <summary>Desligada só nos testes, que chamam a rodada à mão com o relógio parado.</summary>
    public bool RodadaLigada { get; set; } = true;
    public int IntervaloSegundos { get; set; } = 10;
}

/// <summary>Roda, a cada `Lembretes:IntervaloSegundos`, as RESPOSTAS dos pacientes (primeiro: quem
/// escreveu espera a volta), os LEMBRETES (lote cheio = há mais, e a próxima rodada começa na hora) e a LISTA
/// DE ESPERA (ofertas vencidas, vagas abertas).
/// Uma rodada que falha não derruba o serviço. Rodar em mais de uma instância é seguro: as duas
/// pegam com `FOR UPDATE SKIP LOCKED`.</summary>
public class AgendadorLembretes(IServiceProvider provedor, OpcoesLembretes opcoes, ILogger<AgendadorLembretes> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var intervalo = TimeSpan.FromSeconds(Math.Max(1, opcoes.IntervaloSegundos));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                int pegos;
                do
                {
                    using var escopo = provedor.CreateScope();
                    pegos = await escopo.ServiceProvider.GetRequiredService<ProcessadorRespostas>().ProcessarLoteAsync(ct);
                }
                while (pegos == ProcessadorRespostas.Lote && !ct.IsCancellationRequested);
                do
                {
                    using var escopo = provedor.CreateScope();
                    pegos = await escopo.ServiceProvider.GetRequiredService<ProcessadorLembretes>().ProcessarLoteAsync(ct);
                }
                while (pegos == ProcessadorLembretes.Lote && !ct.IsCancellationRequested);
                using (var escopo = provedor.CreateScope())
                    await escopo.ServiceProvider.GetRequiredService<ProcessadorListaEspera>().ProcessarAsync(null, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "A rodada de lembretes falhou. O agendador segue de pé.");
            }

            try { await Task.Delay(intervalo, ct); }
            catch (OperationCanceledException) { break; }
        }
    }
}
