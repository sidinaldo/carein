using CareIn.Core.Whatsapp;
using CareIn.Core.Planos;

namespace CareIn.Core.Servicos;

// ===================== PLANOS E COBRANÇA (FASE 4, BLOCO 5) =====================

/// <summary>Um plano do catálogo, como o operador vê e edita. `PrecoMensalCentavos` nulo = sem preço
/// definido (não se cobra).</summary>
public sealed record PlanoDto(
    long Id, string Codigo, string Nome, string? Descricao, bool Gratuito, int? PrecoMensalCentavos,
    bool WhatsappOficial, int LimiteConexoes, bool Ativo, int Clinicas, int? LimiteProfissionais = null,
    int? ProfissionaisIncluidos = null, int? PrecoProfissionalAdicionalCentavos = null, int? PrecoAnualParcelaCentavos = null,
    int? PrecoAnualProfissionalAdicionalCentavos = null, bool VisivelNaVenda = true);

public sealed record DadosPlano(
    string? Codigo, string? Nome, string? Descricao, bool Gratuito, int? PrecoMensalCentavos,
    bool WhatsappOficial, int LimiteConexoes, bool Ativo = true, int? LimiteProfissionais = null,
    int? ProfissionaisIncluidos = null, int? PrecoProfissionalAdicionalCentavos = null, int? PrecoAnualParcelaCentavos = null,
    int? PrecoAnualProfissionalAdicionalCentavos = null, bool ConfirmarExcedente = false, bool VisivelNaVenda = true);

/// <summary>O que muda ao trocar ou editar um plano, para o operador ver antes de salvar. `Acima` = quem
/// passa a usar mais do que o plano dá; com alguém nela, salvar exige `ConfirmarExcedente`.</summary>
public sealed record PreviaDePlano(IReadOnlyList<MudancaDoPlano> Mudancas, IReadOnlyList<string> Avisos,
    IReadOnlyList<ClinicaAcimaDoPlano> Acima);
public sealed record MudancaDoPlano(string Item, string Antes, string Depois);
public sealed record ClinicaAcimaDoPlano(long ClinicaId, string Clinica, IReadOnlyList<string> Motivos);

/// <summary>O plano de uma clínica, resumido (lista do operador e tela da clínica).
/// `VenceEm` é a data local da clínica ("aaaa-mm-dd"); nula = sem prazo definido.</summary>
public sealed record PlanoDaClinicaResumo(
    string Plano, string Codigo, bool Gratuito, string Estado, string? VenceEm, bool EnviaAutomatico, bool Avisar);

/// <summary>O operador põe a clínica num plano. No piloto, `PilotoAte` é o ÚLTIMO dia do piloto
/// (data local da clínica, "aaaa-mm-dd"); vale até o fim desse dia. Nulo = sem prazo.</summary>
public sealed record DefinicaoPlanoDaClinica(long PlanoId, string? PilotoAte, bool ConfirmarExcedente = false);

public sealed record CobrancaDto(long Id, int ValorCentavos, string Situacao, string CriadaEm, string? PagaEm, string? UrlPagamento,
    string? VenceEm = null, int DescontoCentavos = 0);

/// <summary>A tela "Plano" da clínica (só o dono).</summary>
public sealed record PlanoDaClinicaDto(
    PlanoDaClinicaResumo Resumo, string? Descricao, int? PrecoMensalCentavos, bool WhatsappOficial, int LimiteConexoes,
    bool PodePagar, string? Aviso, IReadOnlyList<CobrancaDto> Cobrancas, string? DocumentoCobranca = null, bool Assinado = false,
    int? LimiteProfissionais = null, int ProfissionaisAtivos = 0, int? ProfissionaisIncluidos = null,
    int? PrecoProfissionalAdicionalCentavos = null, int? PrecoAnualParcelaCentavos = null, int? ValorMensalCentavos = null,
    int? ValorContratadoCentavos = null, int? PrecoAnualProfissionalAdicionalCentavos = null, int? ValorParcelaAnualCentavos = null,
    string Periodicidade = "mensal", int? ValorAnualAVistaCentavos = null, long PlanoId = 0, string? CicloFim = null,
    bool RenovacaoCancelada = false, string? TrocaParaMensalEm = null, int CreditoCentavos = 0,
    string? ProximaPeriodicidade = null, string? TrocaDePeriodicidadeEm = null, int? ProximoValorCentavos = null,
    string? PlanoAgendado = null, string? PlanoAgendadoEm = null, int? PlanoAgendadoValorCentavos = null,
    UsoDoPlanoDto? Uso = null, string? Desconto = null);

/// <summary>Os cards de uso da tela Plano (Muse, 19/12). `Lembretes`: "saindo" (plano em vigor e lembretes
/// ligados na clínica), "desligados" (o plano permite, a clínica não ligou) ou "parados" (o plano não
/// deixa sair). Os textos vêm prontos para a tela não contradizer a seção Lembretes. `OficialSituacao` e
/// `LembretesSituacao` são o estado EFETIVO, da mesma fonte da Conexão e dos Lembretes: é o que a tela mostra.</summary>
public sealed record UsoDoPlanoDto(
    int Numeros, int LimiteNumeros, int NumerosOficiais, bool OficialLiberado, string OficialTexto,
    string Lembretes, string LembretesTexto, string? AoAcabar,
    SituacaoEnvioDto? OficialSituacao = null, SituacaoEnvioDto? LembretesSituacao = null);

/// <summary>Plano menor para o downgrade: o valor por mês (ou parcela/anuidade, na forma de pagamento que
/// valerá) a partir de `ValeEm`, e se cabe (profissionais ativos dentro do teto).</summary>
public sealed record OpcaoDowngradeDto(long Id, string Nome, string? Descricao, int ValorCentavos, string Forma, string ValeEm,
    bool Cabe, string? Motivo, bool WhatsappOficial, int LimiteConexoes, int? LimiteProfissionais);

/// <summary>Trocar a forma de pagamento: do anual para o mensal no fim do ciclo; do mensal para o anual no próximo vencimento.</summary>
public sealed record PedidoPeriodicidade(string? Periodicidade);

/// <summary>Upgrade de plano pelo dono.</summary>
public sealed record PedidoTrocaDePlano(long PlanoId);

/// <summary>O que o dono escolhe ao assinar: "mensal", "anual_12x" ou "anual_a_vista".</summary>
public sealed record PedidoAssinatura(string? Periodicidade);

/// <summary>O cancelamento (simulado ou feito). Valores em centavos; `UsaAte` = último dia local que vale.</summary>
public sealed record CancelamentoDto(string Periodicidade, int MesesUsados, int ValorCheioCentavos, int ValorPagoCentavos,
    int CobrarCentavos, int DevolverCentavos, string? UsaAte, bool Cancelado);

/// <summary>O CPF ou CNPJ de quem paga, que o Asaas exige.</summary>
public sealed record DocumentoDeCobranca(string? Documento);

public enum ResultadoPagamento { Liberado, JaProcessado, ReferenciaDesconhecida, ValorDivergente, Ignorado }

/// <summary>Um plano maior: valor por mês (ou parcela do anual) com os profissionais de hoje, e a
/// diferença cobrada agora pelos meses que faltam do período pago (mês em curso conta inteiro).</summary>
public sealed record OpcaoUpgradeDto(long Id, string Nome, string? Descricao, int PorMesCentavos, int DiferencaMesCentavos,
    int Meses, int DiferencaCentavos, bool WhatsappOficial, int LimiteConexoes, int? LimiteProfissionais);

/// <summary>Os planos à venda para uma clínica SEM assinatura, com o valor para os profissionais de hoje,
/// e o pedido dela em aberto (ou o recusado há pouco, com a resposta). `PodePedir` falso = ela já assina, e
/// troca de plano direto na tela.</summary>
public sealed record VendaDePlanosDto(bool PodePedir, IReadOnlyList<OpcaoDeVendaDto> Planos, PedidoDoDonoDto? Pedido);
public sealed record OpcaoDeVendaDto(long Id, string Nome, string? Descricao, int ValorMensalCentavos, int? ValorParcelaAnualCentavos,
    bool WhatsappOficial, int LimiteConexoes, int? LimiteProfissionais, int? ProfissionaisIncluidos,
    int? PrecoProfissionalAdicionalCentavos, bool Cabe, string? Motivo);
public sealed record PedidoDoDonoDto(long PlanoId, string Plano, string Situacao, string CriadoEm, string? Resposta);
public sealed record NovoPedidoDePlano(long PlanoId, string? Observacao = null);

/// <summary>Um pedido de plano para o operador. Datas no fuso da clínica.</summary>
public sealed record PedidoDoOperadorDto(long Id, long ClinicaId, string Clinica, string? PlanoAtual, long PlanoId, string Plano,
    int? ValorMensalCentavos, int ProfissionaisAtivos, string Quem, string Email, string? Observacao, string Situacao,
    string CriadoEm, string? ResolvidoEm, string? Resposta);
public sealed record RecusaDePedido(string? Motivo);

/// <summary>O operador dá um desconto a UMA clínica: percentual, em quantas cobranças e por quê.</summary>
public sealed record NovoDesconto(int Percentual, int Cobrancas, string? Motivo);
/// <summary>`PlanoParaSimular` só vale para clínica em plano sem preço e sem pedido pendente; não grava nada.</summary>
public sealed record PedidoDePreviaDeDesconto(int Percentual, int Cobrancas, string? Motivo, long? PlanoParaSimular = null);
/// <summary>`Planos` = as opções do seletor de simulação (vazia quando o plano da clínica, ou o do pedido
/// pendente, já diz o preço); `PlanoSimuladoId` = o usado nas contas.</summary>
public sealed record PreviaDeDesconto(IReadOnlyList<string> Linhas, IReadOnlyList<PlanoDeSimulacao> Planos, long? PlanoSimuladoId = null);
public sealed record PlanoDeSimulacao(long Id, string Nome, int ValorMensalCentavos);
/// <summary>O desconto em vigor, para o operador. O motivo não aparece para a clínica; `Texto` sim.</summary>
public sealed record DescontoDoOperadorDto(int Percentual, int Total, int Restantes, string Motivo, string CriadoEm, string Texto);

public interface IServicoPlanos
{
    // ---- operador (sem clínica no contexto)
    Task<IReadOnlyList<PlanoDto>> ListarPlanosAsync(CancellationToken ct);
    Task<PlanoDto> CriarPlanoAsync(DadosPlano dados, CancellationToken ct);
    Task<PlanoDto> AlterarPlanoAsync(long planoId, DadosPlano dados, CancellationToken ct);
    Task<PlanoDaClinicaResumo> DefinirPlanoDaClinicaAsync(long clinicaId, DefinicaoPlanoDaClinica definicao, string? ip, CancellationToken ct);
    Task<PreviaDePlano> PreviaDaClinicaAsync(long clinicaId, DefinicaoPlanoDaClinica definicao, CancellationToken ct);
    Task<PreviaDePlano> PreviaDoPlanoAsync(long planoId, DadosPlano dados, CancellationToken ct);
    Task<IReadOnlyDictionary<long, PlanoDaClinicaResumo>> ResumosAsync(IReadOnlyCollection<long> clinicaIds, CancellationToken ct);

    /// <summary>Os pendentes (mais antigo primeiro) e os 20 últimos resolvidos.</summary>
    Task<IReadOnlyList<PedidoDoOperadorDto>> PedidosAsync(CancellationToken ct);
    Task RecusarPedidoAsync(long pedidoId, string? motivo, string? ip, CancellationToken ct);

    Task<PreviaDeDesconto> PreviaDoDescontoAsync(long clinicaId, PedidoDePreviaDeDesconto pedido, CancellationToken ct);
    Task<DescontoDoOperadorDto> ConcederDescontoAsync(long clinicaId, NovoDesconto novo, string? ip, CancellationToken ct);
    Task EncerrarDescontoAsync(long clinicaId, string? ip, CancellationToken ct);
    Task<DescontoDoOperadorDto?> DescontoDaClinicaAsync(long clinicaId, CancellationToken ct);

    // ---- clínica (dono)
    Task<VendaDePlanosDto> VendaAsync(CancellationToken ct);
    Task<VendaDePlanosDto> PedirPlanoAsync(NovoPedidoDePlano pedido, string? ip, CancellationToken ct);
    Task<VendaDePlanosDto> CancelarPedidoAsync(string? ip, CancellationToken ct);
    Task<PlanoDaClinicaDto> DaClinicaAsync(CancellationToken ct);
    /// <summary>Assina o plano pago no gateway; devolve a mensalidade em aberto, se já houver.</summary>
    Task<CobrancaDto?> AssinarAsync(string? ip, CancellationToken ct, string? periodicidade = null);
    Task<CancelamentoDto> SimularCancelamentoAsync(CancellationToken ct);
    Task<CancelamentoDto> CancelarAsync(string? ip, CancellationToken ct);
    Task<PlanoDaClinicaDto> CancelarRenovacaoAsync(string? ip, CancellationToken ct);
    Task<PlanoDaClinicaDto> TrocarPeriodicidadeAsync(string? periodicidade, string? ip, CancellationToken ct);
    Task<PlanoDaClinicaDto> TrocarPlanoAsync(long planoId, string? ip, CancellationToken ct);
    /// <summary>Planos maiores para onde a clínica assinada pode ir agora, com o valor por mês/parcela e a diferença de hoje.</summary>
    Task<IReadOnlyList<OpcaoUpgradeDto>> UpgradesAsync(CancellationToken ct);
    /// <summary>Planos menores para agendar o downgrade (vale no fim do período pago).</summary>
    Task<IReadOnlyList<OpcaoDowngradeDto>> DowngradesAsync(CancellationToken ct);
    Task<PlanoDaClinicaDto> DesfazerTrocaAgendadaAsync(string? ip, CancellationToken ct);

    /// <summary>Profissional ativo entrou ou saiu: se a clínica já assinou um plano com profissional
    /// adicional, a assinatura no gateway passa a cobrar o valor novo (e as mensalidades em aberto).</summary>
    Task AjustarValorAsync(CancellationToken ct);
    Task<PlanoDaClinicaDto> DefinirDocumentoCobrancaAsync(string? documento, string? ip, CancellationToken ct);

    // ---- webhook (sem clínica: a cobrança diz de quem é)
    Task<ResultadoPagamento> ProcessarPagamentoAsync(AvisoDePagamento aviso, string? ip, CancellationToken ct);
}
