namespace CareIn.Core.Entidades;

/// <summary>Um template da API oficial. Fora da janela de 24h, a Meta só deixa sair mensagem de um
/// template que ela APROVOU antes. Este é o registro dele do nosso lado: o texto com as variáveis por
/// NOME (`{{nome}}`, `{{data}}`…) e o que a Meta decidiu.
///
/// ⚠️ DA CONTA (WABA), E NÃO DO NÚMERO: a Meta aprova o template para a conta inteira, e qualquer
/// número dela pode enviá-lo. `ConexaoId` é a DONA — por onde ele foi criado, e de qual token ele vai
/// à revisão.
///
/// ⚠️ NADA DE DIAGNÓSTICO OU MOTIVO DA CONSULTA: as variáveis são uma lista fechada
/// (ver `PreenchedorModelo`). Só o RASCUNHO é editável.</summary>
public class ModeloMensagem : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long ConexaoId { get; set; }
    public string WabaId { get; set; } = null!;

    /// <summary>O nome NA META: minúsculas, números e `_` (ver `PreenchedorModelo.NomeParaMeta`).</summary>
    public string Nome { get; set; } = null!;

    public CategoriaModelo Categoria { get; set; } = CategoriaModelo.Utility;

    /// <summary>O código de idioma da Meta (`pt_BR`).</summary>
    public string Idioma { get; set; } = "pt_BR";

    /// <summary>O texto com as variáveis por NOME. A Meta recebe a versão numerada.</summary>
    public string Corpo { get; set; } = null!;

    /// <summary>As variáveis do corpo, na ordem em que viram `{{1}}`, `{{2}}`…</summary>
    public string[] Variaveis { get; set; } = [];

    public StatusModelo Status { get; set; } = StatusModelo.Rascunho;

    /// <summary>Por que a Meta recusou, já em português.</summary>
    public string? MotivoRejeicao { get; set; }

    /// <summary>O id do template na Meta: é por ele que o status volta, no webhook e na consulta.</summary>
    public string? IdMeta { get; set; }

    public QualidadeMeta? Qualidade { get; set; }
    public DateTime? QualidadeAtualizadaEm { get; set; }

    public DateTime CriadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }

    public Conexao Conexao { get; set; } = null!;
}
