using System.Globalization;
using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;

namespace CareIn.Core.Agenda;

/// <summary>===================== QUANDO O LEMBRETE SAI (PURO) =====================
///
/// Véspera (D-1): no dia anterior, na mesma hora da consulta, puxada para dentro da faixa de envio da
/// clínica (consulta às 7h → lembrete às 8h da véspera; às 21h → às 20h).
///
/// Duas horas antes (H-2): 2h antes; antes do início da faixa, sai no início dela se ainda sobrar meia
/// hora até a consulta — senão não sai (a véspera já avisou); depois do fim da faixa, sai no fim dela.
///
/// Hora local da clínica, sem fuso: quem chama converte (`HorarioDaClinica`).
/// ======================================================================</summary>
public static class AgendaDeLembretes
{
    public const int MaxTentativas = 8;

    /// <summary>Espera entre tentativas depois de uma falha CERTA (o WhatsApp recusou, ou caiu antes de
    /// chegar). Falha incerta nunca é repetida.</summary>
    private static readonly int[] EsperaMinutos = [1, 5, 15, 30, 60, 120, 180];

    public static readonly TimeSpan FolgaMinimaDuasHoras = TimeSpan.FromMinutes(30);

    public static DateTime? Planejar(TipoLembrete tipo, DateTime inicioLocal, TimeOnly janelaInicio, TimeOnly janelaFim)
    {
        var alvo = tipo == TipoLembrete.D1 ? inicioLocal.AddDays(-1) : inicioLocal.AddHours(-2);
        var hora = TimeOnly.FromDateTime(alvo);
        if (hora < janelaInicio)
        {
            var noInicio = alvo.Date + janelaInicio.ToTimeSpan();
            if (tipo == TipoLembrete.D1) return noInicio;
            return noInicio <= inicioLocal - FolgaMinimaDuasHoras ? noInicio : null;
        }
        if (hora > janelaFim) return alvo.Date + janelaFim.ToTimeSpan();
        return alvo;
    }

    /// <summary>Até quando o lembrete ainda serve (UTC). Depois disso, uma falha não tenta mais: a
    /// véspera não chega 1h antes da consulta, e o de 2h não chega com ela começando.</summary>
    public static DateTime Validade(TipoLembrete tipo, DateTime inicioUtc) =>
        tipo == TipoLembrete.D1 ? inicioUtc.AddHours(-3) : inicioUtc.AddMinutes(-15);

    public static TimeSpan Espera(int tentativas) =>
        TimeSpan.FromMinutes(EsperaMinutos[Math.Clamp(tentativas - 1, 0, EsperaMinutos.Length - 1)]);

    /// <summary>O texto livre (QR, ou oficial com a janela de 24h aberta). FIXO e sem dado clínico:
    /// nome, clínica, profissional, data e hora — nunca especialidade, motivo ou exame.
    /// `hojeLocal` é o dia do ENVIO no fuso da clínica: "amanhã" só quando a consulta é mesmo amanhã (o
    /// lembrete de teste sai dias antes, e o da véspera pode atrasar e virar o dia).</summary>
    public static string TextoLivre(TipoLembrete tipo, DadosDoModelo dados, DateTime hojeLocal) => PreenchedorModelo.Preencher(
        tipo == TipoLembrete.D1
            ? "Olá, {{nome}}! Passando para lembrar da sua consulta " + Quando(dados.Horario, hojeLocal) + ", às {{hora}}, com {{profissional}}, na {{clinica}}."
              + Opcoes
            : "Olá, {{nome}}! Sua consulta com {{profissional}} é hoje às {{hora}}, na {{clinica}}." + Opcoes,
        dados);

    private static string Quando(DateTime? inicioLocal, DateTime hojeLocal)
    {
        if (inicioLocal is not { } inicio) return "em {{data}}";
        return (inicio.Date - hojeLocal.Date).Days switch
        {
            0 => "hoje, {{data}}",
            1 => "amanhã, {{data}}",
            _ => (inicio.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? "no " : "na ")
                 + inicio.ToString("dddd, dd/MM", CultureInfo.GetCultureInfo("pt-BR"))
        };
    }

    /// <summary>O que o paciente pode responder (bloco 3, `InterpretadorResposta`).</summary>
    public const string Opcoes = "\n\nResponda 1 para confirmar, 2 para cancelar ou 3 para remarcar.";

    /// <summary>Como o lembrete aparece nas frases de motivo ("não há template escolhido para ...").</summary>
    public static string Finalidade(TipoLembrete tipo) =>
        tipo == TipoLembrete.D1 ? "o lembrete da véspera" : "o lembrete de 2 horas antes";
}
