using CareIn.Core.Entidades;

namespace CareIn.Core.Whatsapp;

/// <summary>A situação de uma mensagem como a recepção lê, numa palavra. Uma regra, um lugar: a
/// tela não deduz nada do `ack`.</summary>
public static class SituacaoMensagem
{
    public const string Recebida = "recebida";
    public const string Enviando = "enviando";
    public const string Enviada = "enviada";
    public const string Entregue = "entregue";
    public const string Lida = "lida";
    public const string Falhou = "falhou";
    public const string Incerta = "incerta";
    public const string NaoSaiu = "nao_saiu";

    public static string De(DirecaoMensagem direcao, short? ack, string? erro, DateTime? envioIniciadoEm,
        DateTime? enviadaEm, DateTime? descartadaEm)
    {
        if (direcao == DirecaoMensagem.Entrada) return Recebida;
        if (descartadaEm != null) return NaoSaiu;

        // O status da Meta pode avançar uma mensagem que aqui ficou "incerta": o ack manda.
        if (ack >= 4) return Lida;
        if (ack == 3) return Entregue;
        if (erro == EnviadorMensagem.MotivoIncerto && enviadaEm == null) return Incerta;
        if (ack == 0 || (erro != null && enviadaEm == null)) return Falhou;
        if (envioIniciadoEm != null && enviadaEm == null) return Enviando;
        return Enviada;
    }
}
