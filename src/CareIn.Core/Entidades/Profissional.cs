namespace CareIn.Core.Entidades;

/// <summary>===================== QUEM ATENDE =====================
///
/// O profissional é quem aparece na agenda. PODE ou NÃO ser usuário do sistema: o médico que só
/// atende não precisa de login (`UsuarioId` nulo); quando tem, a ligação é de no máximo um para um.
///
/// Não se apaga: sai da agenda com `Ativo = false`, porque consultas antigas continuam apontando
/// para ele.
/// ======================================================================</summary>
public class Profissional : IPertenceAClinica
{
    public const int DuracaoMinima = 5;
    public const int DuracaoMaxima = 480;

    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public string Nome { get; set; } = null!;

    /// <summary>Registro no conselho (CRM, CRO, CRP…), livre e opcional.</summary>
    public string? Registro { get; set; }

    /// <summary>Duração da consulta quando o tipo não diz outra. Múltiplo de 5 minutos.</summary>
    public int DuracaoPadraoMinutos { get; set; } = 30;

    /// <summary>Cor na agenda, `#rrggbb` minúsculo.</summary>
    public string Cor { get; set; } = null!;

    /// <summary>Onde atende ("Sala 2"), livre e opcional. Aparece na TV e na sala de espera; o turno da
    /// grade pode trocar.</summary>
    public string? Sala { get; set; }
    public const int SalaMaxima = 40;

    public bool Ativo { get; set; } = true;
    public long? UsuarioId { get; set; }
    public DateTime CriadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }

    public List<ProfissionalEspecialidade> Especialidades { get; set; } = [];
}

/// <summary>Uma especialidade do catálogo da clínica (Cardiologia, Psicologia…). Não se apaga: sai das
/// opções com `Ativa = false`, e quem já a tinha continua com ela.</summary>
public class Especialidade : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public string Nome { get; set; } = null!;
    public bool Ativa { get; set; } = true;
    public DateTime CriadoEm { get; set; }
}

/// <summary>A ligação N:N profissional ↔ especialidade. Aponta para `(id, clinica_id)` dos dois lados:
/// o banco recusa ligar o profissional de uma clínica à especialidade de outra.</summary>
public class ProfissionalEspecialidade : IPertenceAClinica
{
    public long ClinicaId { get; set; }
    public long ProfissionalId { get; set; }
    public long EspecialidadeId { get; set; }
}

/// <summary>===================== TIPO DE CONSULTA =====================
///
/// Primeira vez, retorno, avaliação… cada um com a SUA duração, que manda sobre a padrão do
/// profissional. O preço é só referência para a recepção responder ao paciente: não há financeiro
/// nesta fase, e nada é cobrado a partir dele.
/// ======================================================================</summary>
public class TipoConsulta : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public string Nome { get; set; } = null!;
    public int DuracaoMinutos { get; set; }
    public decimal? PrecoReferencia { get; set; }
    public bool Ativo { get; set; } = true;
    public DateTime CriadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }
}
