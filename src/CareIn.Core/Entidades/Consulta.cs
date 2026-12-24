namespace CareIn.Core.Entidades;

/// <summary>===================== O PACIENTE =====================
///
/// Quem é atendido. Nasce do `Contato` do Nexora sem o funil: só cadastro (nome, telefone, e-mail,
/// nascimento, CPF, observação administrativa). DADO CLÍNICO NÃO MORA AQUI — anamnese e evolução
/// são a Fase 4, em tabela própria e com gesto próprio, para que ver o cadastro nunca abra o
/// prontuário.
///
/// O telefone fica na MESMA chave da conversa do WhatsApp (`CanonicalizadorTelefone.Chave`): é o elo
/// paciente↔conversa, sem coluna a mais. Um telefone pode ser de mais de um paciente (a mãe marca
/// pelos filhos); o que não se repete na clínica é o par telefone + nome, nem o CPF. A mesma pessoa
/// em duas clínicas são dois pacientes, sem nada em comum.
///
/// Não se apaga: sai das buscas com `Ativo = false`, e as consultas dele continuam apontando para cá.
/// ======================================================================</summary>
public class Paciente : IPertenceAClinica
{
    public const int MaxNome = 120;
    public const int MaxObservacao = 500;

    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public string Nome { get; set; } = null!;

    /// <summary>`CanonicalizadorTelefone.Chave`: a mesma chave da conversa do WhatsApp.</summary>
    public string? Telefone { get; set; }
    public string? Email { get; set; }
    public DateOnly? DataNascimento { get; set; }

    /// <summary>Só os 11 dígitos, com dígito verificador conferido.</summary>
    public string? Cpf { get; set; }

    /// <summary>Observação de RECEPÇÃO ("prefere manhã", "vem com acompanhante"). Nada clínico.</summary>
    public string? Observacao { get; set; }
    public bool Ativo { get; set; } = true;

    /// <summary>O paciente da CONSULTA DE TESTE da implantação (no máximo um por clínica). Toda consulta dele
    /// é teste: fica fora das métricas, não abre vaga na lista de espera e se apaga de uma vez.</summary>
    public bool Teste { get; set; }
    public const string NomeDeTeste = "Paciente de teste";

    /// <summary>A importação de contatos que criou este cadastro. Nulo = nasceu na recepção, no portal ou na conversa.</summary>
    public long? ImportacaoId { get; set; }
    /// <summary>A importação da agenda já marcada que criou este cadastro.</summary>
    public long? ImportacaoAgendaId { get; set; }
    public AutorizacaoLembrete AutorizacaoLembrete { get; set; } = AutorizacaoLembrete.Autorizado;
    public DateTime CriadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }
}

/// <summary>`Aguardando` = chegou e está na sala de espera (check-in); `EmAtendimento` = foi chamado.</summary>
public enum EstadoConsulta { Agendada, Confirmada, Cancelada, Remarcada, Faltou, Atendida, Solicitada, Aguardando, EmAtendimento }

/// <summary>Por onde a consulta nasceu. A recepção (painel) ou o paciente (portal público).</summary>
public enum CanalConsulta { Recepcao, Portal, Lista }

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
    public CanalConsulta Canal { get; set; } = CanalConsulta.Recepcao;
    public string? Observacao { get; set; }

    /// <summary>A consulta que esta remarcou (a antiga, agora `remarcada`).</summary>
    public long? OrigemId { get; set; }

    /// <summary>A consulta de que esta é o retorno.</summary>
    public long? RetornoDeId { get; set; }

    /// <summary>Prazo do retorno indicado pelo médico: "voltar até esta data".</summary>
    public DateOnly? RetornoAte { get; set; }

    /// <summary>Quando o paciente chegou (check-in). Nulo enquanto não chegou.</summary>
    public DateTime? ChegouEm { get; set; }

    /// <summary>Quando foi chamado da sala de espera para o atendimento.</summary>
    public DateTime? ChamadoEm { get; set; }

    /// <summary>A importação que trouxe esta consulta da agenda antiga. Enquanto o dono não confere, os lembretes
    /// dela ficam parados.</summary>
    public long? ImportacaoAgendaId { get; set; }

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

    /// <summary>Por onde veio: a recepção (com o usuário), o portal ou a resposta no WhatsApp (o
    /// paciente, sem usuário).</summary>
    public CanalEvento Canal { get; set; } = CanalEvento.Recepcao;
    public DateTime Quando { get; set; }
}

public enum CanalEvento { Recepcao, Portal, Whatsapp }

public static class TextosConsulta
{
    public static readonly MapaDeTexto<EstadoConsulta> Estado = new(
        (EstadoConsulta.Agendada, "agendada"), (EstadoConsulta.Confirmada, "confirmada"),
        (EstadoConsulta.Cancelada, "cancelada"), (EstadoConsulta.Remarcada, "remarcada"),
        (EstadoConsulta.Faltou, "faltou"), (EstadoConsulta.Atendida, "atendida"),
        (EstadoConsulta.Solicitada, "solicitada"), (EstadoConsulta.Aguardando, "aguardando"),
        (EstadoConsulta.EmAtendimento, "em_atendimento"));

    public static readonly MapaDeTexto<CanalConsulta> Canal = new(
        (CanalConsulta.Recepcao, "recepcao"), (CanalConsulta.Portal, "portal"), (CanalConsulta.Lista, "lista"));

    public static readonly MapaDeTexto<CanalEvento> CanalEvento = new(
        (Entidades.CanalEvento.Recepcao, "recepcao"), (Entidades.CanalEvento.Portal, "portal"),
        (Entidades.CanalEvento.Whatsapp, "whatsapp"));

    /// <summary>Os estados que OCUPAM a agenda (entram na constraint e no motor como "ocupado").
    /// `solicitada` (portal com aprovação) ocupa: segura o horário até a recepção decidir.</summary>
    public static readonly EstadoConsulta[] Ocupam =
        [EstadoConsulta.Agendada, EstadoConsulta.Confirmada, EstadoConsulta.Faltou, EstadoConsulta.Atendida,
         EstadoConsulta.Solicitada, EstadoConsulta.Aguardando, EstadoConsulta.EmAtendimento];
}
