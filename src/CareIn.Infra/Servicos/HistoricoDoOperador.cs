using System.Globalization;
using System.Text.RegularExpressions;
using CareIn.Core.Entidades;
using CareIn.Core.Implantacao;

namespace CareIn.Infra.Servicos;

/// <summary>A trilha guarda o detalhe em forma de código (`percentual:20;cobrancas:3`), que serve para
/// auditar. Aqui ele vira a frase que o operador lê. Formato desconhecido = sem detalhe, nunca o código.</summary>
public static class HistoricoDoOperador
{
    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    /// <param name="planos">Nome do plano por id e por código (a trilha usa os dois).</param>
    /// <param name="pessoas">Nome por id de usuário.</param>
    public static string? Detalhe(string acao, string? alvo, IReadOnlyDictionary<string, string> planos, IReadOnlyDictionary<long, string> pessoas)
    {
        if (string.IsNullOrEmpty(alvo)) return null;
        // O motivo é texto livre (pode ter `;` e `:`) e vem sempre no fim.
        var corte = alvo.StartsWith("motivo:", StringComparison.Ordinal) ? 0 : alvo.IndexOf(";motivo:", StringComparison.Ordinal);
        var motivo = corte < 0 ? null : alvo[(alvo.IndexOf("motivo:", corte, StringComparison.Ordinal) + 7)..].Trim();
        var campos = (corte < 0 ? alvo : alvo[..corte]).Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split(':', 2)).GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First().Length > 1 ? g.First()[1] : "");
        string Campo(string nome) => campos.GetValueOrDefault(nome, "");
        int? Numero(string nome) => int.TryParse(Campo(nome), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
        string? Reais(string nome) => Numero(nome) is { } c ? (c / 100m).ToString("C", Br) : null;

        var frase = acao switch
        {
            AcoesTrilha.DescontoConcedido when Numero("percentual") is { } p && Numero("cobrancas") is { } n =>
                $"{p}% em {Plural(n, "cobrança", "cobranças")}",
            AcoesTrilha.DescontoEncerrado when Numero("percentual") is { } p && Numero("restavam") is { } n =>
                $"era de {p}%, {(n == 1 ? "faltava" : "faltavam")} {Plural(n, "cobrança", "cobranças")}",
            AcoesTrilha.ClinicaCriada when TextosClinica.Tipo.DoTexto(Campo("tipo")) is { } tipo => $"modelo {ModelosDeClinica.Nome(tipo)}",
            AcoesTrilha.PlanoDaClinicaAlterado => Plano(Campo("plano"), Campo("ate"), planos),
            AcoesTrilha.LimiteConexoesAlterado => Limite(Campo("limite_conexoes"), campos.ContainsKey("do_plano")),
            AcoesTrilha.WhatsappOficialAlterado => Campo("whatsapp_oficial") switch
            {
                "ligado" => "liberado para esta clínica", "desligado" => "liberação retirada", _ => null
            },
            AcoesTrilha.ConviteReenviadoPeloOperador or AcoesTrilha.LinkNovaSenhaGerado when Numero("usuario") is { } id => pessoas.GetValueOrDefault(id) is { } nome ? $"para {nome}" : null,
            AcoesTrilha.CobrancaPaga => Reais("valor"),
            AcoesTrilha.CobrancaRecusada when Reais("esperado") is { } e && Reais("veio") is { } v => $"esperado {e}, recebido {v}",
            AcoesTrilha.DemonstracaoAlterada => alvo is "marcada" or "desmarcada" ? alvo : null,
            _ => null
        };
        return string.IsNullOrEmpty(motivo) ? frase : frase is null ? $"motivo: {motivo}" : $"{frase}, motivo: {motivo}";
    }

    private static string? Plano(string troca, string ate, IReadOnlyDictionary<string, string> planos)
    {
        var lados = troca.Split("->");
        if (lados.Length != 2 || planos.GetValueOrDefault(lados[1]) is not { } depois) return null;
        var antes = planos.GetValueOrDefault(lados[0]);
        var prazo = DateOnly.TryParseExact(ate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dia)
            ? $", até {dia.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}" : "";
        return (antes is null || antes == depois ? depois : $"de {antes} para {depois}") + prazo;
    }

    private static string? Limite(string troca, bool doPlano)
    {
        var m = Regex.Match(troca, @"^(\d*)->(\d+)$");
        if (!m.Success) return null;
        var depois = Plural(int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), "número", "números");
        if (doPlano) return $"voltou ao limite do plano, {depois}";
        return m.Groups[1].Length == 0 ? depois : $"de {m.Groups[1].Value} para {depois}";
    }

    private static string Plural(int n, string um, string varios) => $"{n} {(n == 1 ? um : varios)}";
}
