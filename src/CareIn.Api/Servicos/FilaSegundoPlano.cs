using System.Threading.Channels;
using CareIn.Core;

namespace CareIn.Api.Servicos;

/// <summary>A fila em memória do Nexora (ver `IFilaSegundoPlano` para o que pode e o que não pode
/// passar por aqui). Limitada a 500: cheia, descarta e avisa no log em vez de segurar memória.</summary>
public sealed class FilaSegundoPlano(ILogger<FilaSegundoPlano> log) : IFilaSegundoPlano
{
    private readonly Channel<Func<IServiceProvider, CancellationToken, Task>> _canal =
        Channel.CreateBounded<Func<IServiceProvider, CancellationToken, Task>>(
            new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public ChannelReader<Func<IServiceProvider, CancellationToken, Task>> Leitor => _canal.Reader;

    public void Enfileirar(Func<IServiceProvider, CancellationToken, Task> trabalho)
    {
        if (!_canal.Writer.TryWrite(trabalho))
            log.LogWarning("Fila de segundo plano cheia; trabalho descartado.");
    }
}

/// <summary>Consome a fila, um trabalho por vez, cada um no seu escopo de DI (DbContext próprio).
/// ⚠️ O escopo NÃO tem clínica: o trabalho assume a dele pelo `ContextoDeFundo`.</summary>
public sealed class ProcessadorSegundoPlano(
    FilaSegundoPlano fila, IServiceScopeFactory escopos, ILogger<ProcessadorSegundoPlano> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken parada)
    {
        await foreach (var trabalho in fila.Leitor.ReadAllAsync(parada))
        {
            try
            {
                using var escopo = escopos.CreateScope();
                await trabalho(escopo.ServiceProvider, parada);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Trabalho de segundo plano falhou.");
            }
        }
    }
}
