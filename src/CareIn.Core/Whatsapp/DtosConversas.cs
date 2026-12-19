namespace CareIn.Core.Whatsapp;

// ==================================================================== conversas (a recepção)

/// <summary>Uma linha da lista de conversas. `OptOut` = o número pediu para não receber automática.
/// `Pacientes` = os pacientes ativos com este telefone (o elo é a chave do telefone; vazio = ninguém
/// cadastrado ainda; mais de um = a família que usa o mesmo número).</summary>
public sealed record ConversaResumoDto(
    long Id, long ConexaoId, string ConexaoNome, string Canal, string Telefone, string TelefoneFormatado,
    string? NomePerfil, DateTime UltimaMensagemEm, string? UltimaMensagemDirecao, string? UltimaMensagemPrevia,
    int NaoLidas, DateTime? AguardandoDesde, bool OptOut, IReadOnlyList<PacienteDaConversa>? Pacientes = null);

public sealed record PacienteDaConversa(long Id, string Nome);

/// <summary>`Aguardando` e `AguardandoMaisAntiga` contam TODAS as conversas da clínica (não só esta página
/// nem só a busca): a tela abre na que espera resposta há mais tempo.</summary>
public sealed record PaginaConversasDto(IReadOnlyList<ConversaResumoDto> Itens, int Pagina, bool TemMais,
    int Aguardando = 0, long? AguardandoMaisAntiga = null);

/// <summary>A conversa aberta: o cabeçalho, o que dá para enviar AGORA e as mensagens (as mais
/// recentes; `TemAnteriores` = há mais para trás, pedidas com `antes`).</summary>
public sealed record ConversaDto(
    ConversaResumoDto Conversa, EnvioDaConversaDto Envio, IReadOnlyList<MensagemDto> Mensagens, bool TemAnteriores,
    IReadOnlyList<AgendaNaConversaDto>? Agenda = null);

/// <summary>Ao lado da conversa, para cada paciente do número: a próxima consulta e o que dá para
/// fazer dela AGORA, já decidido aqui (a tela só mostra). Nulo para quem não vê a agenda.
/// `NaListaDeEspera` = já tem entrada ativa (aguardando ou com vaga oferecida).</summary>
public sealed record AgendaNaConversaDto(
    long PacienteId, string Nome, ProximaConsultaDto? Proxima, bool NaListaDeEspera, AcoesNaConversaDto Acoes);

/// <summary>`Inicio` em hora local da clínica (yyyy-MM-ddTHH:mm). `Estado` em texto minúsculo.</summary>
public sealed record ProximaConsultaDto(long Id, string Inicio, string Fim, string ProfissionalNome, string Estado, bool Encaixe);

/// <summary>`Confirmar` = agendada e ainda por vir; `Remarcar` = agendada ou confirmada; `Marcar` =
/// sem próxima consulta; `ListaDeEspera` = quem agenda, e ainda fora da lista.</summary>
public sealed record AcoesNaConversaDto(bool Confirmar, bool Remarcar, bool Marcar, bool ListaDeEspera);

/// <summary>A regra de envio já decidida pelo backend — a tela só mostra.
/// `TextoLivre` falso vem com `Motivo` (janela fechada, oficial fora do plano). `Modelos` são os
/// templates aprovados da conta (WABA) deste número que dá para mandar à mão.</summary>
public sealed record EnvioDaConversaDto(
    bool TextoLivre, string? Motivo, JanelaWhatsapp? Janela, IReadOnlyList<ModeloParaConversaDto> Modelos,
    AnexoDaConversaDto? Anexo = null);

/// <summary>O anexo que dá para mandar AGORA, decidido aqui: `Pode` falso vem com `Motivo` (a tela
/// avisa antes de tentar). `LimiteFotoBytes` só no oficial (a Meta aceita foto até 5 MB).
/// `Aceitos` = os tipos (mime) para o seletor de arquivo.</summary>
public sealed record AnexoDaConversaDto(
    bool Pode, string? Motivo, long LimiteBytes, long? LimiteFotoBytes, int TetoLegenda, IReadOnlyList<string> Aceitos);

/// <summary>O arquivo que a recepção escolheu, como chegou na requisição. O tipo que vale é o do
/// conteúdo (`ValidadorMidia.DetectarTipo`), não o anunciado.</summary>
public sealed record AnexoParaEnviar(byte[] Conteudo, string? NomeArquivo, string? MimeAnunciado, string? Legenda);

/// <summary>`Previa` = o template preenchido para ESTE paciente: o que ele vai ler.</summary>
public sealed record ModeloParaConversaDto(long Id, string Nome, string Previa);

/// <summary>`Situacao`: recebida, enviando, enviada, entregue, lida, falhou, incerta, nao_saiu.</summary>
public sealed record MensagemDto(
    long Id, string Direcao, string? Texto, DateTime Quando, string Situacao, string? Erro,
    string? Origem, string? EnviadaPor, string? Modelo, MidiaDto? Midia, bool Historico, DateTime? EditadaEm);

/// <summary>O anexo. `Estado`: anunciada (sem download previsto), pendente, baixada, recusada,
/// falhou, apagada. `PodeBaixar` só com o arquivo guardado; o download é `GET api/midias/{mensagemId}`.</summary>
public sealed record MidiaDto(
    string Tipo, string? Nome, string Estado, string? Mime, long? TamanhoBytes, string? Motivo,
    DateTime? ExpiraEm, bool PodeBaixar);

public sealed record NovaMensagemTexto(string Texto);
public sealed record NovaMensagemModelo(long ModeloId);

/// <summary>`Resultado`: enviada, falhou, incerta. A linha fica na conversa nos três casos.</summary>
public sealed record EnvioDto(long MensagemId, string Resultado, string? Erro);

public sealed record AlteracaoOptOut(bool Ativo, string? Motivo);

public interface IServicoConversas
{
    Task<PaginaConversasDto> ListarAsync(int pagina, string? busca, CancellationToken ct);
    Task<ConversaDto> ObterAsync(long id, long? antes, CancellationToken ct);
    Task MarcarLidaAsync(long id, CancellationToken ct);
    Task<EnvioDto> EnviarTextoAsync(long id, NovaMensagemTexto nova, CancellationToken ct);
    Task<EnvioDto> EnviarModeloAsync(long id, NovaMensagemModelo nova, CancellationToken ct);
    Task<EnvioDto> EnviarAnexoAsync(long id, AnexoParaEnviar anexo, CancellationToken ct);
    Task AlterarOptOutAsync(long id, AlteracaoOptOut alteracao, CancellationToken ct);
}

// ==================================================================== templates (o dono)

public sealed record NovoModelo(string Nome, string Corpo, string? Idioma, string? WabaId);

/// <summary>Um template na tela. As ações vêm decididas (`PodeEditar`…): a tela só mostra.</summary>
public sealed record ModeloDto(
    long Id, string Nome, string Categoria, string Idioma, string Corpo, IReadOnlyList<string> Variaveis,
    string Status, string StatusRotulo, string StatusTom, string? MotivoRejeicao,
    string? Qualidade, string? QualidadeTom, DateTime AtualizadoEm,
    bool PodeEditar, bool PodeSubmeter, bool PodeAtualizar, bool PodeExcluir, string? UsadoPor,
    string? Titulo = null, string? Previa = null);

public sealed record NumeroDaContaDto(long ConexaoId, string Nome, string? Numero);

public sealed record ContaDosModelosDto(
    string WabaId, string Rotulo, IReadOnlyList<NumeroDaContaDto> Numeros, bool SemNumero, string? Aviso,
    IReadOnlyList<ModeloDto> Modelos);

/// <summary>`VariaveisPermitidas` para a ajuda da tela; `EscolherConta` = há mais de uma conta.</summary>
public sealed record ModelosDaClinicaDto(
    bool EscolherConta, IReadOnlyList<string> VariaveisPermitidas, IReadOnlyList<ContaDosModelosDto> Contas,
    IReadOnlyDictionary<string, string>? Exemplos = null);

public interface IServicoModelos
{
    Task<ModelosDaClinicaDto> ListarAsync(CancellationToken ct);
    Task<long> CriarAsync(NovoModelo novo, CancellationToken ct);
    Task EditarAsync(long id, NovoModelo novo, CancellationToken ct);
    Task<ModeloDto> SubmeterAsync(long id, CancellationToken ct);
    Task<ModeloDto> AtualizarAsync(long id, CancellationToken ct);
    Task ExcluirAsync(long id, CancellationToken ct);
    Task<TesteDeModeloDto> TestarAsync(long id, TesteDeModelo teste, CancellationToken ct);
}

/// <summary>Testar um template aprovado mandando-o, com dados de exemplo, a um número da própria clínica.</summary>
public sealed record TesteDeModelo(string? Telefone);
public sealed record TesteDeModeloDto(string Para, string Texto);

// ==================================================================== mídia

/// <summary>O arquivo para o download autenticado. `Conteudo` é aberto do armazenamento privado.</summary>
public sealed record ArquivoParaBaixar(Stream Conteudo, string Mime, string NomeArquivo);

public interface IServicoMidias
{
    /// <summary>Só da clínica do contexto e só com o arquivo guardado; senão, 404.</summary>
    Task<ArquivoParaBaixar> AbrirAsync(long mensagemId, CancellationToken ct);
}

/// <summary>O armazenamento PRIVADO das mídias: fora de pasta servida, chave sorteada, sem extensão.</summary>
public interface IArmazenamentoMidia
{
    /// <summary>Grava e devolve a chave (`{clinica}/{aaaa}/{mm}/{sorteado}`).</summary>
    Task<string> GravarAsync(long clinicaId, DateTime quando, byte[] conteudo, CancellationToken ct);
    /// <summary>Nulo quando o arquivo não está lá.</summary>
    Stream? Abrir(long clinicaId, string chave);
    /// <summary>Sem erro se já não existia.</summary>
    void Apagar(long clinicaId, string chave);
}
