using System.Collections.Concurrent;
using CareIn.Api.Seguranca;
using Microsoft.AspNetCore.SignalR;

namespace CareIn.Api.AoVivo;

/// <summary>As conexões ao vivo abertas, por pessoa, para cortar na hora quando a sessão dela acaba: o
/// token só é conferido ao conectar, então uma conexão já aberta continuaria recebendo avisos. Em
/// memória: a API é instância única (como o rate limit).</summary>
public sealed class RegistroDeConexoes
{
    private readonly ConcurrentDictionary<string, HubCallerContext> conexoes = new();

    public void Ligar(HubCallerContext conexao) => conexoes[conexao.ConnectionId] = conexao;
    public void Desligar(string conexaoId) => conexoes.TryRemove(conexaoId, out _);

    /// <summary>Corta as conexões da pessoa abertas com um token de versão anterior a `versaoAtual`.</summary>
    public void Cortar(long usuarioId, int versaoAtual)
    {
        foreach (var (id, conexao) in conexoes)
        {
            if (ClaimsDoToken.UsuarioDe(conexao.User) != usuarioId || ClaimsDoToken.VersaoSessaoDe(conexao.User) >= versaoAtual) continue;
            conexoes.TryRemove(id, out _);
            conexao.Abort();
        }
    }
}
