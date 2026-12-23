namespace CareIn.Core.Entidades;

// ===================== PLANOS E COBRANÇA (FASE 4, BLOCO 5) =====================
// Decisão do Sidinaldo (2026-12-17, pelo Muse): piloto GRÁTIS, em troca de medida e depoimento, com
// período definido pelo operador por clínica. A estrutura de plano pago fica pronta SEM preço
// inventado: o preço é do catálogo (servidor), só o operador escreve, e a cobrança só liga quando o
// plano tem preço E a configuração `Cobranca:Ligada` está ligada.
//
// Mecanismo do Nexora adaptado e enxugado: o plano é AO VIVO (o direito da clínica é lido do plano
// atual da assinatura, não copiado), o catálogo é global (sem clinica_id), e o que é por clínica mora
// na assinatura e nas cobranças, que têm filtro.

/// <summary>Um plano do catálogo. Global: o mesmo para toda clínica, só o operador escreve.
///
/// ⚠️ NADA POR CLÍNICA AQUI (desconto, contrato, data): isso viraria leitura cruzada de tenant numa
/// tabela sem filtro. Por clínica = `assinaturas_clinica` e `cobrancas`.</summary>
public class Plano
{
    public const int MaxCodigo = 30;
    public const int MaxNome = 80;
    public const int MaxDescricao = 500;
    public const string CodigoPiloto = "piloto";

    public long Id { get; set; }

    /// <summary>Único. É o que o código cita (`piloto`).</summary>
    public string Codigo { get; set; } = null!;
    public string Nome { get; set; } = null!;
    public string? Descricao { get; set; }

    /// <summary>Plano gratuito (o piloto): nunca cobra, nunca tem preço.</summary>
    public bool Gratuito { get; set; }

    /// <summary>Em CENTAVOS. NULO = preço ainda não definido: o plano existe, mas não se cobra (decisão
    /// do Sidinaldo: preço pago só depois do piloto). É o único lugar de onde sai o valor de uma
    /// cobrança — o cliente nunca manda preço.</summary>
    public int? PrecoMensalCentavos { get; set; }

    /// <summary>O WhatsApp oficial (Cloud API) faz parte do plano: o número oficial envia.</summary>
    public bool WhatsappOficial { get; set; }

    /// <summary>Quantos números de WhatsApp (conexões) o plano dá.</summary>
    public int LimiteConexoes { get; set; } = 5;

    /// <summary>TETO de profissionais ATIVOS: acima dele, cadastrar ou reativar é recusado. NULO = sem
    /// teto. Catálogo do Sidinaldo (2026-12-17, pelo Muse): Consultório R$ 149, até 2 profissionais
    /// (teto 2), 1 número, sem oficial; Clínica R$ 249, 5 profissionais incluídos, até 3 números,
    /// oficial; acima de 5, +R$ 29 por profissional adicional (sem teto); anual 12x R$ 127 / 12x R$ 212.</summary>
    public int? LimiteProfissionais { get; set; }
    public const int LimiteProfissionaisMaximo = 500;

    /// <summary>Profissionais ativos cobertos pelo preço mensal. Acima disso, cada um soma
    /// `PrecoProfissionalAdicionalCentavos` (se o plano tiver).</summary>
    public int? ProfissionaisIncluidos { get; set; }
    public int? PrecoProfissionalAdicionalCentavos { get; set; }

    /// <summary>Plano anual: o valor de CADA uma das 12 parcelas, em centavos. Nulo = sem anual.</summary>
    public int? PrecoAnualParcelaCentavos { get; set; }

    /// <summary>No anual, o profissional adicional por mês (Clínica: R$ 25 contra R$ 29 no mensal).
    /// Nulo = o adicional do anual é o do mensal.</summary>
    public int? PrecoAnualProfissionalAdicionalCentavos { get; set; }

    /// <summary>Profissionais além dos incluídos (os que pagam adicional).</summary>
    public int Adicionais(int ativos) =>
        ProfissionaisIncluidos is { } inc && PrecoProfissionalAdicionalCentavos is not null ? Math.Max(0, ativos - inc) : 0;

    /// <summary>Uma parcela do anual (1/12 do ano) para `ativos` profissionais. Nulo = sem anual.</summary>
    public int? ValorParcelaAnualCentavos(int ativos) =>
        PrecoAnualParcelaCentavos is not { } parcela ? null
        : parcela + Adicionais(ativos) * (PrecoAnualProfissionalAdicionalCentavos ?? PrecoProfissionalAdicionalCentavos ?? 0);

    public int AdicionalAnualCentavos => PrecoAnualProfissionalAdicionalCentavos ?? PrecoProfissionalAdicionalCentavos ?? 0;
    public int AdicionalMensalCentavos => PrecoProfissionalAdicionalCentavos ?? 0;

    /// <summary>A mensalidade para `ativos` profissionais ativos: preço + adicionais. Nulo = sem preço.
    /// Calculada SÓ no servidor.</summary>
    public int? ValorMensalCentavos(int ativos) =>
        PrecoMensalCentavos is not { } preco ? null
        : preco + (ProfissionaisIncluidos is { } inc && PrecoProfissionalAdicionalCentavos is { } adicional
            ? Math.Max(0, ativos - inc) * adicional : 0);

    /// <summary>Arquivar em vez de apagar: quem já está no plano continua nele.</summary>
    public bool Ativo { get; set; } = true;

    /// <summary>Aparece para os donos escolherem (contratar, subir ou descer de plano). Desligado = plano
    /// negociado: só o operador põe uma clínica nele, e quem já está continua.</summary>
    public bool VisivelNaVenda { get; set; } = true;

    public DateTime CriadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }

    public bool Cobravel => !Gratuito && PrecoMensalCentavos is > 0;

    /// <summary>O dono pode escolher este plano sozinho.</summary>
    public bool AVenda => Ativo && VisivelNaVenda && Cobravel;

    /// <summary>Este plano com os preços que a clínica CONTRATOU no lugar dos do catálogo (cópia; os
    /// direitos seguem ao vivo). Sem preço contratado = o próprio catálogo. Contratou sem anual, e o
    /// catálogo ganhou anual depois: vale o anual do catálogo, porque ela ainda não contratou um.</summary>
    public Plano ComPrecosDe(AssinaturaClinica a)
    {
        if (a.PrecoMensalContratadoCentavos is not { } mensal) return this;
        var p = (Plano)MemberwiseClone();
        p.PrecoMensalCentavos = mensal;
        p.ProfissionaisIncluidos = a.IncluidosContratados;
        p.PrecoProfissionalAdicionalCentavos = a.AdicionalMensalContratadoCentavos;
        if (a.ParcelaAnualContratadaCentavos is { } parcela)
        {
            p.PrecoAnualParcelaCentavos = parcela;
            p.PrecoAnualProfissionalAdicionalCentavos = a.AdicionalAnualContratadoCentavos;
        }
        return p;
    }
}

public enum SituacaoAssinatura { Piloto, Ativa, Cancelada }

/// <summary>Mensal; anual em 12 parcelas mensais (preço do anual); anual pago à vista (12 parcelas de uma vez).</summary>
public enum Periodicidade { Mensal, AnualParcelado, AnualAVista }

/// <summary>O que uma cobrança paga. `Mensalidade` (mensal), `ParcelaAnual` (1 mês do anual em 12x),
/// `Anuidade` (o ano à vista), `AdicionalAnual` (profissional que entrou no meio do ano à vista,
/// proporcional aos meses que faltam), `AcertoDesconto` (cancelou o anual antes de 12 meses: perde o desconto).</summary>
public enum TipoCobranca { Mensalidade, ParcelaAnual, Anuidade, AdicionalAnual, AcertoDesconto, CreditoAdicional, DiferencaPlano }

/// <summary>UMA por clínica: em qual plano ela está e até quando vale.
///
/// A situação é o combinado; se está VIGENTE é calculado na hora (`VigenciaDoPlano`), nunca por um
/// job que "vira a chave": o vencimento é conferido no backend a cada envio automático.</summary>
public class AssinaturaClinica : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long PlanoId { get; set; }
    public SituacaoAssinatura Situacao { get; set; } = SituacaoAssinatura.Piloto;

    /// <summary>Fim do piloto (UTC), definido pelo operador por clínica. Nulo = prazo ainda não
    /// definido (o piloto vale até o operador definir).</summary>
    public DateTime? PilotoAte { get; set; }

    /// <summary>Até quando está pago (UTC). Só o webhook de pagamento conferido avança esta data.</summary>
    public DateTime? PagoAte { get; set; }

    /// <summary>CPF ou CNPJ de quem paga (só dígitos), informado pelo dono. O Asaas exige para cobrar.</summary>
    public string? DocumentoCobranca { get; set; }

    /// <summary>O id da clínica como cliente no gateway (Asaas: `cus_…`), criado na primeira cobrança.</summary>
    public string? ClienteNoGateway { get; set; }

    /// <summary>A assinatura recorrente no gateway (Asaas: `sub_…`). Nula = ainda não assinou.</summary>
    public string? AssinaturaNoGateway { get; set; }

    /// <summary>O valor mensal CONTRATADO no gateway (cópia do preço do plano no momento de assinar). O
    /// webhook só libera mensalidade deste valor.</summary>
    public int? ValorContratadoCentavos { get; set; }

    /// <summary>Os PREÇOS do plano no momento em que a clínica assinou (ou trocou de plano). Mudar o preço
    /// no catálogo vale só para quem assina depois: entrada e saída de profissional, troca de forma de
    /// pagamento e renovação usam estes. Nulos = sem assinatura no gateway (vale o catálogo).</summary>
    public int? PrecoMensalContratadoCentavos { get; set; }
    public int? IncluidosContratados { get; set; }
    public int? AdicionalMensalContratadoCentavos { get; set; }
    public int? ParcelaAnualContratadaCentavos { get; set; }
    public int? AdicionalAnualContratadoCentavos { get; set; }

    /// <summary>Guarda os preços de `plano` como contratados; nulo esquece (a assinatura acabou).</summary>
    public void ContratarPrecos(Plano? plano)
    {
        PrecoMensalContratadoCentavos = plano?.PrecoMensalCentavos;
        IncluidosContratados = plano?.ProfissionaisIncluidos;
        AdicionalMensalContratadoCentavos = plano?.PrecoProfissionalAdicionalCentavos;
        ParcelaAnualContratadaCentavos = plano?.PrecoAnualParcelaCentavos;
        AdicionalAnualContratadoCentavos = plano?.PrecoAnualProfissionalAdicionalCentavos;
    }

    public Periodicidade Periodicidade { get; set; } = Periodicidade.Mensal;

    /// <summary>Anual: início (UTC) do ano contratado em curso. Nulo = ainda não pagou o primeiro mês/ano.</summary>
    public DateTime? CicloInicio { get; set; }

    /// <summary>Anual: o número do ano contratado em curso (1, 2, …). As cobranças pagas guardam o seu.</summary>
    public int Ciclo { get; set; }

    /// <summary>Quantos profissionais adicionais o valor da assinatura no gateway cobre hoje.</summary>
    public int AdicionaisContratados { get; set; }

    /// <summary>Anual à vista: quantos adicionais já estão pagos no ano em curso (anuidade + proporcionais).</summary>
    public int AdicionaisPagosNoCiclo { get; set; }

    /// <summary>Anual: a clínica pediu para NÃO renovar; o ano em curso segue até o fim e acaba.</summary>
    public bool RenovacaoCancelada { get; set; }

    /// <summary>Crédito da clínica (profissional adicional que saiu no meio do ano à vista), abatido na
    /// próxima cobrança do anual (adicional, diferença de plano, renovação) ou devolvido ao encerrar.</summary>
    public int CreditoCentavos { get; set; }

    /// <summary>Troca do anual para o mensal, agendada para o fim do ciclo: a assinatura mensal já criada
    /// no gateway (com o primeiro vencimento no fim do ano), que vira a principal no primeiro pagamento.</summary>
    public string? ProximaAssinaturaNoGateway { get; set; }
    public int? ProximoValorCentavos { get; set; }
    /// <summary>Forma da próxima assinatura (mensal quando sai do anual; anual quando sai do mensal).</summary>
    public Periodicidade? ProximaPeriodicidade { get; set; }

    /// <summary>Downgrade agendado pelo dono: vale no fim do período pago (o anual inteiro, ou o mês),
    /// na primeira cobrança que o gateway gerar com vencimento a partir de `PlanoAgendadoEm`.</summary>
    public long? PlanoAgendadoId { get; set; }
    public DateTime? PlanoAgendadoEm { get; set; }

    public DateTime CriadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }
}

public enum SituacaoCobranca { Pendente, Paga, Cancelada }

/// <summary>Uma mensalidade gerada pelo gateway na assinatura da clínica, registrada pelo webhook.
/// `Referencia` = o id do pagamento no gateway (único). Só vira `paga` se o valor for o contratado.</summary>
public class Cobranca : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long AssinaturaId { get; set; }
    public long PlanoId { get; set; }
    public int ValorCentavos { get; set; }

    /// <summary>A referência que vai ao gateway e volta no webhook (aleatória, única).</summary>
    public string Referencia { get; set; } = null!;
    public SituacaoCobranca Situacao { get; set; } = SituacaoCobranca.Pendente;
    public string? IdNoGateway { get; set; }
    public string? UrlPagamento { get; set; }
    public DateOnly? VenceEm { get; set; }
    public DateTime CriadaEm { get; set; }
    public DateTime? PagaEm { get; set; }

    public TipoCobranca Tipo { get; set; } = TipoCobranca.Mensalidade;
    /// <summary>Anual: o mês do ano contratado em que esta cobrança começa a valer (1 a 12).</summary>
    public int? MesDoCiclo { get; set; }
    /// <summary>Anual: o número do ano contratado a que esta cobrança pertence.</summary>
    public int? Ciclo { get; set; }
    /// <summary>Quantos meses ela cobre (parcela/mensalidade 1, anuidade 12, adicional proporcional os que faltam).</summary>
    public int Meses { get; set; } = 1;
    /// <summary>Quantos profissionais adicionais estão no valor.</summary>
    public int Adicionais { get; set; }
    /// <summary>Quanto já foi devolvido desta cobrança (cancelamento do anual à vista).</summary>
    public int EstornadoCentavos { get; set; }
    /// <summary>O preço CHEIO (mensal) de um mês coberto por esta cobrança, sem adicionais — base do
    /// acerto se o anual for cancelado. Na diferença de plano, a diferença do mensal entre os planos.</summary>
    public int BaseMensalCentavos { get; set; }
    /// <summary>O preço cheio (mensal) de um profissional adicional por mês, para o mesmo acerto.</summary>
    public int AdicionalMensalCentavos { get; set; }
    /// <summary>Crédito da clínica abatido nesta cobrança. Na anuidade é de um ano ANTERIOR e conta como
    /// pago neste ano. Se a cobrança for cancelada sem pagamento, ele volta para a clínica.</summary>
    public int CreditoAplicadoCentavos { get; set; }

    /// <summary>O desconto da clínica usado nesta cobrança (já fora de `ValorCentavos`) e quantos meses dela
    /// ele cobre: 1 na mensalidade e na parcela, até 12 na anuidade.</summary>
    public long? DescontoId { get; set; }
    public int DescontoCentavos { get; set; }
    public int DescontoMeses { get; set; }
}

/// <summary>Desconto que o OPERADOR deu a uma clínica: um percentual, por um número de cobranças, com
/// motivo (que só o operador lê). Um em vigor por clínica (índice único parcial). `Restantes` cai a cada
/// cobrança que usa o desconto; em zero, a próxima já nasce cheia.</summary>
public class DescontoDaClinica : IPertenceAClinica
{
    public const int MaxPercentual = 90;
    public const int MaxCobrancas = 24;
    public const int MaxMotivo = 300;

    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public int Percentual { get; set; }
    public int Total { get; set; }
    public int Restantes { get; set; }
    public string Motivo { get; set; } = null!;
    public DateTime CriadoEm { get; set; }
    /// <summary>O operador encerrou, ou deu outro depois de este acabar.</summary>
    public DateTime? EncerradoEm { get; set; }
}

public enum SituacaoPedidoPlano { Pendente, Atendido, Recusado, Cancelado }

/// <summary>O "Quero contratar" do dono: a clínica no piloto (ou sem assinatura) não troca de plano
/// sozinha, então pede, e o operador atende ou recusa. O pedido não muda plano nem cobra nada.
/// No máximo UM pendente por clínica (índice único parcial).</summary>
public class PedidoDePlano : IPertenceAClinica
{
    public const int MaxObservacao = 300;
    public const int MaxResposta = 300;

    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long PlanoId { get; set; }
    /// <summary>Quem pediu.</summary>
    public long UsuarioId { get; set; }
    public string? Observacao { get; set; }
    public SituacaoPedidoPlano Situacao { get; set; } = SituacaoPedidoPlano.Pendente;
    /// <summary>O motivo da recusa, que o dono lê na tela do plano.</summary>
    public string? Resposta { get; set; }
    public DateTime CriadoEm { get; set; }
    public DateTime? ResolvidoEm { get; set; }
}

public static class TextosPlanos
{
    public static readonly MapaDeTexto<SituacaoPedidoPlano> SituacaoPedido = new(
        (SituacaoPedidoPlano.Pendente, "pendente"), (SituacaoPedidoPlano.Atendido, "atendido"),
        (SituacaoPedidoPlano.Recusado, "recusado"), (SituacaoPedidoPlano.Cancelado, "cancelado"));

    public static readonly MapaDeTexto<SituacaoAssinatura> SituacaoAssinatura = new(
        (Entidades.SituacaoAssinatura.Piloto, "piloto"), (Entidades.SituacaoAssinatura.Ativa, "ativa"),
        (Entidades.SituacaoAssinatura.Cancelada, "cancelada"));

    public static readonly MapaDeTexto<SituacaoCobranca> SituacaoCobranca = new(
        (Entidades.SituacaoCobranca.Pendente, "pendente"), (Entidades.SituacaoCobranca.Paga, "paga"),
        (Entidades.SituacaoCobranca.Cancelada, "cancelada"));

    public static readonly MapaDeTexto<Periodicidade> Periodicidade = new(
        (Entidades.Periodicidade.Mensal, "mensal"), (Entidades.Periodicidade.AnualParcelado, "anual_12x"),
        (Entidades.Periodicidade.AnualAVista, "anual_a_vista"));

    public static readonly MapaDeTexto<TipoCobranca> TipoCobranca = new(
        (Entidades.TipoCobranca.Mensalidade, "mensalidade"), (Entidades.TipoCobranca.ParcelaAnual, "parcela_anual"),
        (Entidades.TipoCobranca.Anuidade, "anuidade"), (Entidades.TipoCobranca.AdicionalAnual, "adicional_anual"),
        (Entidades.TipoCobranca.AcertoDesconto, "acerto_desconto"), (Entidades.TipoCobranca.CreditoAdicional, "credito_adicional"),
        (Entidades.TipoCobranca.DiferencaPlano, "diferenca_plano"));
}
