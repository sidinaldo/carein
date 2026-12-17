namespace CareIn.Core.Entidades;

public enum EstadoResposta
{
    /// <summary>Esperando a rodada.</summary>
    Pendente,
    /// <summary>Entendida e aplicada (confirmou, cancelou, pediu para remarcar).</summary>
    Tratada,
    /// <summary>Não deu para entender: fica com a recepção, na conversa. Nenhum robô responde.</summary>
    Ambigua,
    /// <summary>Não há mais consulta esperando resposta (já começou, foi cancelada pela recepção...).</summary>
    SemConsulta
}

/// <summary>===================== A RESPOSTA A UM LEMBRETE (OUTBOX DE ENTRADA) =====================
///
/// Nasce NA MESMA TRANSAÇÃO da mensagem recebida, só quando a conversa tem um lembrete enviado de
/// consulta que ainda vai acontecer. O webhook não decide nada: grava e responde 200. A rodada
/// (`ProcessadorRespostas`) pega com `FOR UPDATE SKIP LOCKED`, interpreta e aplica — uma mensagem,
/// uma resposta (`uq_respostas_paciente_mensagem`), mesmo que o webhook chegue duas vezes.
/// ======================================================================================</summary>
public class RespostaPaciente : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long MensagemId { get; set; }
    public long ConversaId { get; set; }
    public EstadoResposta Estado { get; set; } = EstadoResposta.Pendente;
    public string? Intencao { get; set; }
    public long? ConsultaId { get; set; }

    /// <summary>Quando a resposta era a uma oferta da lista de espera (bloco 4).</summary>
    public long? OfertaId { get; set; }
    public DateTime CriadoEm { get; set; }
    public DateTime? TratadoEm { get; set; }
}

/// <summary>O link do portal para o paciente REMARCAR a própria consulta, mandado na conversa quando
/// ele responde "remarcar". O token vai no fragmento do endereço (#r=...) e só o hash fica aqui; vale
/// uma vez e até a consulta começar.</summary>
public class LinkRemarcacao : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long ConsultaId { get; set; }
    public string TokenHash { get; set; } = null!;
    public DateTime ExpiraEm { get; set; }
    public DateTime? UsadoEm { get; set; }
    public DateTime CriadoEm { get; set; }
}

public static class TextosResposta
{
    public static readonly MapaDeTexto<EstadoResposta> Estado = new(
        (EstadoResposta.Pendente, "pendente"), (EstadoResposta.Tratada, "tratada"),
        (EstadoResposta.Ambigua, "ambigua"), (EstadoResposta.SemConsulta, "sem_consulta"));
}
