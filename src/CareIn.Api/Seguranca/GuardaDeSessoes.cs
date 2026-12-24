using Microsoft.Extensions.Caching.Memory;

namespace CareIn.Api.Seguranca;

/// <summary>A memória de 30 s da `ConferenciaDeSessao`, à prova de corrida. Uma requisição pode ler o
/// banco ANTES de um login novo gravar e guardar DEPOIS de ele mandar esquecer: a sessão derrubada
/// voltaria a valer por 30 s, e a nova seria recusada. Por isso quem lê leva uma senha, e só guarda se
/// ninguém mandou esquecer no meio.</summary>
public sealed class GuardaDeSessoes(IMemoryCache cache)
{
    private static readonly TimeSpan Validade = TimeSpan.FromSeconds(30);
    private readonly Lock tranca = new();
    /// <summary>Um número por pessoa que já teve sessão encerrada: cresce com a equipe, não com o uso.</summary>
    private readonly Dictionary<long, int> esquecimentos = [];

    internal bool TryObter(long usuarioId, out ConferenciaDeSessao.Estado? estado, out int senha)
    {
        lock (tranca)
        {
            senha = esquecimentos.GetValueOrDefault(usuarioId);
            return cache.TryGetValue(Chave(usuarioId), out estado);
        }
    }

    internal void Guardar(long usuarioId, ConferenciaDeSessao.Estado estado, int senha)
    {
        lock (tranca)
            if (esquecimentos.GetValueOrDefault(usuarioId) == senha) cache.Set(Chave(usuarioId), estado, Validade);
    }

    public void Esquecer(long usuarioId)
    {
        lock (tranca)
        {
            esquecimentos[usuarioId] = esquecimentos.GetValueOrDefault(usuarioId) + 1;
            cache.Remove(Chave(usuarioId));
        }
    }

    private static string Chave(long usuarioId) => $"sessao:{usuarioId}";
}
