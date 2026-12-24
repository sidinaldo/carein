namespace CareIn.Core.Entidades;

/// <summary>O tenant. A clínica só enxerga a si mesma (filtro por `Id`).</summary>
public class Clinica
{
    public const string FusoPadrao = "America/Fortaleza"; // Natal: UTC-3, sem horário de verão

    public long Id { get; set; }
    public string Nome { get; set; } = null!;

    /// <summary>Identificador público, usado no portal `/agendar/&lt;slug&gt;`. Único, minúsculo.</summary>
    public string Slug { get; set; } = null!;

    /// <summary>Fuso IANA da clínica. Todo horário mostrado ou agendado é convertido por ele; o
    /// banco guarda sempre UTC (timestamptz).</summary>
    public string FusoHorario { get; set; } = FusoPadrao;

    /// <summary>Falsa = clínica BLOQUEADA pelo operador SoftIO (Fase 4, bloco 6): ninguém entra, as
    /// sessões caem, e nada sai (lembrete, lista de espera, portal, TV, envio pelo WhatsApp). Nada é
    /// apagado e as mensagens recebidas continuam sendo guardadas. Só o operador muda.</summary>
    public bool Ativa { get; set; } = true;
    public DateTime? BloqueadaEm { get; set; }
    public string? MotivoBloqueio { get; set; }

    /// <summary>Clínica de DEMONSTRAÇÃO (apresentação, teste). Funciona igual às outras; só ganha um selo
    /// no painel do operador e não entra na contagem de quem está travado na ativação. Só o operador marca.</summary>
    public bool Demonstracao { get; set; }

    /// <summary>O tipo escolhido na criação, ou depois pelo dono. NULO = clínica criada antes dos modelos.</summary>
    public TipoClinica? Tipo { get; set; }

    /// <summary>Só na multiprofissional: as áreas que ela atende (textos de `TextosClinica.Tipo`).</summary>
    public string[] Areas { get; set; } = [];

    /// <summary>LGPD (Fase 4): o encarregado indicado pela CLÍNICA (a controladora) e como falar com ele.</summary>
    public string? EncarregadoNome { get; set; }
    public string? EncarregadoContato { get; set; }

    /// <summary>Contato da clínica (Fase 2). Opcionais: o onboarding pede, não exige.</summary>
    public string? Telefone { get; set; }
    public string? EmailContato { get; set; }
    public string? Endereco { get; set; }

    /// <summary>Antecedência mínima para marcar, em minutos (Fase 2, motor de slots): horário que
    /// começa antes de `agora + antecedência` não é oferecido. 0 = a recepção marca até em cima da
    /// hora. Vai até 7 dias.</summary>
    public int AntecedenciaMinimaMinutos { get; set; }
    public const int AntecedenciaMaximaMinutos = 7 * 24 * 60;

    /// <summary>O WhatsApp oficial (Cloud API) liberado para ENVIAR. Desligado por padrão: o número
    /// oficial recebe, não envia, e a tela de templates some (ver `OficialForaDoPlano`).
    ///
    /// ⚠️ SÓ O OPERADOR DO CAREIN LIGA (rota de administração, `X-Chave-Admin`), nunca a própria
    /// clínica: é recurso pago, com custo na Meta. A clínica só enxerga o estado. Quando houver plano
    /// comercial, esta chave passa a derivar do plano — a regra de envio não muda.</summary>
    public bool WhatsappOficialLiberado { get; set; }

    /// <summary>AJUSTE do operador ao teto de números de WhatsApp (conexões). NULO = vale o do plano
    /// (Fase 4, bloco 5: o teto deriva do plano; o piloto dá 5, decisão do Muse). Preenchido, vale
    /// ele — para mais ou para menos — até o operador mudar. SÓ O OPERADOR mexe (rota de administração).</summary>
    public int? LimiteConexoes { get; set; }
    public const int LimiteConexoesPadrao = 5;
    public const int LimiteConexoesMaximo = 50;

    /// <summary>===================== PORTAL PÚBLICO (FASE 3) =====================
    /// `/agendar/&lt;slug&gt;`: o paciente marca sozinho, sem login. DESLIGADO por padrão — a clínica liga
    /// quando a grade estiver pronta. Com `PortalExigeAprovacao`, a marcação online nasce `solicitada`
    /// (segura o horário) e só vira `agendada` quando a recepção aprova. `PortalDiasAFrente` é até onde o
    /// portal mostra horários.
    /// ==============================================================</summary>
    public bool PortalAtivo { get; set; }
    public bool PortalExigeAprovacao { get; set; }
    public int PortalDiasAFrente { get; set; } = PortalDiasPadrao;
    public const int PortalDiasPadrao = 30;
    public const int PortalDiasMaximo = 120;

    /// <summary>Trava da chamada: ligada, o próximo paciente só é chamado depois que o profissional
    /// encerra o atendimento anterior de HOJE ("Encerrar e chamar" continua valendo). DESLIGADA por
    /// padrão: chamar com outro em atendimento é permitido.</summary>
    public bool TravaChamada { get; set; }

    /// <summary>O WhatsApp usado na consulta de teste (mesma chave da conversa). Fica depois de apagar o teste:
    /// o que saiu para ele não conta como a primeira mensagem da clínica.</summary>
    public string? TelefoneDeTeste { get; set; }

    public DateTime CriadoEm { get; set; }
}
