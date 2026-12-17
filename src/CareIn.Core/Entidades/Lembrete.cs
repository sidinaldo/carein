namespace CareIn.Core.Entidades;

public enum TipoLembrete { D1, H2 }

public enum EstadoLembrete
{
    /// <summary>Esperando a hora (ou a próxima tentativa, depois de uma falha certa).</summary>
    Pendente,
    /// <summary>Pego por uma rodada e indo ao WhatsApp. Se a rodada morrer aqui, vira `Incerto`.</summary>
    Enviando,
    Enviado,
    /// <summary>Não sai, de propósito, com o motivo: consulta cancelada, opt-out, sem template...</summary>
    Descartado,
    /// <summary>Falhou de vez: acabaram as tentativas, ou passou da hora em que ainda servia.</summary>
    Falhou,
    /// <summary>Pode ter chegado (a resposta não voltou). Nunca é reenviado: antes um lembrete a menos
    /// que dois.</summary>
    Incerto
}

/// <summary>===================== O LEMBRETE (OUTBOX) =====================
///
/// Nasce NA MESMA TRANSAÇÃO da consulta (marcar, remarcar, portal): se a consulta existe, os lembretes
/// dela existem. Um por consulta e tipo (`uq_lembretes_consulta_tipo`) — é o "envio único". A rodada
/// pega os vencidos com `FOR UPDATE SKIP LOCKED`, marca `enviando` e grava ANTES de chamar o WhatsApp;
/// e REVALIDA a consulta a cada tentativa: cancelada, remarcada ou já começada não recebe lembrete.
///
/// A mensagem que sai fica na conversa como qualquer automática (`MensagemId`); a que não sai fica
/// com o motivo, aqui e na conversa.
/// ======================================================================</summary>
public class Lembrete : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long ConsultaId { get; set; }
    public TipoLembrete Tipo { get; set; }
    public EstadoLembrete Estado { get; set; } = EstadoLembrete.Pendente;

    /// <summary>A hora planejada (UTC), já dentro do horário de envio da clínica.</summary>
    public DateTime AgendadoPara { get; set; }

    /// <summary>Quando a rodada pode pegá-lo: a hora planejada, ou a próxima tentativa.</summary>
    public DateTime ProximaTentativaEm { get; set; }
    public int Tentativas { get; set; }
    public long? MensagemId { get; set; }
    public string? Motivo { get; set; }
    public DateTime CriadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }
}

/// <summary>Os lembretes da clínica: ligados ou não, por qual número saem, com qual template (no número
/// oficial, fora da janela de 24h) e em que faixa do dia podem sair. Uma linha por clínica, nascida
/// na primeira vez que alguém salva — antes disso vale o padrão: DESLIGADO.</summary>
public class ConfiguracaoLembretes : IPertenceAClinica
{
    public long ClinicaId { get; set; }
    public bool Ativo { get; set; }
    public bool VesperaAtivo { get; set; } = true;
    public bool DuasHorasAtivo { get; set; } = true;

    /// <summary>O número que manda. Nulo = o único número conectado da clínica, se houver um só.</summary>
    public long? ConexaoId { get; set; }
    public long? ModeloVesperaId { get; set; }
    public long? ModeloDuasHorasId { get; set; }

    /// <summary>A faixa do dia (hora local da clínica) em que lembrete pode sair: não acordar paciente.</summary>
    public TimeOnly JanelaInicio { get; set; } = JanelaInicioPadrao;
    public TimeOnly JanelaFim { get; set; } = JanelaFimPadrao;
    public DateTime AtualizadoEm { get; set; }

    public static readonly TimeOnly JanelaInicioPadrao = new(8, 0);
    public static readonly TimeOnly JanelaFimPadrao = new(20, 0);
}

public static class TextosLembrete
{
    public static readonly MapaDeTexto<TipoLembrete> Tipo = new((TipoLembrete.D1, "d1"), (TipoLembrete.H2, "h2"));

    public static readonly MapaDeTexto<EstadoLembrete> Estado = new(
        (EstadoLembrete.Pendente, "pendente"), (EstadoLembrete.Enviando, "enviando"), (EstadoLembrete.Enviado, "enviado"),
        (EstadoLembrete.Descartado, "descartado"), (EstadoLembrete.Falhou, "falhou"), (EstadoLembrete.Incerto, "incerto"));
}
