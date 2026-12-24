namespace CareIn.Core.Seguranca;

/// <summary>Do User-Agent para algo que a clínica reconhece: "Chrome no Windows". Guardamos só isto,
/// nunca o texto cru. É o que o navegador DIZ ser: serve para a pessoa se reconhecer, não como prova.</summary>
public static class NomeDoNavegador
{
    // A ordem importa: quase todos também dizem "Chrome" e "Safari".
    private static readonly (string Marca, string Nome)[] Navegadores =
    [
        ("Edg", "Edge"), ("OPR/", "Opera"), ("SamsungBrowser/", "Samsung Internet"),
        ("Firefox/", "Firefox"), ("FxiOS/", "Firefox"), ("CriOS/", "Chrome"), ("Chrome/", "Chrome"), ("Safari/", "Safari")
    ];

    // iPhone e iPad dizem "like Mac OS X"; Android diz "Linux".
    private static readonly (string Marca, string Nome)[] Aparelhos =
    [
        ("iPhone", "no iPhone"), ("iPad", "no iPad"), ("Android", "no Android"), ("Windows", "no Windows"),
        ("CrOS", "no Chromebook"), ("Mac OS X", "no Mac"), ("Linux", "no Linux")
    ];

    public static string? De(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return null;
        var navegador = Achar(Navegadores, userAgent);
        var aparelho = Achar(Aparelhos, userAgent);
        if (navegador is null && aparelho is null) return null;
        return aparelho is null ? navegador : $"{navegador ?? "Navegador"} {aparelho}";
    }

    private static string? Achar((string Marca, string Nome)[] lista, string texto) =>
        lista.FirstOrDefault(x => texto.Contains(x.Marca, StringComparison.Ordinal)).Nome;
}
