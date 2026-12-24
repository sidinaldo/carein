using System.Text;
using CareIn.Core.Servicos;

namespace CareIn.Core.Implantacao;

public sealed record ContatoVcard(string? Nome, IReadOnlyList<string> Telefones, string? Email, string? Nascimento);

/// <summary>===================== A AGENDA EXPORTADA (.vcf) =====================
/// É o que o iPhone, o Android e o Google Contatos geram ao compartilhar contatos. Versões 2.1, 3.0 e 4.0:
/// linhas dobradas, texto em quoted-printable (Android antigo) e campos agrupados ("item1.TEL"). A foto e
/// tudo o que não é nome, telefone, e-mail e nascimento é ignorado e não sai daqui.
/// =======================================================================</summary>
public static class LeitorDeVcard
{
    /// <summary>Maior que o da planilha: a agenda vem com as fotos dentro.</summary>
    public const int MaxBytes = 15 * 1024 * 1024;

    public static bool Reconhece(byte[] bytes, string? nome) =>
        nome?.EndsWith(".vcf", StringComparison.OrdinalIgnoreCase) == true
        || Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 64)).TrimStart('?', ' ', '\r', '\n')
            .StartsWith("BEGIN:VCARD", StringComparison.OrdinalIgnoreCase);

    public static List<ContatoVcard> Ler(byte[] bytes, int max)
    {
        if (bytes.Length > MaxBytes) throw new RegraDeNegocioException("O arquivo da agenda passa de 15 MB. Exporte sem as fotos ou em partes.");
        var contatos = new List<ContatoVcard>();
        string? fn = null, n = null, email = null, nascimento = null;
        var telefones = new List<string>();
        var dentro = false;
        foreach (var linha in Desdobrar(LeitorDePlanilha.Decodificar(bytes)))
        {
            var dois = linha.IndexOf(':');
            if (dois <= 0) continue;
            var partes = linha[..dois].Split(';');
            var campo = partes[0][(partes[0].LastIndexOf('.') + 1)..].Trim().ToUpperInvariant();
            if (campo == "BEGIN") { dentro = true; fn = n = email = nascimento = null; telefones = []; continue; }
            if (!dentro) continue;
            if (campo == "END")
            {
                dentro = false;
                if (contatos.Count >= max) throw new RegraDeNegocioException($"A agenda passa de {max} contatos. Exporte em partes.");
                var nome = Vazio(fn) ?? Vazio(n);
                if (nome is not null || telefones.Count > 0) contatos.Add(new(nome, telefones, email, nascimento));
                continue;
            }
            if (campo is not ("FN" or "N" or "TEL" or "EMAIL" or "BDAY")) continue;
            var valor = linha[(dois + 1)..];
            if (partes.Skip(1).Any(p => p.Contains("QUOTED-PRINTABLE", StringComparison.OrdinalIgnoreCase))) valor = QuotedPrintable(valor);
            switch (campo)
            {
                case "FN": fn ??= Texto(valor); break;
                // N é "Sobrenome;Nome;Do meio;Prefixo;Sufixo".
                case "N": n ??= string.Join(' ', NaOrdem(valor)); break;
                case "TEL": if (Vazio(valor) is { } t) telefones.Add(t.StartsWith("tel:", StringComparison.OrdinalIgnoreCase) ? t[4..] : t); break;
                case "EMAIL": email ??= Vazio(Texto(valor)); break;
                case "BDAY": nascimento ??= Vazio(valor); break;
            }
        }
        if (contatos.Count == 0) throw new RegraDeNegocioException("Não há nenhum contato neste arquivo da agenda.");
        return contatos;
    }

    private static IEnumerable<string> NaOrdem(string n)
    {
        var p = n.Split(';').Select(Texto).ToArray();
        return new[] { 3, 1, 2, 0, 4 }.Where(i => i < p.Length && p[i].Length > 0).Select(i => p[i]);
    }

    /// <summary>Linha que começa com espaço continua a anterior; em quoted-printable, a que termina em "=".</summary>
    private static IEnumerable<string> Desdobrar(string texto)
    {
        StringBuilder? atual = null;
        var quoted = false;
        foreach (var crua in texto.Split('\n'))
        {
            var l = crua.TrimEnd('\r');
            if (atual is not null && quoted && atual.Length > 0 && atual[^1] == '=') { atual.Length--; atual.Append(l); continue; }
            if (atual is not null && l.Length > 0 && l[0] is ' ' or '\t') { atual!.Append(l, 1, l.Length - 1); continue; }
            if (atual is not null) yield return atual.ToString();
            atual = new StringBuilder(l);
            quoted = l.Contains("QUOTED-PRINTABLE", StringComparison.OrdinalIgnoreCase);
        }
        if (atual is not null) yield return atual.ToString();
    }

    private static string QuotedPrintable(string s)
    {
        var bytes = new List<byte>(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '=' && i + 2 < s.Length && Uri.IsHexDigit(s[i + 1]) && Uri.IsHexDigit(s[i + 2]))
            {
                bytes.Add(Convert.ToByte(s.Substring(i + 1, 2), 16));
                i += 2;
            }
            else bytes.AddRange(Encoding.UTF8.GetBytes(s, i, 1));
        }
        return LeitorDePlanilha.Decodificar([.. bytes]);
    }

    private static string Texto(string s) => s.Replace("\\,", ",").Replace("\\;", ";").Replace("\\n", " ", StringComparison.OrdinalIgnoreCase).Trim();
    private static string? Vazio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
