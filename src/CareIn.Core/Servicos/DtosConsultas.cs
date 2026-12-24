namespace CareIn.Core.Servicos;

// ===================== CONSULTAS (FASE 2, BLOCO 5) =====================
// Horas em texto, na hora local da clínica ("2030-03-04T08:30"). Estado em texto minúsculo.

public sealed record ConsultaDto(long Id, long ProfissionalId, string ProfissionalNome, string ProfissionalCor,
    long PacienteId, string PacienteNome, string? PacienteTelefone, long? TipoConsultaId, string? TipoConsultaNome,
    string Inicio, string Fim, string Estado, bool Encaixe, string? Observacao,
    long? OrigemId, long? RemarcadaParaId, long? RetornoDeId, string? RetornoAte, string Canal = "recepcao", string? OrigemInicio = null,
    bool Teste = false);

public sealed record EventoConsultaDto(string? De, string Para, string? Motivo, string? UsuarioNome, string Quando,
    string Canal = "recepcao");
public sealed record ConsultaDetalhe(ConsultaDto Consulta, IReadOnlyList<EventoConsultaDto> Historico,
    IReadOnlyList<LembreteDto>? Lembretes = null, AcoesDaConsulta? Acoes = null, long? ConversaId = null);

/// <summary>O que quem está vendo pode fazer com a consulta AGORA, decidido aqui (estado, hora e
/// permissão): o painel só desenha os botões. `ConversaId` (no detalhe) é a conversa de WhatsApp mais
/// recente do paciente, só para quem atende conversas. `ChamadaTravadaPor`: a clínica trava a chamada e
/// o profissional ainda está com este paciente (nome curto); `Chamar` vem falso.</summary>
public sealed record AcoesDaConsulta(bool Aprovar, bool Confirmar, bool Chegou, bool Chamar, bool DesfazerChegada,
    bool Encerrar, bool Atendida, bool Faltou, bool Remarcar, bool Cancelar, bool MarcarDeNovo,
    string? ChamadaTravadaPor = null);

/// <summary>Cadastro mínimo na marcação (o completo é a tela de pacientes).</summary>
public sealed record NovoPacienteMinimo(string Nome, string? Telefone);

/// <summary>`PacienteId` OU `Paciente` (novo). Com `RetornoDeId`, o paciente vem da consulta original.
/// `ForcarEncaixe` só vale com conflito e pede o gesto `forcar_encaixe`; quem forçou vai para a trilha.</summary>
public sealed record NovaConsulta(long ProfissionalId, long? PacienteId, NovoPacienteMinimo? Paciente, long? TipoConsultaId,
    string Inicio, string? Observacao, bool ForcarEncaixe, long? RetornoDeId, long? EspecialidadeId = null);

/// <summary>Remarcar cria a consulta nova ligada a esta. Sem profissional/tipo, mantém os da original.</summary>
public sealed record Remarcacao(string Inicio, long? ProfissionalId, long? TipoConsultaId, string? Motivo, bool ForcarEncaixe);

/// <summary>`Estado`: confirmada, cancelada, faltou ou atendida (remarcar tem rota própria).</summary>
public sealed record MudancaDeEstado(string Estado, string? Motivo);

/// <summary>O médico indica o retorno: "voltar em até N dias" a partir do dia da consulta.</summary>
public sealed record IndicacaoDeRetorno(int PrazoDias);

/// <summary>Consulta marcada que uma mudança de grade, exceção, bloqueio ou feriado deixou fora do
/// horário. NADA é cancelado sozinho: a lista vai para a recepção remarcar.</summary>
public sealed record ConsultaAfetada(long Id, string ProfissionalNome, string PacienteNome, string Inicio, string Motivo);

/// <summary>Recusa por conflito de agenda (409), com os conflitos para a tela decidir — inclusive
/// oferecer "forçar encaixe" a quem pode.</summary>
public sealed class ConflitoDeAgendaException(string mensagem, IReadOnlyList<ConflitoDto> conflitos)
    : RegraDeNegocioException(mensagem, conflito: true)
{
    public IReadOnlyList<ConflitoDto> Conflitos { get; } = conflitos;
}
