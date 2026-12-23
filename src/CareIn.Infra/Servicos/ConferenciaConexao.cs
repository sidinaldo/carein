using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;

namespace CareIn.Infra.Servicos;

/// <summary>===================== O ESTADO DO NÚMERO, CONFERIDO NO PROVEDOR =====================
///
/// Quem conta ao banco que um número caiu é o webhook `connection.update` — e o aviso se perde (API
/// fora do ar mais que a reentrega da Evolution). Esta é a conferência: pergunta ao provedor (pelo
/// roteador, então vale para os dois canais) e corrige a linha. Usada pelo polling do QR, pela
/// abertura da tela e pelo verificador periódico (bloco 6). NÃO SALVA: quem chama decide quando.
/// Copiada do Nexora.
/// ==========================================================================================</summary>
public static class ConferenciaConexao
{
    /// <summary>O estado do provedor como status da linha. `offline` (o provedor não respondeu —
    /// problema nosso) é distinto de `desconectado` (o número caiu e a clínica precisa reparear).</summary>
    public static StatusConexao StatusDe(string? estado) => estado switch
    {
        "open" => StatusConexao.Conectado,
        "connecting" => StatusConexao.Conectando,
        "nao_criada" => StatusConexao.NaoCriada,
        "offline" => StatusConexao.Offline,
        _ => StatusConexao.Desconectado
    };

    public const string PrecisaReconectar =
        "O CareIn não consegue mais usar a conexão deste número: ela venceu ou não vale mais. Reconecte o número.";

    /// <summary>A hora da última conferência não é regravada a cada chamada: o pareamento pergunta a cada 3 s.</summary>
    private static readonly TimeSpan IntervaloDaHora = TimeSpan.FromSeconds(30);

    /// <summary>A conexão não pôde ser usada (recusa do provedor, chave que não abre): fica gravado, e a
    /// lista, o Plano e os Lembretes passam a dizer o mesmo. O `Status` fica como estava: não se inventa queda.</summary>
    public static void GuardarProblema(Conexao conexao, DateTime agora)
    {
        conexao.ProblemaConferencia = PrecisaReconectar;
        conexao.ConferidoEm = agora;
    }

    /// <summary>O estado cru e se a linha mudou. Só mexe na linha quando o estado MUDA — o pareamento
    /// chama isto a cada 3 s — ou quando a hora da última verificação envelheceu.</summary>
    public static async Task<(string Estado, bool Mudou)> ConferirAsync(
        Conexao conexao, IClienteWhatsApp cliente, DateTime agora, CancellationToken ct)
    {
        var estado = await cliente.StatusInstanciaAsync(conexao.InstanceName, ct);
        var conectado = estado == "open";
        var novo = StatusDe(estado);
        var mudou = false;

        if (conexao.ProblemaConferencia is not null || conexao.ConferidoEm is not { } ultima || agora - ultima >= IntervaloDaHora)
        {
            conexao.ProblemaConferencia = null;
            conexao.ConferidoEm = agora;
            mudou = true;
        }

        if (conexao.Status != novo)
        {
            conexao.Status = novo;
            conexao.StatusEm = agora;
            if (conectado && conexao.ConectadoEm is null) conexao.ConectadoEm = agora;
            if (!conectado && novo == StatusConexao.Desconectado) conexao.DesconectadoEm = agora;
            mudou = true;
        }

        // Conectada mas sem número (o connection.update se perdeu): busca o número e o perfil.
        if (conectado && string.IsNullOrEmpty(conexao.Numero) && conexao.Canal == CanalWhatsapp.Evolution)
        {
            var det = await cliente.ObterDetalhesInstanciaAsync(conexao.InstanceName, ct);
            if (det?.OwnerJid is { Length: > 0 } jid)
            {
                conexao.Numero = CanonicalizadorTelefone.Canonicalizar(jid.Split('@')[0]);
                conexao.PerfilNome ??= det.PerfilNome;
                conexao.PerfilFotoUrl ??= det.PerfilFotoUrl;
                mudou = true;
            }
        }

        return (estado, mudou);
    }
}
