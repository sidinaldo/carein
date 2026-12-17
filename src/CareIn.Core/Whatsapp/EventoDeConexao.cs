using CareIn.Core.Entidades;

namespace CareIn.Core.Whatsapp;

/// <summary>O que a tela mostra de uma conexão quando ela muda: o estado, o número, a troca de número
/// e, só na QUEDA, o aviso pronto.</summary>
public sealed record ConexaoPainel(
    long ConexaoId, string Status, string? Numero, string? NumeroAnterior, string? Aviso);

/// <summary>===================== O EVENTO DE CONEXÃO, NUM LUGAR SÓ =====================
///
/// Vários caminhos mudam o estado de um número — o webhook da Evolution, o verificador periódico, a
/// tela de WhatsApp, a Meta desligando a conta. No Nexora, cada um montava o evento por conta própria,
/// e saíram dois defeitos: uma queda chega como "close", "connecting", "connecting", e a tela mostrava
/// TRÊS avisos; e a tela corrigia o estado sem avisar o painel.
///
/// A regra: tira-se a FOTO antes de mexer, e o evento só sai se algo que a tela mostra mudou (o status,
/// o número, a troca de número). O aviso pronto vai junto só na QUEDA — o número estava conectado e
/// deixou de estar —, uma vez, com o nome.
/// ==========================================================================================</summary>
public static class EventoDeConexao
{
    /// <summary>O que a tela mostra de uma conexão. Igual antes e depois = nada a avisar.</summary>
    public readonly record struct Foto(StatusConexao Status, string? Numero, string? NumeroAnterior);

    public static Foto FotoDe(Conexao conexao) =>
        new(conexao.Status, conexao.Numero, conexao.NumeroAnterior);

    /// <summary>O evento para a tela, ou nulo quando nada que ela mostra mudou.</summary>
    public static ConexaoPainel? Montar(Foto antes, Conexao depois)
    {
        if (FotoDe(depois) == antes) return null;

        var caiu = antes.Status == StatusConexao.Conectado && depois.Status != StatusConexao.Conectado;

        return new ConexaoPainel(
            depois.Id, depois.Status.ParaApi(), depois.Numero, depois.NumeroAnterior,
            caiu ? TextoDaQueda(depois.Nome) : null);
    }

    public static string TextoDaQueda(string nome) =>
        $"WhatsApp \"{nome}\" desconectou. Confira no menu WhatsApp.";
}
