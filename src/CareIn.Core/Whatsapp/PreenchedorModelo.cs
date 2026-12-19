using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CareIn.Core.Servicos;
using CareIn.Core.Texto;

namespace CareIn.Core.Whatsapp;

/// <summary>Os valores de um template no momento do envio.
///
/// `Horario` é o da consulta JÁ NO FUSO DA CLÍNICA (`HorarioDaClinica`), não UTC: o paciente lê a hora
/// do relógio dele. `NomeProfissional` nulo vale o nome da clínica — a mensagem ainda fala em nome de
/// alguém.</summary>
public sealed record DadosDoModelo(
    string? NomePaciente, string NomeClinica, string? NomeProfissional, DateTime? Horario);

/// <summary>===================== AS VARIÁVEIS DE UM TEMPLATE =====================
///
/// Quem escreve o template usa NOMES (`{{nome}}`, `{{clinica}}`, `{{profissional}}`, `{{data}}`,
/// `{{hora}}`); a Meta só entende NÚMEROS (`{{1}}`, `{{2}}`), na ordem em que aparecem. Esta classe faz
/// a ponte nos dois sentidos — e é o único lugar que sabe disso. Copiada do Nexora, com as variáveis
/// da clínica no lugar das do CRM.
///
/// ⚠️ LISTA FECHADA, E SEM DADO CLÍNICO. Não existe variável de diagnóstico, motivo, exame ou
/// especialidade: o template sai por WhatsApp e pode ser lido por qualquer um com o celular na mão.
/// Variável livre também deixaria o template pedir um dado que o envio não tem, e a Meta recusa
/// parâmetro vazio (132000).
///
/// ⚠️ NÃO PODE COMEÇAR NEM TERMINAR COM VARIÁVEL: é regra da Meta, e ela rejeita o template na
/// revisão, dias depois. Recusar aqui poupa a espera.
/// ===================================================================================</summary>
public static class PreenchedorModelo
{
    public static readonly IReadOnlyList<string> Permitidas = ["nome", "clinica", "profissional", "data", "hora"];

    /// <summary>O teto da Meta para o corpo de um template.</summary>
    public const int TetoCorpo = 1024;

    private const string ListaParaTela = "{{nome}}, {{clinica}}, {{profissional}}, {{data}} ou {{hora}}";

    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    private static readonly Regex Variavel = new(@"\{\{\s*([^{}]*?)\s*\}\}", RegexOptions.Compiled);

    /// <summary>As variáveis do corpo, na ordem da primeira aparição. LANÇA
    /// `RegraDeNegocioException` com o que corrigir.</summary>
    public static IReadOnlyList<string> VariaveisDe(string corpo)
    {
        if (string.IsNullOrWhiteSpace(corpo))
            throw new RegraDeNegocioException("Escreva o texto do template.");
        if (corpo.Length > TetoCorpo)
            throw new RegraDeNegocioException($"O texto do template passa de {TetoCorpo} caracteres.");

        var ordem = new List<string>();
        foreach (Match m in Variavel.Matches(corpo))
        {
            var nome = m.Groups[1].Value.ToLowerInvariant();
            if (!Permitidas.Contains(nome))
                throw new RegraDeNegocioException(
                    $"A variável {{{{{m.Groups[1].Value}}}}} não existe. Use {ListaParaTela}.");
            if (!ordem.Contains(nome)) ordem.Add(nome);
        }

        var aparado = corpo.Trim();
        if (aparado.StartsWith("{{", StringComparison.Ordinal) || aparado.EndsWith("}}", StringComparison.Ordinal))
            throw new RegraDeNegocioException(
                "A Meta não aceita template que começa ou termina com variável. Escreva um texto antes e depois.");

        return ordem;
    }

    /// <summary>As variáveis do texto que NÃO estão na lista, na ordem em que aparecem — e só isso.
    /// Serve a quem escreve TEXTO LIVRE com as mesmas variáveis: lá não há revisão da Meta, então o
    /// teto e o "não começar com variável" não valem. A lista fechada continua obrigatória.</summary>
    public static IReadOnlyList<string> Desconhecidas(string texto) =>
        Variavel.Matches(texto)
            .Select(m => m.Groups[1].Value)
            .Where(nome => !Permitidas.Contains(nome.ToLowerInvariant()))
            .Distinct()
            .ToList();

    /// <summary>O corpo como a Meta quer: cada nome trocado pelo número da sua posição.</summary>
    public static string ParaMeta(string corpo, IReadOnlyList<string> variaveis) =>
        Variavel.Replace(corpo, m =>
        {
            var indice = IndiceDe(variaveis, m.Groups[1].Value);
            return "{{" + (indice + 1).ToString(CultureInfo.InvariantCulture) + "}}";
        });

    /// <summary>Os parâmetros do envio, na ordem das variáveis.</summary>
    public static IReadOnlyList<string> Valores(IReadOnlyList<string> variaveis, DadosDoModelo dados)
    {
        var comHora = variaveis.Contains("hora");
        return variaveis.Select(v => Valor(v, dados, comHora)).ToList();
    }

    /// <summary>As variáveis que ESTE envio não tem como preencher (hoje: data e hora sem consulta).
    /// Decisão do Muse: template só sai com todas preenchidas — nada de mensagem com buraco.</summary>
    public static IReadOnlyList<string> Faltando(IReadOnlyList<string> variaveis, DadosDoModelo dados) =>
        dados.Horario is null ? variaveis.Where(v => v is "data" or "hora").ToList() : [];

    /// <summary>O texto que o paciente vai ler — o que fica na conversa.</summary>
    public static string Preencher(string corpo, DadosDoModelo dados)
    {
        var comHora = TemHora(corpo, []);
        return Variavel.Replace(corpo, m => Valor(m.Groups[1].Value.ToLowerInvariant(), dados, comHora));
    }

    /// <summary>O texto pede a hora à parte? Sem `{{hora}}`, a `{{data}}` já leva a hora junto.</summary>
    private static bool TemHora(string corpo, IReadOnlyList<string> variaveis) =>
        variaveis.Contains("hora") || Variavel.Matches(corpo).Any(m => m.Groups[1].Value.Trim().Equals("hora", StringComparison.OrdinalIgnoreCase));

    /// <summary>Exemplos para a revisão da Meta: ela exige um valor por variável ao criar.</summary>
    public static IReadOnlyList<string> Exemplos(IReadOnlyList<string> variaveis) =>
        Valores(variaveis, new DadosDoModelo(
            "Maria", "Clínica Exemplo", "Dra. Ana Souza", new DateTime(2026, 3, 18, 14, 30, 0)));

    /// <summary>Os dados de exemplo da PRÉVIA da tela ("como o paciente recebe"): o nome da clínica é o
    /// de verdade; paciente, profissional e horário são exemplos.</summary>
    public static DadosDoModelo DadosDeExemplo(string nomeClinica) =>
        DadosDeExemplo(nomeClinica, DateTime.UtcNow);

    /// <summary>O horário de exemplo é sempre FUTURO e legível (Muse): o próximo dia útil a partir de
    /// depois de amanhã, às 15:30. Uma data passada na prévia parece erro.</summary>
    public static DadosDoModelo DadosDeExemplo(string nomeClinica, DateTime agora)
    {
        var dia = agora.Date.AddDays(2);
        while (dia.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) dia = dia.AddDays(1);
        return new("Maria", nomeClinica, "Dra. Ana Souza", dia.AddHours(15).AddMinutes(30));
    }

    /// <summary>O valor de exemplo de cada variável, para a prévia ao vivo enquanto se escreve.
    /// `data_e_hora` é a `{{data}}` de um texto que não tem `{{hora}}` ("seg 21/12 às 15:30").</summary>
    public static IReadOnlyDictionary<string, string> ValoresDeExemplo(string nomeClinica)
    {
        var dados = DadosDeExemplo(nomeClinica);
        var valores = Permitidas.ToDictionary(v => v, v => Valor(v, dados, comHora: true));
        valores["data_e_hora"] = Valor("data", dados, comHora: false);
        return valores;
    }

    /// <summary>O texto como o paciente lê, com dados de exemplo. Aceita o corpo por NOME (`{{nome}}`) e
    /// o NUMERADO que veio da Meta (`{{1}}` = a 1ª de `variaveis`). Nada de `{{1}}` cru na tela.</summary>
    public static string Previa(string corpo, IReadOnlyList<string> variaveis, string nomeClinica)
    {
        var dados = DadosDeExemplo(nomeClinica);
        var comHora = TemHora(corpo, variaveis);
        return Variavel.Replace(corpo, m =>
        {
            var chave = m.Groups[1].Value.Trim().ToLowerInvariant();
            if (int.TryParse(chave, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
                chave = n >= 1 && n <= variaveis.Count ? variaveis[n - 1] : "";
            return Permitidas.Contains(chave) ? Valor(chave, dados, comHora) : "…";
        });
    }

    /// <summary>O nome que a recepção lê: `lembrete_da_consulta` vira "Lembrete da consulta".</summary>
    public static string NomeLegivel(string nome)
    {
        var t = (nome ?? "").Replace('_', ' ').Trim();
        while (t.Contains("  ", StringComparison.Ordinal)) t = t.Replace("  ", " ", StringComparison.Ordinal);
        return t.Length == 0 ? nome ?? "" : char.ToUpper(t[0], Br) + t[1..];
    }

    /// <summary>O nome do template na Meta: minúsculas, números e `_`. "Lembrete da consulta" vira
    /// `lembrete_da_consulta`.</summary>
    public static string NomeParaMeta(string nome)
    {
        var semAcento = new StringBuilder();
        foreach (var c in (nome ?? "").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            semAcento.Append(c);
        }

        var saida = new StringBuilder();
        foreach (var c in semAcento.ToString().ToLowerInvariant())
        {
            if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) saida.Append(c);
            else if (saida.Length > 0 && saida[^1] != '_') saida.Append('_');
        }

        var final = saida.ToString().Trim('_');
        if (final.Length == 0)
            throw new RegraDeNegocioException("Dê um nome ao template, com letras ou números.");
        if (final.Length > 512) final = final[..512].TrimEnd('_');
        return final;
    }

    private static string Valor(string variavel, DadosDoModelo dados, bool comHora)
    {
        switch (variavel)
        {
            case "nome":
                // Sem nome de verdade (só o telefone), "paciente" — a Meta recusa parâmetro vazio.
                return NomeDePessoa.Primeiro(dados.NomePaciente) ?? "paciente";

            case "profissional":
                // O nome como está no cadastro ("Dra. Ana Souza"): o primeiro pedaço seria o título.
                return string.IsNullOrWhiteSpace(dados.NomeProfissional)
                    ? dados.NomeClinica
                    : dados.NomeProfissional.Trim();

            case "data":
                // ⚠️ Sem consulta, FALHA ALTO: um lembrete com a data errada ou vazia é pior que nenhum.
                // "seg 21/12": o dia da semana é o que o paciente confere primeiro (Muse). Texto sem
                // {{hora}} ("sua consulta das {{data}}") leva a hora junto: "seg 21/12 às 15:30".
                var h = HorarioOuFalha(dados);
                return comHora ? DataLegivel(h) : DataLegivel(h) + " às " + h.ToString("HH:mm", CultureInfo.InvariantCulture);

            case "hora":
                return HorarioOuFalha(dados).ToString("HH:mm", Br);

            default:
                return dados.NomeClinica;
        }
    }

    private static readonly string[] DiasCurtos = ["dom", "seg", "ter", "qua", "qui", "sex", "sáb"];

    /// <summary>"seg 21/12": dia da semana curto, sem ponto, e dia/mês.</summary>
    public static string DataLegivel(DateTime d) =>
        DiasCurtos[(int)d.DayOfWeek] + " " + d.ToString("dd/MM", CultureInfo.InvariantCulture);

    private static DateTime HorarioOuFalha(DadosDoModelo dados) =>
        dados.Horario ?? throw new RegraDeNegocioException(
            "Este template usa {{data}} ou {{hora}}, e este envio não tem consulta marcada.");

    private static int IndiceDe(IReadOnlyList<string> variaveis, string nome)
    {
        var chave = nome.Trim().ToLowerInvariant();
        for (var i = 0; i < variaveis.Count; i++)
            if (variaveis[i] == chave) return i;
        throw new RegraDeNegocioException($"A variável {{{{{nome}}}}} não está na lista do template.");
    }
}
