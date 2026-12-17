using CareIn.Core.Entidades;

namespace CareIn.Core.Planos;

/// <summary>O estado do plano de uma clínica, calculado AGORA a partir da assinatura (nunca guardado).</summary>
public enum EstadoDoPlano
{
    /// <summary>Piloto dentro do prazo (ou sem prazo definido ainda).</summary>
    Piloto,
    /// <summary>O prazo do piloto passou e não há plano pago.</summary>
    PilotoVencido,
    /// <summary>Plano pago, em dia.</summary>
    EmDia,
    /// <summary>Plano pago, vencido há menos que a tolerância: ainda envia, com aviso.</summary>
    EmAtraso,
    /// <summary>Plano pago vencido além da tolerância (inadimplente).</summary>
    Vencido,
    Cancelado
}

/// <summary>===================== O VENCIMENTO, CONFERIDO NO BACKEND =====================
///
/// Função pura: a assinatura e a hora → o estado e se a clínica pode ENVIAR AUTOMÁTICO. É a única
/// régua; a `SaidaDaAutomatica` pergunta isto a cada envio, então vencer vale na hora, sem depender de
/// uma rodada que "vira a chave".
///
/// Fora da vigência a clínica perde SÓ o envio automático (lembretes, ofertas da lista de espera,
/// respostas automáticas). Login, agenda, conversa manual, prontuário e exportação continuam, e nada
/// se apaga (documento da fase: "inadimplente perde envio automático, não perde acesso ao prontuário").
/// ======================================================================================</summary>
public static class VigenciaDoPlano
{
    /// <summary>Dias de tolerância depois de `pago_ate` antes de parar o envio automático.</summary>
    public static readonly TimeSpan Tolerancia = TimeSpan.FromDays(5);

    /// <summary>Quantos dias antes do fim o aviso aparece para o dono.</summary>
    public static readonly TimeSpan AvisoAntes = TimeSpan.FromDays(7);

    public static EstadoDoPlano Estado(AssinaturaClinica? a, DateTime agoraUtc) => a switch
    {
        null => EstadoDoPlano.Cancelado,
        // Cancelou: usa até o fim do período já pago (regra do anual, vale para o mensal também).
        { Situacao: SituacaoAssinatura.Cancelada, PagoAte: { } pagoAte } when agoraUtc < pagoAte => EstadoDoPlano.EmDia,
        { Situacao: SituacaoAssinatura.Cancelada } => EstadoDoPlano.Cancelado,
        { Situacao: SituacaoAssinatura.Piloto, PilotoAte: null } => EstadoDoPlano.Piloto,
        { Situacao: SituacaoAssinatura.Piloto } when agoraUtc < a.PilotoAte => EstadoDoPlano.Piloto,
        { Situacao: SituacaoAssinatura.Piloto } => EstadoDoPlano.PilotoVencido,
        // Anual que não renova: depois do ano inteiro pago, acabou (não é atraso).
        { RenovacaoCancelada: true, CicloInicio: { } ini, PagoAte: { } fim } when fim >= ini.AddMonths(12) && agoraUtc >= fim => EstadoDoPlano.Cancelado,
        { PagoAte: { } pago } when agoraUtc < pago => EstadoDoPlano.EmDia,
        { PagoAte: { } pago } when agoraUtc < pago + Tolerancia => EstadoDoPlano.EmAtraso,
        _ => EstadoDoPlano.Vencido
    };

    public static bool EnviaAutomatico(EstadoDoPlano e) =>
        e is EstadoDoPlano.Piloto or EstadoDoPlano.EmDia or EstadoDoPlano.EmAtraso;

    /// <summary>Até quando vale (UTC): fim do piloto, ou `pago_ate`. Nulo = sem prazo.</summary>
    public static DateTime? VenceEm(AssinaturaClinica? a) => a?.Situacao switch
    {
        SituacaoAssinatura.Piloto => a.PilotoAte,
        SituacaoAssinatura.Ativa or SituacaoAssinatura.Cancelada => a.PagoAte,
        _ => null
    };

    public static string Texto(EstadoDoPlano e) => e switch
    {
        EstadoDoPlano.Piloto => "piloto",
        EstadoDoPlano.PilotoVencido => "piloto_vencido",
        EstadoDoPlano.EmDia => "em_dia",
        EstadoDoPlano.EmAtraso => "em_atraso",
        EstadoDoPlano.Vencido => "vencido",
        _ => "cancelado"
    };

    public const string SemEnvioAutomatico =
        "O plano da clínica está vencido: lembretes, ofertas da lista de espera e respostas automáticas não saem até regularizar.";
}
