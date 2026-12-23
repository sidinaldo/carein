using CareIn.Core.Whatsapp;

namespace CareIn.Core.Servicos;

// ===================== LISTA DE ESPERA (FASE 3, BLOCO 4) =====================

/// <summary>Uma entrada da lista, na ordem da fila (`Posicao` só para quem espera). Dias: 0 =
/// domingo … 6 = sábado; vazio = qualquer dia. Horários em "yyyy-MM-ddTHH:mm", hora local.</summary>
public sealed record EntradaListaDto(long Id, int? Posicao, long PacienteId, string Paciente, string? Telefone,
    long? ProfissionalId, string? Profissional, long? EspecialidadeId, string? Especialidade,
    IReadOnlyList<int> Dias, string Turno, string Estado, string? Observacao, string Desde, long? ConsultaId);

public sealed record OfertaDto(long Id, long EntradaId, string Paciente, string Estado, string Origem, string Prazo,
    string? Motivo, string Quando, string? Por);

public sealed record VagaDto(long Id, long ProfissionalId, string Profissional, string Inicio, string Fim, string Estado,
    long? ConsultaId, IReadOnlyList<OfertaDto> Ofertas);

/// <summary>A vaga aberta pelo cancelamento de uma consulta e quem da fila combina com ela.</summary>
public sealed record VagaDaConsultaDto(bool Ativa, VagaDto? Vaga, IReadOnlyList<EntradaListaDto> Candidatos, string? Motivo);

public sealed record ListaEsperaDto(bool Ativa, IReadOnlyList<EntradaListaDto> Entradas, IReadOnlyList<VagaDto> Vagas);

public sealed record NovaEntradaLista(long PacienteId, long? ProfissionalId, long? EspecialidadeId,
    IReadOnlyList<int>? Dias, string? Turno, string? Observacao);

public sealed record OfertaManual(long EntradaId);

public sealed record ConfiguracaoListaEsperaDto(bool Ativo, int PrazoMinutos, long? ConexaoId, long? ModeloId,
    IReadOnlyList<ConexaoParaLembrete> Conexoes, IReadOnlyList<ModeloParaLembrete> Modelos, IReadOnlyList<string> Avisos,
    SituacaoEnvioDto? Situacao = null);

public sealed record AlteracaoListaEspera(bool Ativo, int PrazoMinutos, long? ConexaoId, long? ModeloId);
