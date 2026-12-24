using CareIn.Core.Implantacao;

namespace CareIn.Core.Servicos;

/// <summary>Um tipo na escolha. `PedeAreas` = multiprofissional; `EhArea` = pode ser uma das áreas dela.</summary>
public sealed record OpcaoDeTipoDeClinica(string Tipo, string Nome, string Descricao, bool PedeAreas, bool EhArea);

/// <summary>O que o modelo traz, antes de existir a clínica (tela do operador).</summary>
public sealed record PreviaDoModelo(IReadOnlyList<string> Especialidades, IReadOnlyList<TipoConsultaDoModelo> TiposConsulta);

/// <summary>`Situacao`: "nova" (a clínica não tem), "ativa" ou "desativada". `Marcada` é como a linha abre
/// na conferência.</summary>
public sealed record EspecialidadeNaConferencia(string Nome, string Situacao, bool Marcada);

/// <summary>`DuracaoMinutos` é a que vale na clínica; se ela ainda não tem o tipo, a sugerida.</summary>
public sealed record TipoConsultaNaConferencia(string Nome, string Situacao, bool Marcada, int DuracaoMinutos, int DuracaoSugerida);

/// <summary>A conferência do dono: o modelo do tipo pedido contra o que a clínica já tem. `TipoSalvo` nulo =
/// clínica criada antes dos modelos. `ForaDoModelo` são os cadastros ativos que o modelo não conhece: só
/// informa, porque aplicar o modelo não mexe neles.</summary>
public sealed record ConferenciaDoModelo(
    string? TipoSalvo, IReadOnlyList<string> AreasSalvas, string? Tipo, IReadOnlyList<string> Areas,
    IReadOnlyList<OpcaoDeTipoDeClinica> Opcoes,
    IReadOnlyList<EspecialidadeNaConferencia> Especialidades, IReadOnlyList<TipoConsultaNaConferencia> TiposConsulta,
    IReadOnlyList<string> ForaDoModelo);

public sealed record EscolhaDeEspecialidade(string Nome, bool Marcada);
public sealed record EscolhaDeTipoConsulta(string Nome, bool Marcada, int DuracaoMinutos);

public sealed record AplicacaoDoModelo(string? Tipo, IReadOnlyList<string>? Areas,
    IReadOnlyList<EscolhaDeEspecialidade>? Especialidades, IReadOnlyList<EscolhaDeTipoConsulta>? TiposConsulta);

public sealed record ModeloAplicado(int Criados, int Reativados, int Desativados, int DuracoesAlteradas, ConferenciaDoModelo Conferencia);
