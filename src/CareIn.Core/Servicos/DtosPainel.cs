namespace CareIn.Core.Servicos;

// ===================== PAINEL DA RECEPÇÃO (FASE 3, BLOCO 5) =====================

/// <summary>Uma consulta do dia e a situação dela, já decidida pelo servidor. `PrecisaAgir` marca
/// quem a recepção deve procurar (não respondeu, lembrete não saiu, pedido do portal esperando, quem
/// está na sala ou em atendimento). `Passou`: a consulta já terminou (o fim é antes de agora) ou já
/// se resolveu antes da hora (atendida, faltou, cancelada, remarcada).</summary>
/// `Acao`: a ação de um toque que a recepção pode fazer ali mesmo (chegou, chamar, encerrar, aprovar,
/// confirmar, registrar = dizer se foi atendida ou se faltou), já conferida pelas regras das rotas de ação; nula quando não há ou quem pediu não agenda.
public sealed record ItemFilaDoDia(long ConsultaId, string Inicio, string Fim, long ProfissionalId, string Profissional,
    long PacienteId, string Paciente, string? Telefone, string Estado, string Situacao, string? Detalhe, bool PrecisaAgir,
    bool Passou = false, string? Acao = null);

public sealed record ContagemSituacao(string Situacao, int Quantidade);

/// <summary>`Esquecidos` (só na fila de hoje): quem chegou ou foi chamado em outro dia e ninguém
/// encerrou. Também precisam da recepção.
/// `Vencidas` (idem, só para quem agenda): as mais recentes de outros dias que terminaram sem ninguém dizer
/// se o paciente veio; `TotalVencidas` conta todas.
/// `Escopo`: "minhas" ou "clinica" para o médico que atende, que pode alternar; nulo para os outros,
/// que veem sempre a clínica inteira.</summary>
public sealed record FilaDoDiaDto(string Data, IReadOnlyList<ContagemSituacao> Resumo, IReadOnlyList<ItemFilaDoDia> Itens,
    IReadOnlyList<ItemFilaDoDia>? Esquecidos = null, string? Escopo = null,
    IReadOnlyList<ItemFilaDoDia>? Vencidas = null, int TotalVencidas = 0);

/// <summary>As métricas do piloto, pelas consultas com início no período (datas locais, inclusive).
/// Taxas em porcentagem inteira; nulas quando não há base.</summary>
public sealed record MetricasDto(string De, string Ate,
    int Consultas, int Confirmacoes, int ConfirmacoesPeloPaciente, int? TaxaDeConfirmacao,
    int Cancelamentos, int CancelamentosPeloPaciente, int Remarcacoes,
    int Atendidas, int Faltas, int? TaxaDeFalta,
    int VagasAbertas, int VagasReaproveitadas,
    int LembretesEnviados, int LembretesNaoSairam);
