namespace CareIn.Core.Servicos;

// ===================== PAINEL DA RECEPÇÃO (FASE 3, BLOCO 5) =====================

/// <summary>Uma consulta do dia e a situação dela, já decidida pelo servidor. `PrecisaAgir` marca
/// quem a recepção deve procurar (não respondeu, lembrete não saiu, pedido do portal esperando).</summary>
public sealed record ItemFilaDoDia(long ConsultaId, string Inicio, string Fim, long ProfissionalId, string Profissional,
    long PacienteId, string Paciente, string? Telefone, string Estado, string Situacao, string? Detalhe, bool PrecisaAgir);

public sealed record ContagemSituacao(string Situacao, int Quantidade);

public sealed record FilaDoDiaDto(string Data, IReadOnlyList<ContagemSituacao> Resumo, IReadOnlyList<ItemFilaDoDia> Itens);

/// <summary>As métricas do piloto, pelas consultas com início no período (datas locais, inclusive).
/// Taxas em porcentagem inteira; nulas quando não há base.</summary>
public sealed record MetricasDto(string De, string Ate,
    int Consultas, int Confirmacoes, int ConfirmacoesPeloPaciente, int? TaxaDeConfirmacao,
    int Cancelamentos, int CancelamentosPeloPaciente, int Remarcacoes,
    int Atendidas, int Faltas, int? TaxaDeFalta,
    int VagasAbertas, int VagasReaproveitadas,
    int LembretesEnviados, int LembretesNaoSairam);
