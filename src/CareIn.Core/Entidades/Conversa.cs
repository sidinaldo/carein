namespace CareIn.Core.Entidades;

/// <summary>A conversa do paciente com a clínica, por um número da clínica: UMA por (conexão,
/// telefone). É o destino de toda mensagem que chega ou sai pelos dois canais.
///
/// Copiada do Nexora com a cirurgia da Fase 1: lá a conversa era de um CONTATO de CRM (lead,
/// funil, responsável, resolvida/aberta). Aqui não há contato nem paciente ainda — o elo com o
/// paciente nasce na Fase 2 — e a conversa é achada pela `TelefoneChave`, a mesma forma do número
/// com e sem o nono dígito (`CanonicalizadorTelefone.Chave`). "(84) 98888-7777" e
/// "558488887777@s.whatsapp.net" caem aqui, na mesma linha.</summary>
public class Conversa : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long ConexaoId { get; set; }

    /// <summary>`CanonicalizadorTelefone.Chave`: a chave única da conversa dentro da conexão.</summary>
    public string TelefoneChave { get; set; } = null!;

    /// <summary>O número como o WhatsApp mandou da última vez, canonicalizado (55 + DDD + número).</summary>
    public string Telefone { get; set; } = null!;

    /// <summary>O número EXATO que a Cloud API usa para a pessoa (`wa_id`). O envio oficial vai para
    /// ele: com ou sem o nono dígito, é o que a Meta reconhece. Nulo na Evolution.</summary>
    public string? WaId { get; set; }

    /// <summary>O LID do WhatsApp (`...@lid`), tirado da confirmação de entrega da Evolution. É o que
    /// abre a edição de mensagem do paciente (ver `EdicaoMensagem`).</summary>
    public string? Lid { get; set; }

    /// <summary>O nome do perfil do WhatsApp do paciente. Só exibição: não é o nome do cadastro.</summary>
    public string? NomePerfil { get; set; }

    /// <summary>A última mensagem DO PACIENTE. É o início da janela de 24h da Cloud API
    /// (`Janela24h`). Só anda para frente.</summary>
    public DateTime? UltimaEntradaEm { get; set; }

    /// <summary>A mensagem mais recente, nas duas direções — a ordem da lista. Pela hora da
    /// MENSAGEM, não da chegada: a entrega atrasada não reordena nada.</summary>
    public DateTime UltimaMensagemEm { get; set; }

    public DirecaoMensagem? UltimaMensagemDirecao { get; set; }
    public string? UltimaMensagemPrevia { get; set; }

    /// <summary>Entradas ainda não lidas pela recepção. A saída zera.</summary>
    public int NaoLidas { get; set; }

    /// <summary>Desde quando o paciente espera resposta. Nulo = ninguém esperando.</summary>
    public DateTime? AguardandoDesde { get; set; }

    public DateTime CriadoEm { get; set; }
}
