namespace CareIn.Core.Whatsapp;

/// <summary>Como uma mensagem AUTOMÁTICA sai agora pela conexão da conversa: texto livre (Evolution,
/// ou API oficial com a janela de 24h aberta), o template aprovado, ou não sai — e então `Motivo` diz
/// por quê.</summary>
public sealed class SaidaAutomatica
{
    private SaidaAutomatica(ModeloParaEnvio? modelo, long? modeloId, string? texto, string? motivo)
    {
        Modelo = modelo;
        ModeloId = modeloId;
        Texto = texto;
        Motivo = motivo;
    }

    /// <summary>O template, com os valores na ordem. Nulo = não é template.</summary>
    public ModeloParaEnvio? Modelo { get; }
    public long? ModeloId { get; }

    /// <summary>O template JÁ PREENCHIDO — o que fica na conversa e o paciente lê.</summary>
    public string? Texto { get; }

    /// <summary>Por que não sai. Preenchido = descartada.</summary>
    public string? Motivo { get; }

    public bool Descartada => Motivo != null;

    public static readonly SaidaAutomatica TextoLivre = new(null, null, null, null);

    public static SaidaAutomatica PorModelo(ModeloParaEnvio modelo, long modeloId, string texto) =>
        new(modelo, modeloId, texto, null);

    public static SaidaAutomatica NaoSai(string motivo) => new(null, null, null, motivo);
}

/// <summary>Uma automática a decidir: por qual número, para quem, qual template usar se a janela
/// estiver fechada, e os valores das variáveis. `Finalidade` só entra na frase do motivo
/// ("o lembrete", "a confirmação").
///
/// No Nexora a decisão recebia a mensagem e o tipo de automação do CRM; aqui recebe o pedido pronto,
/// porque quem escolhe o template de cada automação clínica é a Fase 3.</summary>
public sealed record PedidoAutomatico(
    long ClinicaId, long ConexaoId, string Telefone, DateTime? UltimaEntradaEm,
    long? ModeloId, string Finalidade, DadosDoModelo Dados);

/// <summary>===================== A DECISÃO DE TODA AUTOMÁTICA =====================
///
/// Lembrete e confirmação saem dias depois de o paciente escrever. Na API oficial isso quase sempre é
/// janela fechada — e texto livre ali a Meta recusa (131047). A decisão fica num lugar só, consultada
/// antes de cada disparo automático: os motores continuam sem saber que existe canal.
///
/// A ordem: oficial fora do plano → não sai; opt-out do paciente (`NumeroListaNegra`) → não sai;
/// janela permite texto livre → texto livre; template aprovado e da mesma WABA → template; senão,
/// não sai.
/// ====================================================================================</summary>
public interface ISaidaDaAutomatica
{
    Task<SaidaAutomatica> DecidirAsync(PedidoAutomatico pedido, CancellationToken ct);
}
