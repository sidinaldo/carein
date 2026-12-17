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

    /// <summary>A mensalidade para `ativos` profissionais ativos: preço + adicionais. Nulo = sem preço.
    /// Calculada SÓ no servidor.</summary>
    public int? ValorMensalCentavos(int ativos) =>
        PrecoMensalCentavos is not { } preco ? null
        : preco + (ProfissionaisIncluidos is { } inc && PrecoProfissionalAdicionalCentavos is { } adicional
            ? Math.Max(0, ativos - inc) * adicional : 0);

    /// <summary>Arquivar em vez de apagar: quem já está no plano continua nele.</summary>
    public bool Ativo { get; set; } = true;

    public DateTime CriadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }

    public bool Cobravel => !Gratuito && PrecoMensalCentavos is > 0;
}

public enum SituacaoAssinatura { Piloto, Ativa, Cancelada }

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
}

public static class TextosPlanos
{
    public static readonly MapaDeTexto<SituacaoAssinatura> SituacaoAssinatura = new(
        (Entidades.SituacaoAssinatura.Piloto, "piloto"), (Entidades.SituacaoAssinatura.Ativa, "ativa"),
        (Entidades.SituacaoAssinatura.Cancelada, "cancelada"));

    public static readonly MapaDeTexto<SituacaoCobranca> SituacaoCobranca = new(
        (Entidades.SituacaoCobranca.Pendente, "pendente"), (Entidades.SituacaoCobranca.Paga, "paga"),
        (Entidades.SituacaoCobranca.Cancelada, "cancelada"));
}
