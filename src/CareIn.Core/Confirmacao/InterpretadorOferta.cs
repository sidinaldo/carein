namespace CareIn.Core.Confirmacao;

public enum IntencaoOferta { Aceitar, Recusar, Sair, Ambigua }

/// <summary>===================== A RESPOSTA À OFERTA DE VAGA (SEM IA) =====================
///
/// O mesmo jeito do `InterpretadorResposta`: a mensagem inteira diz UMA coisa só, senão é ambígua e
/// fica com a recepção. "1", "sim", "quero", "aceito" ficam com o horário; "2", "não" recusam e
/// mantêm o lugar na lista; "3", "sair" tiram da lista. "Não, pode me tirar da lista" é sair (o
/// "não" só concorda).
/// ======================================================================================</summary>
public static class InterpretadorOferta
{
    private static readonly HashSet<string> Aceitar =
    [
        "1", "aceito", "aceitar", "aceita", "fico", "combinado", "positivo", "👍", "✅"
    ];

    /// <summary>Concordam com o que vier junto ("sim, quero sair"); sozinhas, aceitam.</summary>
    private static readonly HashSet<string> Concordam = ["sim", "quero", "ok", "okay", "pode", "claro"];

    private static readonly HashSet<string> Recusar = ["2", "nao", "recuso", "recusar", "dispenso", "negativo", "👎"];

    private static readonly HashSet<string> Sair =
    [
        "3", "sair", "saio", "remover", "remova", "retirar", "retire", "tirar", "tira", "tire", "desistir", "desisto"
    ];

    private static readonly HashSet<string> Neutras =
    [
        "oi", "ola", "bom", "boa", "dia", "tarde", "noite", "obrigado", "obrigada", "obg", "grato", "grata",
        "de", "a", "o", "da", "do", "me", "meu", "minha", "nome", "lista", "espera", "horario", "esse", "este",
        "com", "ele", "por", "favor", "pf", "pfv", "eu", "e", "isso", "opcao", "mais", "posso", "consigo",
        "agora", "vou", "querer", "🙏", "😊", "🙂"
    ];

    public static IntencaoOferta Interpretar(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto) || texto.Length > InterpretadorResposta.MaxCaracteres) return IntencaoOferta.Ambigua;

        bool aceita = false, recusa = false, sai = false, concorda = false;
        foreach (var palavra in InterpretadorResposta.Palavras(texto))
        {
            if (Sair.Contains(palavra)) sai = true;
            else if (Recusar.Contains(palavra)) recusa = true;
            else if (Aceitar.Contains(palavra)) aceita = true;
            else if (Concordam.Contains(palavra)) concorda = true;
            else if (!Neutras.Contains(palavra)) return IntencaoOferta.Ambigua;
        }
        // "Não, pode me tirar": o não concorda com o sair. "Não quero": o não manda. "Não, aceito": ambígua.
        if (aceita) return sai || recusa ? IntencaoOferta.Ambigua : IntencaoOferta.Aceitar;
        if (sai) return IntencaoOferta.Sair;
        if (recusa) return IntencaoOferta.Recusar;
        return concorda ? IntencaoOferta.Aceitar : IntencaoOferta.Ambigua;
    }
}
