using System.Collections.Concurrent;
using CareIn.Api.Seguranca;
using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;

namespace CareIn.Api.AoVivo;

/// <summary>===================== O CANAL AO VIVO DA TV =====================
///
/// A TV não tem login: conecta anônima (com o limite por IP da TV) e, já conectada, chama `Entrar`
/// com o token do painel NO CORPO da mensagem, nunca na URL (a query string pararia em log). Token
/// válido: a conexão entra no grupo da clínica do painel. Cada conexão tem UMA tentativa; errou,
/// precisa conectar de novo (e o limite por IP conta).
///
/// O aviso `tv` não leva dado: a TV relê pela rota dela, que confere o token de novo. Painel revogado:
/// as conexões dele saem do grupo e recebem `desligado`.
/// ======================================================================</summary>
[AllowAnonymous]
[EnableRateLimiting(RateLimitingConfig.PolTv)]
public sealed class HubTv(IServicoTv tv, RegistroTv registro) : Hub
{
    public const string Caminho = "/hub/tv";
    public const string EventoMudou = "tv";
    public const string EventoDesligado = "desligado";
    private const string ItemTentou = "tentou";

    public static string Grupo(long clinicaId) => $"tv:{clinicaId}";

    public async Task<bool> Entrar(string? token)
    {
        if (Context.Items.ContainsKey(ItemTentou)) return false;
        Context.Items[ItemTentou] = true;
        var painel = await tv.PainelDoTokenAsync(token, Context.ConnectionAborted);
        if (painel is null) return false;
        registro.Ligar(Context.ConnectionId, painel);
        await Groups.AddToGroupAsync(Context.ConnectionId, Grupo(painel.ClinicaId));
        return true;
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        registro.Desligar(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}

/// <summary>Quais conexões são de qual painel, para tirar do grupo quem foi revogado. Em memória:
/// a API é instância única (como o rate limit).</summary>
public sealed class RegistroTv
{
    private readonly ConcurrentDictionary<string, PainelTvLigado> conexoes = new();

    public void Ligar(string conexao, PainelTvLigado painel) => conexoes[conexao] = painel;
    public void Desligar(string conexao) => conexoes.TryRemove(conexao, out _);

    /// <summary>Tira do registro e devolve as conexões do painel.</summary>
    public IReadOnlyList<string> Revogar(long clinicaId, long painelId)
    {
        var ids = conexoes.Where(c => c.Value.PainelId == painelId && c.Value.ClinicaId == clinicaId).Select(c => c.Key).ToList();
        foreach (var id in ids) conexoes.TryRemove(id, out _);
        return ids;
    }
}
