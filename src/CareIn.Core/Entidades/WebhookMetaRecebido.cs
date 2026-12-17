namespace CareIn.Core.Entidades;

/// <summary>A fila de entrada do webhook da Meta. Cada MUDANÇA aceita de uma entrega
/// (`entry[].changes[]`) vira uma linha aqui, e o webhook responde 200 na hora; quem processa é um
/// serviço em segundo plano.
///
/// ⚠️ PERSISTIDA, E NÃO EM MEMÓRIA. A Meta para de reenviar o que já recebeu 200: uma fila só em
/// memória perderia, num reinício da API, justamente as mensagens que a Meta já considera entregues.
///
/// A clínica é a da conexão, resolvida EXPLICITAMENTE pelo `phone_number_id` na chegada — nunca pelo
/// contexto, que vale 0 no webhook. A linha é transitória: processada, é apagada depois de alguns dias.</summary>
public class WebhookMetaRecebido : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long ConexaoId { get; set; }

    /// <summary>O `field` da mudança: `messages` (mensagens e status) ou os de template/conta.</summary>
    public string Campo { get; set; } = null!;

    /// <summary>A mudança inteira (`{ field, value }`), como a Meta mandou.</summary>
    public string Payload { get; set; } = null!;

    public DateTime RecebidoEm { get; set; }

    /// <summary>Reservada por uma rodada. Reserva velha (a rodada morreu no meio) volta para a fila.</summary>
    public DateTime? ProcessandoDesde { get; set; }

    public DateTime? ProcessadoEm { get; set; }

    /// <summary>Quantas vezes foi reservada. Depois de 5, fica parada com o `Erro` para investigar.</summary>
    public short Tentativas { get; set; }

    public string? Erro { get; set; }
}
