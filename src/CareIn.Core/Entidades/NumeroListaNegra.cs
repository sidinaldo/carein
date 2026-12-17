namespace CareIn.Core.Entidades;

/// <summary>O OPT-OUT DO PACIENTE: um número que NUNCA recebe mensagem automática (lembrete,
/// confirmação, aviso). Quem pediu para não receber entra aqui, e o envio automático confere antes de
/// cada disparo e pula quem está na lista.
///
/// ⚠️ VALE PELO NÚMERO, COM OU SEM O 9º DÍGITO. `TelefoneChave` é a `CanonicalizadorTelefone.Chave` —
/// a mesma para "(84) 98888-7777" e "558488887777" —, e é ela que o índice único e a conferência
/// usam. `Telefone` guarda o número como foi incluído, só para a tela mostrar.
///
/// ⚠️ SÓ O AUTOMÁTICO. A resposta da recepção numa conversa continua: a lista é "não me mande
/// mensagem automática", e não "não fale comigo".
///
/// Pelo número, e não pelo paciente: entra mesmo sem cadastro (o pedido veio por telefone), e
/// continua valendo se o cadastro for apagado e voltar com outro nome.</summary>
public class NumeroListaNegra : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }

    /// <summary>A forma de 13 dígitos quando existe (ver `CanonicalizadorTelefone.Chave`).</summary>
    public string TelefoneChave { get; set; } = null!;

    /// <summary>Canonicalizado, só dígitos, como foi incluído.</summary>
    public string Telefone { get; set; } = null!;

    /// <summary>Por que entrou, opcional — "pediu para não receber lembretes".</summary>
    public string? Motivo { get; set; }

    /// <summary>Quem incluiu. Nulo = não foi uma pessoa da equipe.</summary>
    public long? IncluidoPor { get; set; }

    public DateTime CriadoEm { get; set; }
}
