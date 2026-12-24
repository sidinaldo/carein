using CareIn.Api.Seguranca;
using CareIn.Core;
using CareIn.Core.Seguranca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace CareIn.Api.AoVivo;

/// <summary>===================== O CANAL AO VIVO DA CLÍNICA =====================
///
/// Uma conexão por aba aberta do painel. Ao conectar, a pessoa entra nos grupos DA CLÍNICA DO TOKEN
/// que o gesto dela permite: `agenda` (ver_agenda) e `conversas` (atender_conversas). O cliente não
/// chama nada aqui e não escolhe grupo — só escuta.
///
/// O aviso não leva dado (ver `IAvisosAoVivo`): quem recebe relê pela API, que confere tudo de novo.
/// Por isso um gesto retirado depois da conexão só sai do grupo na próxima reconexão, sem vazar
/// nada nesse meio-tempo.
/// ======================================================================</summary>
[Authorize]
public sealed class HubClinica(RegistroDeConexoes registro, ConferenciaDeSessao conferencia) : Hub
{
    public const string Caminho = "/hub/clinica";
    public const string EventoAgenda = "agenda";
    public const string EventoConversas = "conversas";

    public static string GrupoAgenda(long clinicaId) => $"agenda:{clinicaId}";
    public static string GrupoConversas(long clinicaId) => $"conversas:{clinicaId}";

    public override async Task OnConnectedAsync()
    {
        var usuario = Context.User;
        var clinica = ClaimsDoToken.ClinicaDe(usuario);
        if (clinica == 0)
        {
            Context.Abort();
            return;
        }
        // Registra ANTES de conferir de novo: se a sessão acabar entre a conferência do token e aqui, ou o
        // corte acha esta conexão no registro, ou a conferência abaixo a recusa.
        registro.Ligar(Context);
        if (!await conferencia.ValeAsync(ClaimsDoToken.UsuarioDe(usuario), clinica, ClaimsDoToken.VersaoSessaoDe(usuario) ?? -1, Context.ConnectionAborted))
        {
            registro.Desligar(Context.ConnectionId);
            Context.Abort();
            return;
        }
        var papel = ClaimsDoToken.PapelDe(usuario);
        // No long polling o HttpContext do hub é uma cópia, e o indexador de Items lança se a chave falta.
        IReadOnlyDictionary<Permissao, bool>? excecoes = null;
        if (Context.GetHttpContext()?.Items.TryGetValue(ConferenciaDeSessao.ItemExcecoes, out var item) == true)
            excecoes = item as IReadOnlyDictionary<Permissao, bool>;

        if (Permissoes.Pode(papel, Permissao.VerAgenda, excecoes))
            await Groups.AddToGroupAsync(Context.ConnectionId, GrupoAgenda(clinica));
        if (Permissoes.Pode(papel, Permissao.AtenderConversas, excecoes))
            await Groups.AddToGroupAsync(Context.ConnectionId, GrupoConversas(clinica));
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        registro.Desligar(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}

/// <summary>Os avisos saem pelo hub. Falha de envio só vai ao log: a operação que avisou já valeu.</summary>
public sealed class AvisosSignalR(IHubContext<HubClinica> hub, IHubContext<HubTv> hubTv, RegistroTv registroTv,
    ILogger<AvisosSignalR> log) : IAvisosAoVivo
{
    public async Task AgendaMudouAsync(long clinicaId, long? profissionalId)
    {
        if (clinicaId == 0) return;
        try
        {
            await hub.Clients.Group(HubClinica.GrupoAgenda(clinicaId)).SendAsync(HubClinica.EventoAgenda, new { profissionalId });
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Aviso de agenda não saiu (clínica {Clinica}).", clinicaId);
        }
    }

    public async Task ConversasMudaramAsync(long clinicaId)
    {
        if (clinicaId == 0) return;
        try
        {
            await hub.Clients.Group(HubClinica.GrupoConversas(clinicaId)).SendAsync(HubClinica.EventoConversas);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Aviso de conversas não saiu (clínica {Clinica}).", clinicaId);
        }
    }

    public async Task TvMudouAsync(long clinicaId)
    {
        if (clinicaId == 0) return;
        try
        {
            await hubTv.Clients.Group(HubTv.Grupo(clinicaId)).SendAsync(HubTv.EventoMudou);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Aviso da TV não saiu (clínica {Clinica}).", clinicaId);
        }
    }

    public async Task PainelTvRevogadoAsync(long clinicaId, long painelId)
    {
        if (clinicaId == 0) return;
        try
        {
            var conexoes = registroTv.Revogar(clinicaId, painelId);
            foreach (var c in conexoes) await hubTv.Groups.RemoveFromGroupAsync(c, HubTv.Grupo(clinicaId));
            if (conexoes.Count > 0) await hubTv.Clients.Clients(conexoes).SendAsync(HubTv.EventoDesligado);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Desligar a TV revogada falhou (painel {Painel}).", painelId);
        }
    }
}
