namespace CareIn.Core.Whatsapp;

/// <summary>A situação do número oficial na Meta, pronta para a tela (ver `SituacaoNaMeta.ParaTela`).
/// Os tons são os de `SituacaoNaMeta`: ok, atencao, perigo, neutro.</summary>
public sealed record SituacaoMetaDto(
    string Qualidade, string QualidadeTom, string Limite,
    string Conta, string ContaTom, string? Motivo, DateTime? AtualizadaEm, string? Alerta);

// ==================================================================== conexões (bloco 4)

/// <summary>Uma conexão como a tela a vê. Os segredos nunca saem: só SE existem.
/// `SoRecebe` = número oficial com o oficial desligado pelo operador: recebe e não envia.</summary>
public sealed record ConexaoDto(
    long Id, string Nome, string Canal, string Status,
    string? Numero, string? NumeroAnterior, string? PerfilNome, string? PerfilFotoUrl,
    DateTime? ConectadoEm, DateTime? DesconectadoEm,
    int Conversas, bool PodeRemover, string? MotivoNaoRemove,
    string? PhoneNumberId, string? WabaId, bool TokenConfigurado, bool AppSecretConfigurado,
    string? VerifyToken, DateTime? WebhookVerificadoEm, bool ViaMeta,
    bool SoRecebe, SituacaoMetaDto? Meta, bool Coexistencia, string? Importacao,
    // O provedor recusou ESTE número na última conferência. Fica gravado: a lista e a conferência
    // dizem a mesma coisa.
    string? Problema = null,
    SituacaoNumeroDto? Situacao = null);

/// <summary>A situação do número, pronta para a tela (ver `SituacaoDoNumero`). `VerificadaEm` é a hora
/// da última conferência no provedor; nula = nunca conferido.</summary>
public sealed record SituacaoNumeroDto(string Codigo, string Tom, string Texto, string? Explicacao, bool Envia, DateTime? VerificadaEm);

/// <summary>O estado EFETIVO de um envio automático (ver `SituacaoDoEnvio`): a frase, a versão curta do
/// menu, a causa e onde corrige (`Acao` e `Rota`). `Codigo`: desligado, ok, limitado ou nao_envia.</summary>
public sealed record SituacaoEnvioDto(string Codigo, string Tom, string Texto, string Curto, string? Causa, string? Acao, string? Rota);

/// <summary>A tela inteira. `OficialLiberado` é a chave do operador: desligada, o oficial não é
/// oferecido na criação e a tela de templates some (`TemplatesVisiveis`). `CadastroMeta` nulo = o
/// botão "Conectar com a Meta" não aparece (o app da Meta do CareIn não está configurado).</summary>
public sealed record ConexoesDto(
    IReadOnlyList<ConexaoDto> Itens, bool OficialLiberado, bool TemplatesVisiveis,
    CadastroMetaDto? CadastroMeta, string? AvisoOficial,
    int Limite, int EmUso, bool PodeAdicionar,
    // false = este ambiente não tem a Evolution (o canal por QR está desligado): a tela explica, não erra.
    bool QrConfigurado = true);

/// <summary>`PodeConectar`/`Coexistencia`: o que a política do app da Meta libera para ESTA clínica
/// (app ainda em desenvolvimento = só as clínicas liberadas). A tela só desenha; a rota confere de novo.</summary>
public sealed record CadastroMetaDto(string AppId, string ConfigId, string Versao, bool PodeConectar, bool Coexistencia);

/// <summary>Nova conexão. Canal `evolution` (QR) ou `cloud_api` (modo avançado, com as credenciais).
/// O canal escolhido aqui NUNCA troca depois.</summary>
public sealed record NovaConexao(
    string Nome, string? Canal = null, string? PhoneNumberId = null, string? WabaId = null,
    string? AccessToken = null, string? AppSecret = null);

public sealed record RenomearConexao(string Nome);
public sealed record PareamentoConexao(string Numero);
public sealed record CredenciaisCloud(string? AccessToken, string? AppSecret);
public sealed record ConexaoPelaMeta(string Nome, string Codigo, string WabaId, string? PhoneNumberId, bool Coexistencia = false);
public sealed record ReconexaoPelaMeta(string Codigo, string WabaId, string? PhoneNumberId);

public sealed record StatusConexaoDto(string Estado, bool Conectado);
public sealed record QrCodeDto(string? Base64, string? Codigo, string? PairingCode, string Estado, bool Conectado);
public sealed record TesteConexaoDto(
    bool Ok, string? Numero, string? NomeVerificado, string? Qualidade, bool WebhookVerificado,
    IReadOnlyList<string> Problemas);
public sealed record EventoConexaoDto(
    long Id, DateTime Em, string Titulo, string? Detalhe, string Severidade, string Tom, bool Lido);

/// <summary>A visão do OPERADOR (rota admin): os avisos críticos da Meta ainda não lidos, de todas as
/// clínicas, e as conexões que receberam mensagem só com LID (decisão do Muse: contar para revisitar).</summary>
public sealed record AlertasWhatsappDto(
    IReadOnlyList<AlertaCriticoDto> Criticos, IReadOnlyList<ConexaoSoLidDto> SoLid);

public sealed record AlertaCriticoDto(
    long ClinicaId, string Clinica, long ConexaoId, string Conexao, string Titulo, string? Detalhe, string Em);

public sealed record ConexaoSoLidDto(
    long ClinicaId, string Clinica, long ConexaoId, string Conexao, int Mensagens, string? UltimaEm);

/// <summary>As conexões de WhatsApp da clínica logada. Roda DENTRO de requisição autenticada: o
/// filtro global recorta a clínica, e id de outra clínica é "não encontrada".</summary>
public interface IServicoConexoes
{
    Task<ConexoesDto> ListarAsync(CancellationToken ct);
    Task<ConexoesDto> ConferirAsync(CancellationToken ct);
    Task<long> CriarAsync(NovaConexao nova, CancellationToken ct);
    Task RenomearAsync(long conexaoId, string nome, CancellationToken ct);
    Task RemoverAsync(long conexaoId, CancellationToken ct);
    Task<StatusConexaoDto> StatusAsync(long conexaoId, CancellationToken ct);
    Task<QrCodeDto> ConectarAsync(long conexaoId, CancellationToken ct);
    Task<QrCodeDto> ParearAsync(long conexaoId, string numero, CancellationToken ct);
    Task DesconectarAsync(long conexaoId, CancellationToken ct);
    Task ReconhecerTrocaAsync(long conexaoId, CancellationToken ct);
    Task AtualizarCredenciaisAsync(long conexaoId, CredenciaisCloud credenciais, CancellationToken ct);
    Task<TesteConexaoDto> TestarAsync(long conexaoId, CancellationToken ct);
    Task<IReadOnlyList<EventoConexaoDto>> EventosAsync(long conexaoId, CancellationToken ct);
    Task MarcarEventosLidosAsync(long conexaoId, CancellationToken ct);
    Task<long> ConectarPelaMetaAsync(ConexaoPelaMeta dados, CancellationToken ct);
    Task ReconectarPelaMetaAsync(long conexaoId, ReconexaoPelaMeta dados, CancellationToken ct);
}
