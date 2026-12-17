namespace CareIn.Core.Whatsapp;

/// <summary>===================== A COEXISTENCIA COM O APP WHATSAPP BUSINESS (COEX-XX) =====================
///
/// O numero continua funcionando no app do celular e entra TAMBEM na Cloud API, pelo botao da Meta:
///  - nao e registrado com PIN (ja esta registrado pelo app);
///  - o que a clínica manda pelo app chega pelo webhook `smb_message_echoes`, e vira mensagem "pelo
///    celular", como o `fromMe` da Evolution;
///  - a agenda e o historico de ate 6 meses sao pedidos UMA vez, em ate 24h depois da conexao
///    (`smb_app_data`), e chegam pelos webhooks `smb_app_state_sync` e `history`.
///
/// Aqui moram as regras puras: o prazo do pedido, o sentido de uma mensagem do historico e os
/// textos que a tela mostra prontos.
/// ==============================================================================================</summary>
public static class Coexistencia
{
    /// <summary>A Meta so entrega o historico se ele for pedido ate 24h depois da conexao.</summary>
    public static readonly TimeSpan PrazoDoPedido = TimeSpan.FromHours(24);

    /// <summary>Uma mensagem do historico saiu da EMPRESA? O `from` e o numero da clínica — com ou sem
    /// o nono digito, como a Meta mandar. Sem o numero da conexao, nao ha como afirmar: vale entrada.</summary>
    public static bool SaidaDaClinica(string de, string? numeroDaConexao)
    {
        if (string.IsNullOrWhiteSpace(de) || string.IsNullOrWhiteSpace(numeroDaConexao)) return false;

        var daClinica = CanonicalizadorTelefone.Variantes(numeroDaConexao);
        foreach (var v in CanonicalizadorTelefone.Variantes(de))
        {
            if (daClinica.Contains(v)) return true;
        }
        return false;
    }

    /// <summary>O texto de uma mensagem do historico. Midia antiga nao e baixada: fica a legenda, ou um
    /// rotulo que manda olhar no celular — seis meses de fotos estourariam a fila e o disco.</summary>
    public static string? TextoDoHistorico(string tipo, string? texto, bool temMidia)
    {
        if (!temMidia) return texto;
        if (!string.IsNullOrWhiteSpace(texto)) return texto;

        string nome;
        if (tipo == "image") nome = "Foto";
        else if (tipo == "video") nome = "Vídeo";
        else if (tipo == "audio") nome = "Áudio";
        else if (tipo == "document") nome = "Documento";
        else if (tipo == "sticker") nome = "Figurinha";
        else nome = "Anexo";

        return $"[{nome} do histórico do app — veja no celular]";
    }

    /// <summary>Como vai a importacao do app, pronta para a lista de conexoes. Nulo fora da
    /// coexistencia.</summary>
    public static string? RotuloDaImportacao(bool coexistencia, DateTime? pedidaEm, short? progresso)
    {
        if (!coexistencia) return null;
        if (pedidaEm == null) return "Importação do app pendente";
        if (progresso == null) return "Aguardando o histórico do app";
        if (progresso.Value >= 100) return "Histórico do app importado";
        return $"Importando o histórico do app ({progresso.Value}%)";
    }

    /// <summary>O pedido ainda pode ser feito? Conta da conexao — a Meta abre a janela no cadastro.</summary>
    public static bool DentroDoPrazo(DateTime conectadoEm, DateTime agora) =>
        agora - conectadoEm <= PrazoDoPedido;
}
