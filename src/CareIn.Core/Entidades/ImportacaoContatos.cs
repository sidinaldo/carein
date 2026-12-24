namespace CareIn.Core.Entidades;

/// <summary>De onde veio a base que a clínica importou.</summary>
public enum OrigemContatos { CadastroDaClinica, SistemaAnterior, AgendaDoCelular, Outra }

/// <summary>Quem, da lista importada, pode receber lembrete. O "não" escrito na linha vence sempre.</summary>
public enum RegraDeLembrete { Todos, Marcados, Ninguem }

/// <summary>Se o paciente pode receber mensagem AUTOMÁTICA (lembrete e oferta de vaga). É do cadastro; o
/// pedido de não receber é do NÚMERO (`NumeroListaNegra`) e vence esta autorização.</summary>
public enum AutorizacaoLembrete { Autorizado, SemAutorizacao, Recusado }

/// <summary>===================== UMA IMPORTAÇÃO DE CONTATOS =====================
/// O registro do que a clínica declarou ao trazer a base: a origem, a regra de quem recebe lembrete, quem
/// confirmou e quando. É também o que permite desfazer: cada paciente criado aponta para cá.
///
/// Desfeita não some: fica o registro de quem trouxe, quem desfez e quantos ficaram. Dado de paciente, não.
/// ===========================================================================</summary>
public class ImportacaoContatos : IPertenceAClinica
{
    public const int MaxDetalhe = 200;
    public const int MaxFonte = 120;

    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public OrigemContatos Origem { get; set; }
    /// <summary>Obrigatório quando a origem é `Outra`.</summary>
    public string? OrigemDetalhe { get; set; }
    /// <summary>O nome do arquivo, "Lista colada" ou "Agenda do celular".</summary>
    public string Fonte { get; set; } = null!;
    public RegraDeLembrete Regra { get; set; }
    public int Criados { get; set; }
    public long CriadoPor { get; set; }
    public DateTime CriadoEm { get; set; }

    public DateTime? DesfeitaEm { get; set; }
    public long? DesfeitaPor { get; set; }
    /// <summary>Quantos cadastros saíram ao desfazer. O resto ficou porque já era usado.</summary>
    public int? Apagados { get; set; }
}

public static class TextosContatos
{
    public static readonly MapaDeTexto<OrigemContatos> Origem = new(
        (OrigemContatos.CadastroDaClinica, "cadastro_da_clinica"), (OrigemContatos.SistemaAnterior, "sistema_anterior"),
        (OrigemContatos.AgendaDoCelular, "agenda_do_celular"), (OrigemContatos.Outra, "outra"));

    public static readonly MapaDeTexto<RegraDeLembrete> Regra = new(
        (RegraDeLembrete.Todos, "todos"), (RegraDeLembrete.Marcados, "marcados"), (RegraDeLembrete.Ninguem, "ninguem"));

    public static readonly MapaDeTexto<AutorizacaoLembrete> Autorizacao = new(
        (AutorizacaoLembrete.Autorizado, "autorizado"), (AutorizacaoLembrete.SemAutorizacao, "sem_autorizacao"),
        (AutorizacaoLembrete.Recusado, "recusado"));

    public static string NomeDaOrigem(OrigemContatos o) => o switch
    {
        OrigemContatos.CadastroDaClinica => "Cadastro da própria clínica",
        OrigemContatos.SistemaAnterior => "Sistema que a clínica usava antes",
        OrigemContatos.AgendaDoCelular => "Agenda do celular da clínica",
        _ => "Outra origem"
    };

    public static string NomeDaRegra(RegraDeLembrete r) => r switch
    {
        RegraDeLembrete.Todos => "todos podem receber lembrete",
        RegraDeLembrete.Marcados => "só quem estava com Sim recebe lembrete",
        _ => "ninguém recebe lembrete até autorizar"
    };

    /// <summary>De origem que não é da clínica não se presume autorização: só com o "sim" de cada um.</summary>
    public static bool AceitaTodos(OrigemContatos o) => o != OrigemContatos.Outra;

    /// <summary>Por que a mensagem automática não sai para este cadastro. Nulo = pode sair.</summary>
    public static string? Impedimento(AutorizacaoLembrete a) => a switch
    {
        AutorizacaoLembrete.SemAutorizacao => "O paciente ainda não autorizou receber lembretes.",
        AutorizacaoLembrete.Recusado => "O paciente não aceita receber lembretes.",
        _ => null
    };
}
