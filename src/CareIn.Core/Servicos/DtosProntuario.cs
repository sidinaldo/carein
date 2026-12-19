namespace CareIn.Core.Servicos;

// ===================== PRONTUÁRIO SIMPLES (FASE 4, BLOCO 3) =====================

public sealed record CampoAnamnese(string Chave, string Rotulo, string Tipo);
public sealed record ModeloAnamneseDto(long Id, string Nome, long? EspecialidadeId, string? Especialidade, IReadOnlyList<CampoAnamnese> Campos, bool Ativo);
public sealed record DadosModeloAnamnese(string Nome, long? EspecialidadeId, IReadOnlyList<CampoAnamnese> Campos, bool Ativo = true);

/// <summary>Uma resposta de anamnese, já com a cópia do campo (rótulo e tipo) que vale para sempre.</summary>
public sealed record RespostaAnamnese(string Chave, string Rotulo, string Tipo, string? Valor);

/// <summary>Novo rascunho. Evolução: `Texto`. Anamnese: `ModeloId` + `Respostas` (chave → valor).</summary>
public sealed record NovoRegistroClinico(string Tipo, long? ConsultaId, string? Texto, long? ModeloId,
    IReadOnlyDictionary<string, string?>? Respostas);
public sealed record EdicaoRegistroClinico(string? Texto, IReadOnlyDictionary<string, string?>? Respostas);
public sealed record NovoAdendo(string Texto);

/// <summary>Um registro decifrado. `IntegridadeOk` = o texto bate com o selo da assinatura (assinado)
/// ou não há selo (rascunho). As ações vêm decididas pelo servidor.</summary>
public sealed record RegistroClinicoDto(
    long Id, string Tipo, string Estado, long? ConsultaId, string? Consulta, string Autor, string Profissional,
    string CriadoEm, string? AssinadoEm, string? Texto, string? Modelo, IReadOnlyList<RespostaAnamnese>? Respostas,
    bool IntegridadeOk, bool PodeEditar, bool PodeAssinar, bool PodeAdendar, IReadOnlyList<RegistroClinicoDto> Adendos);

public sealed record DocumentoClinicoDto(long Id, string Tipo, string Descricao, string TipoConteudo, long Tamanho,
    string EnviadoPor, string EnviadoEm);

public sealed record ConsultaDoProntuario(long Id, string Inicio, string Profissional, string Estado);

public sealed record ProntuarioDto(long PacienteId, string Paciente, string? Nascimento,
    IReadOnlyList<RegistroClinicoDto> Registros, IReadOnlyList<DocumentoClinicoDto> Documentos,
    IReadOnlyList<ConsultaDoProntuario> Consultas, IReadOnlyList<ModeloAnamneseDto> Modelos,
    ResumoProntuarioDto? Resumo = null);

public sealed record ArquivoDoProntuario(string Nome, string TipoConteudo, byte[] Conteudo);

public interface IServicoProntuario
{
    Task<ProntuarioDto> AbrirAsync(long pacienteId, CancellationToken ct);
    Task<RegistroClinicoDto> CriarAsync(long pacienteId, NovoRegistroClinico novo, CancellationToken ct);
    Task<RegistroClinicoDto> EditarAsync(long pacienteId, long registroId, EdicaoRegistroClinico edicao, CancellationToken ct);
    Task DescartarRascunhoAsync(long pacienteId, long registroId, CancellationToken ct);
    Task<RegistroClinicoDto> AssinarAsync(long pacienteId, long registroId, CancellationToken ct);
    Task<RegistroClinicoDto> AdendarAsync(long pacienteId, long registroId, NovoAdendo adendo, CancellationToken ct);
    Task<DocumentoClinicoDto> AnexarAsync(long pacienteId, string tipo, string descricao, byte[] conteudo, string? tipoAnunciado, CancellationToken ct);
    Task<ArquivoDoProntuario> BaixarAsync(long pacienteId, long documentoId, CancellationToken ct);
    Task<ArquivoDoProntuario> ExportarAsync(long pacienteId, CancellationToken ct);

    Task<IReadOnlyList<ModeloAnamneseDto>> ModelosAsync(CancellationToken ct);
    Task<ModeloAnamneseDto> CriarModeloAsync(DadosModeloAnamnese dados, CancellationToken ct);
    Task<ModeloAnamneseDto> AlterarModeloAsync(long id, DadosModeloAnamnese dados, CancellationToken ct);
}
