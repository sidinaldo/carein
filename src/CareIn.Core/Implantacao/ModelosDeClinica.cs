using CareIn.Core.Entidades;
using CareIn.Core.Servicos;

namespace CareIn.Core.Implantacao;

public sealed record TipoConsultaDoModelo(string Nome, int DuracaoMinutos);

/// <summary>O que um tipo de clínica traz pronto. O preço nunca vem: cada clínica informa o seu.</summary>
public sealed record ModeloDeClinica(IReadOnlyList<string> Especialidades, IReadOnlyList<TipoConsultaDoModelo> TiposConsulta);

/// <summary>===================== O CATÁLOGO DE MODELOS =====================
/// Especialidades e tipos de consulta com que cada tipo de clínica começa. Fica no código, e não no
/// banco: muda junto com a versão, é igual para todas as clínicas e não tem tela de edição.
///
/// As durações são um ponto de partida, a validar com as clínicas do piloto. Os nomes das especialidades
/// não se repetem entre áreas, para a clínica multiprofissional não juntar duas coisas diferentes.
/// =======================================================================</summary>
public static class ModelosDeClinica
{
    private sealed record Definicao(string Nome, string Descricao, string[] Especialidades, (string Nome, int Minutos)[] Tipos);

    private static readonly IReadOnlyDictionary<TipoClinica, Definicao> Catalogo = new Dictionary<TipoClinica, Definicao>
    {
        [TipoClinica.ConsultorioMedico] = new("Consultório médico", "Uma ou mais especialidades médicas",
            ["Clínica geral", "Cardiologia", "Dermatologia", "Ginecologia", "Ortopedia", "Pediatria"],
            [("Consulta", 30), ("Retorno", 20)]),
        [TipoClinica.Odontologia] = new("Odontologia", "Dentistas, ortodontia e implantes",
            ["Odontologia geral", "Ortodontia", "Endodontia", "Implantodontia", "Odontopediatria"],
            [("Avaliação", 30), ("Limpeza", 40), ("Procedimento", 60), ("Manutenção de aparelho", 20)]),
        [TipoClinica.Psicologia] = new("Psicologia", "Atendimento individual, infantil e de casal",
            ["Psicologia clínica", "Psicologia infantil", "Terapia de casal"],
            [("Primeira sessão", 60), ("Sessão", 50)]),
        [TipoClinica.Fisioterapia] = new("Fisioterapia", "Reabilitação, pilates e RPG",
            ["Fisioterapia ortopédica", "Fisioterapia neurológica", "Pilates", "RPG"],
            [("Avaliação", 60), ("Sessão", 50)]),
        [TipoClinica.Nutricao] = new("Nutrição", "Consulta e acompanhamento nutricional",
            ["Nutrição clínica", "Nutrição esportiva"],
            [("Primeira consulta", 60), ("Retorno", 30)]),
        [TipoClinica.Estetica] = new("Estética", "Facial, corporal e depilação a laser",
            ["Estética facial", "Estética corporal", "Depilação a laser"],
            [("Avaliação", 30), ("Sessão facial", 60), ("Sessão corporal", 60)]),
        [TipoClinica.Multiprofissional] = new("Multiprofissional", "Mais de uma área na mesma clínica", [], []),
        [TipoClinica.Outro] = new("Outro", "Começa só com um tipo de consulta", [], [("Consulta", 30)])
    };

    /// <summary>As áreas que uma clínica multiprofissional pode juntar.</summary>
    public static readonly IReadOnlyList<TipoClinica> Areas =
        Enum.GetValues<TipoClinica>().Where(t => t is not (TipoClinica.Multiprofissional or TipoClinica.Outro)).ToList();

    public static string Nome(TipoClinica tipo) => Catalogo[tipo].Nome;
    public static string Descricao(TipoClinica tipo) => Catalogo[tipo].Descricao;

    /// <summary>O modelo do tipo. Na multiprofissional, a soma das áreas: nome igual com a mesma duração
    /// entra uma vez; com duração diferente, cada um leva o nome da área ("Avaliação (Fisioterapia)").</summary>
    public static ModeloDeClinica Montar(TipoClinica tipo, IReadOnlyCollection<TipoClinica> areas)
    {
        var partes = tipo == TipoClinica.Multiprofissional ? Areas.Where(areas.Contains).ToList() : [tipo];
        var tipos = partes.SelectMany(a => Catalogo[a].Tipos.Select(t => (Area: a, t.Nome, t.Minutos))).ToList();
        var divergentes = tipos.GroupBy(t => t.Nome).Where(g => g.Select(t => t.Minutos).Distinct().Count() > 1)
            .Select(g => g.Key).ToHashSet();
        return new ModeloDeClinica(
            partes.SelectMany(a => Catalogo[a].Especialidades).Distinct().ToList(),
            tipos.Select(t => new TipoConsultaDoModelo(divergentes.Contains(t.Nome) ? $"{t.Nome} ({Nome(t.Area)})" : t.Nome, t.Minutos))
                .Distinct().ToList());
    }

    /// <summary>Confere o que veio da tela: tipo conhecido e, na multiprofissional, pelo menos uma área.
    /// Fora dela as áreas não valem e são ignoradas.</summary>
    public static (TipoClinica Tipo, TipoClinica[] Areas) Ler(string? tipo, IReadOnlyList<string>? areas)
    {
        if (string.IsNullOrWhiteSpace(tipo)) throw new RegraDeNegocioException("Escolha o tipo de clínica.");
        var t = TextosClinica.Tipo.DoTexto(tipo.Trim()) ?? throw new RegraDeNegocioException("Tipo de clínica desconhecido.");
        if (t != TipoClinica.Multiprofissional) return (t, []);
        var lidas = (areas ?? []).Select(a => TextosClinica.Tipo.DoTexto(a?.Trim())).ToList();
        if (lidas.Count == 0) throw new RegraDeNegocioException("Marque pelo menos uma área que a clínica atende.");
        if (lidas.Any(a => a is null || !Areas.Contains(a.Value))) throw new RegraDeNegocioException("Área de atendimento desconhecida.");
        return (t, Areas.Where(a => lidas.Contains(a)).ToArray());
    }
}
