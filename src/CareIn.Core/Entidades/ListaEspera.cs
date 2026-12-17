namespace CareIn.Core.Entidades;

public enum TurnoPreferido { Qualquer, Manha, Tarde }

public enum EstadoEntradaLista
{
    /// <summary>Na fila, pela ordem de chegada.</summary>
    Aguardando,
    /// <summary>Com uma oferta em aberto: não recebe outra até responder ou o prazo passar.</summary>
    Ofertada,
    /// <summary>Ficou com uma vaga (`ConsultaId`).</summary>
    Atendida,
    /// <summary>Saiu: pediu pelo WhatsApp ou a recepção tirou.</summary>
    Saiu
}

/// <summary>===================== A LISTA DE ESPERA =====================
///
/// Um paciente esperando horário com UM profissional ou com QUALQUER profissional de uma
/// especialidade, com a preferência de dias da semana e turno. A ordem é a de chegada (`CriadoEm`):
/// recusar uma oferta mantém o lugar; só sair da lista tira.
/// ======================================================================</summary>
public class EntradaListaEspera : IPertenceAClinica
{
    public const int MaxObservacao = 300;

    /// <summary>Todos os dias (bit d = `DayOfWeek` d; 0 também quer dizer "qualquer dia").</summary>
    public const int TodosOsDias = 0b111_1111;

    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long PacienteId { get; set; }
    public long? ProfissionalId { get; set; }
    public long? EspecialidadeId { get; set; }
    public int DiasSemana { get; set; }
    public TurnoPreferido Turno { get; set; } = TurnoPreferido.Qualquer;
    public EstadoEntradaLista Estado { get; set; } = EstadoEntradaLista.Aguardando;
    public string? Observacao { get; set; }
    public long? ConsultaId { get; set; }
    public long? CriadoPor { get; set; }
    public DateTime CriadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }
}

public enum EstadoVaga
{
    /// <summary>Livre, esperando quem fique com ela.</summary>
    Aberta,
    /// <summary>Alguém da lista ficou com ela (`ConsultaId`): é a "vaga reaproveitada".</summary>
    Preenchida,
    /// <summary>Deixou de estar livre por outro caminho: a recepção marcou alguém, um bloqueio...</summary>
    Perdida,
    /// <summary>Chegou perto demais do horário sem ninguém aceitar.</summary>
    Expirada
}

/// <summary>Um horário que vagou: nasce NA TRANSAÇÃO do cancelamento ou da remarcação (de qualquer
/// canal), com a lista ligada e o horário ainda longe o bastante para ser oferecido.</summary>
public class Vaga : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long ConsultaOrigemId { get; set; }
    public long ProfissionalId { get; set; }
    public long? TipoConsultaId { get; set; }
    public DateTime Inicio { get; set; }
    public DateTime Fim { get; set; }
    public EstadoVaga Estado { get; set; } = EstadoVaga.Aberta;
    public long? ConsultaId { get; set; }
    public DateTime CriadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }
}

public enum EstadoOferta
{
    /// <summary>Mandada, esperando a resposta até `PrazoAte`.</summary>
    Ofertada,
    Aceita,
    /// <summary>Recusou e continua na lista.</summary>
    Recusada,
    /// <summary>Recusou e saiu da lista.</summary>
    Saiu,
    /// <summary>O prazo passou sem resposta: a vaga vai para o próximo.</summary>
    Expirada,
    /// <summary>A mensagem não saiu (número oficial sem template fora da janela, opt-out...): a
    /// recepção vê "ligar" e a vaga vai para o próximo.</summary>
    NaoSaiu,
    /// <summary>A vaga deixou de existir com a oferta em aberto, ou foi ocupada no momento do aceite.</summary>
    Perdida
}

public enum OrigemOferta { Automatica, Manual }

/// <summary>Uma vaga oferecida a UMA entrada da lista. Só uma oferta em aberto por vaga
/// (`uq_ofertas_vaga_aberta`) e uma por entrada (a entrada fica `ofertada`).</summary>
public class OfertaVaga : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long VagaId { get; set; }
    public long EntradaId { get; set; }
    public EstadoOferta Estado { get; set; } = EstadoOferta.Ofertada;
    public OrigemOferta Origem { get; set; } = OrigemOferta.Automatica;
    public DateTime PrazoAte { get; set; }
    public long? ConversaId { get; set; }
    public long? MensagemId { get; set; }
    public string? Motivo { get; set; }
    public long? CriadoPor { get; set; }
    public DateTime CriadoEm { get; set; }
    public DateTime? RespondidaEm { get; set; }
}

/// <summary>A lista de espera da clínica. Uma linha por clínica; antes de salvar vale o padrão:
/// DESLIGADA.</summary>
public class ConfiguracaoListaEspera : IPertenceAClinica
{
    public const int PrazoPadrao = 60;
    public const int PrazoMinimo = 10;
    public const int PrazoMaximo = 24 * 60;

    public long ClinicaId { get; set; }
    public bool Ativo { get; set; }
    public int PrazoMinutos { get; set; } = PrazoPadrao;

    /// <summary>O número que manda. Nulo = o único número conectado, como nos lembretes.</summary>
    public long? ConexaoId { get; set; }

    /// <summary>O template para o número oficial com a janela de 24h fechada.</summary>
    public long? ModeloId { get; set; }
    public DateTime AtualizadoEm { get; set; }
}

public static class TextosListaEspera
{
    public static readonly MapaDeTexto<TurnoPreferido> Turno = new(
        (TurnoPreferido.Qualquer, "qualquer"), (TurnoPreferido.Manha, "manha"), (TurnoPreferido.Tarde, "tarde"));

    public static readonly MapaDeTexto<EstadoEntradaLista> EstadoEntrada = new(
        (EstadoEntradaLista.Aguardando, "aguardando"), (EstadoEntradaLista.Ofertada, "ofertada"),
        (EstadoEntradaLista.Atendida, "atendida"), (EstadoEntradaLista.Saiu, "saiu"));

    public static readonly MapaDeTexto<EstadoVaga> EstadoVaga = new(
        (Entidades.EstadoVaga.Aberta, "aberta"), (Entidades.EstadoVaga.Preenchida, "preenchida"),
        (Entidades.EstadoVaga.Perdida, "perdida"), (Entidades.EstadoVaga.Expirada, "expirada"));

    public static readonly MapaDeTexto<EstadoOferta> EstadoOferta = new(
        (Entidades.EstadoOferta.Ofertada, "ofertada"), (Entidades.EstadoOferta.Aceita, "aceita"),
        (Entidades.EstadoOferta.Recusada, "recusada"), (Entidades.EstadoOferta.Saiu, "saiu"),
        (Entidades.EstadoOferta.Expirada, "expirada"), (Entidades.EstadoOferta.NaoSaiu, "nao_saiu"),
        (Entidades.EstadoOferta.Perdida, "perdida"));

    public static readonly MapaDeTexto<OrigemOferta> Origem = new(
        (OrigemOferta.Automatica, "automatica"), (OrigemOferta.Manual, "manual"));
}
