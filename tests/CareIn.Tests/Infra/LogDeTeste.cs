using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace CareIn.Tests.Infra;

/// <summary>Um logger que guarda cada linha com o evento, o texto final e os campos (os da mensagem
/// e os dos escopos abertos) — para provar o que o log estruturado leva, e o que ele NÃO leva.</summary>
public sealed class LogDeTeste<T> : ILogger<T>
{
    public sealed record Linha(EventId Evento, LogLevel Nivel, string Texto, IReadOnlyDictionary<string, object?> Campos);

    public ConcurrentQueue<Linha> Linhas { get; } = new();
    private readonly AsyncLocal<ImmutableStack?> escopos = new();

    private sealed record ImmutableStack(IEnumerable<KeyValuePair<string, object?>> Campos, ImmutableStack? Abaixo);

    public IDisposable BeginScope<TState>(TState state) where TState : notnull
    {
        var campos = state as IEnumerable<KeyValuePair<string, object?>>
            ?? (state as IEnumerable<KeyValuePair<string, object>>)?.Select(kv => new KeyValuePair<string, object?>(kv.Key, kv.Value))
            ?? [];
        var anterior = escopos.Value;
        escopos.Value = new ImmutableStack(campos.ToList(), anterior);
        return new Fecha(() => escopos.Value = anterior);
    }

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var campos = new Dictionary<string, object?>();
        for (var e = escopos.Value; e is not null; e = e.Abaixo)
            foreach (var (k, v) in e.Campos) campos.TryAdd(k, v);
        if (state is IEnumerable<KeyValuePair<string, object?>> doEstado)
            foreach (var (k, v) in doEstado) campos[k] = v;
        Linhas.Enqueue(new Linha(eventId, logLevel, formatter(state, exception), campos));
    }

    private sealed class Fecha(Action acao) : IDisposable
    {
        public void Dispose() => acao();
    }
}
