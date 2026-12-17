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

    /// <summary>O estado cru e se a linha mudou. Só mexe na linha quando o estado MUDA — o pareamento
    /// chama isto a cada 3 s.</summary>
    public static async Task<(string Estado, bool Mudou)> ConferirAsync(
        Conexao conexao, IClienteWhatsApp cliente, DateTime agora, CancellationToken ct)
    {
        var estado = await cliente.StatusInstanciaAsync(conexao.InstanceName, ct);
        var conectado = estado == "open";
        var novo = StatusDe(estado);
        var mudou = false;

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
