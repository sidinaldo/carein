namespace CareIn.Core.Entidades;

/// <summary>Quem é atendido. MÍNIMO aqui (bloco 5, para a consulta ter a quem apontar): nome e o
/// telefone já na chave canônica do WhatsApp. O cadastro completo, a busca e o elo com a conversa são
/// o bloco 6. Nenhum dado clínico (anamnese e evolução são Fase 4).</summary>
public class Paciente : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public string Nome { get; set; } = null!;

    /// <summary>`CanonicalizadorTelefone.Chave`: a mesma chave da conversa do WhatsApp.</summary>
    public string? Telefone { get; set; }
    public DateTime CriadoEm { get; set; }
}

public enum EstadoConsulta { Agendada, Confirmada, Cancelada, Remarcada, Faltou, Atendida }

/// <summary>===================== A CONSULTA =====================
///
/// Um horário de um profissional para um paciente, em instante UTC. O BANCO impede dois horários
/// sobrepostos do mesmo profissional (exclusion constraint sobre `tstzrange(inicio, fim)`) enquanto a
/// consulta ocupa a agenda — agendada, confirmada, faltou ou atendida. Cancelada e remarcada liberam.
///
/// O encaixe forçado fica FORA da constraint (é a decisão explícita de sobrepor) e vai para a trilha
/// com quem forçou. Remarcar não edita: cria a consulta nova ligada a esta (`OrigemId`), e esta vira
/// `remarcada` — o passado não se apaga. O histórico de cada mudança fica em `ConsultaEvento`.
/// ======================================================================</summary>
public class Consulta : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long ProfissionalId { get; set; }
    public long PacienteId { get; set; }
    public long? TipoConsultaId { get; set; }
    public DateTime Inicio { get; set; }
    public DateTime Fim { get; set; }
    public EstadoConsulta Estado { get; set; } = EstadoConsulta.Agendada;
    public bool Encaixe { get; set; }
    public string? Observacao { get; set; }

    /// <summary>A consulta que esta remarcou (a antiga, agora `remarcada`).</summary>
    public long? OrigemId { get; set; }

    /// <summary>A consulta de que esta é o retorno.</summary>
    public long? RetornoDeId { get; set; }

    /// <summary>Prazo do retorno indicado pelo médico: "voltar até esta data".</summary>
    public DateOnly? RetornoAte { get; set; }

    public DateTime CriadoEm { get; set; }
    public long? CriadoPor { get; set; }
    public DateTime AtualizadoEm { get; set; }
}

/// <summary>Uma linha do histórico da consulta: quem, quando, de que estado para qual, e por quê.
/// Só recebe inclusões.</summary>
public class ConsultaEvento : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long ConsultaId { get; set; }
    public EstadoConsulta? De { get; set; }
    public EstadoConsulta Para { get; set; }
    public string? Motivo { get; set; }
    public long? UsuarioId { get; set; }
    public DateTime Quando { get; set; }
}

public static class TextosConsulta
{
    public static readonly MapaDeTexto<EstadoConsulta> Estado = new(
        (EstadoConsulta.Agendada, "agendada"), (EstadoConsulta.Confirmada, "confirmada"),
        (EstadoConsulta.Cancelada, "cancelada"), (EstadoConsulta.Remarcada, "remarcada"),
        (EstadoConsulta.Faltou, "faltou"), (EstadoConsulta.Atendida, "atendida"));

    /// <summary>Os estados que OCUPAM a agenda (entram na constraint e no motor como "ocupado").</summary>
    public static readonly EstadoConsulta[] Ocupam =
        [EstadoConsulta.Agendada, EstadoConsulta.Confirmada, EstadoConsulta.Faltou, EstadoConsulta.Atendida];
}
