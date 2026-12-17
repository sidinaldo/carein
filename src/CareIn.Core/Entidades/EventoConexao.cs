namespace CareIn.Core.Entidades;

/// <summary>Cada aviso da Meta sobre o número, a conta ou um template vira uma linha: é o histórico
/// que o dono consulta na tela da conexão, e a fonte da faixa vermelha (crítico ainda não lido).
///
/// ⚠️ `PayloadBruto` GUARDA A MUDANÇA COMO VEIO: quando o formato da Meta divergir, é aqui que se
/// descobre o que ajustar.</summary>
public class EventoConexao : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long ConexaoId { get; set; }

    public TipoEventoConexao Tipo { get; set; }
    public SeveridadeEvento Severidade { get; set; }

    /// <summary>A frase da lista, em português.</summary>
    public string Titulo { get; set; } = null!;

    public string? Detalhe { get; set; }

    /// <summary>A mudança inteira (`{ field, value }`), como a Meta mandou.</summary>
    public string PayloadBruto { get; set; } = null!;

    /// <summary>Quando alguém clicou "Entendi". Nulo = não lido.</summary>
    public DateTime? LidoEm { get; set; }

    public DateTime CriadoEm { get; set; }
}
