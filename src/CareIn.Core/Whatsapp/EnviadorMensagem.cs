using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using Microsoft.Extensions.Logging;

namespace CareIn.Core.Whatsapp;

public enum ResultadoEnvio
{
    Enviada,
    /// <summary>O WhatsApp recusou, ou nem deu para conectar: é certo que não saiu.</summary>
    Falhou,
    /// <summary>Pode ter chegado (a resposta não voltou a tempo). Não se reenvia sozinho.</summary>
    Incerta,
    /// <summary>Automática que NÃO SAI de propósito (opt-out, oficial fora do plano, janela fechada
    /// sem template). A linha fica, com o motivo; nada foi ao WhatsApp.</summary>
    Descartada
}

public sealed record EnvioFeito(long MensagemId, ResultadoEnvio Resultado, string? Erro)
{
    public bool Saiu => Resultado == ResultadoEnvio.Enviada;
}

/// <summary>A linha de saída a gravar ANTES de chamar o WhatsApp.</summary>
public sealed record NovaSaida(
    long ClinicaId, long ConversaId, long ConexaoId, string InstanceName,
    OrigemMensagem Origem, long? EnviadaPor, string Texto, long? ModeloId = null, AnexoDaSaida? Anexo = null);

/// <summary>O anexo que a recepção manda, JÁ GUARDADO no armazenamento privado da clínica (`Chave`):
/// a linha da mensagem e a do arquivo nascem juntas, com a mesma retenção do que chega.</summary>
public sealed record AnexoDaSaida(
    TipoMidia Tipo, string Mime, string NomeArquivo, long TamanhoBytes, string Sha256, string Chave, DateTime ExpiraEm);

/// <summary>O banco do envio: interface no Core, EF/SQL na Infra (`DadosEnvio`).</summary>
public interface IDadosEnvio
{
    /// <summary>Grava a linha de saída e põe a conversa em dia (prévia, hora, espera atendida).</summary>
    Task<long> GravarAsync(NovaSaida saida, CancellationToken ct);
    /// <summary>O envio COMEÇOU, antes de chamar o WhatsApp.</summary>
    Task IniciarAsync(long mensagemId, CancellationToken ct);
    /// <summary>Saiu: guarda o id do WhatsApp. Se o eco do webhook chegou antes e virou linha própria,
    /// ela é recolhida aqui — a mensagem é uma só.</summary>
    Task ConfirmarAsync(long mensagemId, string waMessageId, CancellationToken ct);
    /// <summary>A linha FICA, com o erro, e conta a tentativa.</summary>
    Task RegistrarFalhaAsync(long mensagemId, string erro, CancellationToken ct);
    Task DescartarAsync(long mensagemId, string motivo, CancellationToken ct);
}

/// <summary>===================== O DONO ÚNICO DO PROTOCOLO DE ENVIO =====================
///
/// Extraído do `EnviadorMensagem` do Nexora, sem funil, follow-up comercial, NPS e campanha.
///
///   GRAVA no banco  →  marca o INÍCIO  →  SÓ ENTÃO chama o WhatsApp  →  confirma (ou a falha).
///
/// Disparar antes de gravar deixaria uma mensagem entregue ao paciente sem registro nenhum — o único
/// erro deste desenho que não tem conserto depois. Na falha, a linha FICA com o erro: a recepção vê
/// que não chegou. Nada aqui reenvia sozinho; o reenvio automático com outbox é da Fase 3.
///
/// Quem manda mensagem passa por aqui: a resposta da recepção (texto ou template) e a automática,
/// que antes pergunta ao `ISaidaDaAutomatica` (opt-out, oficial fora do plano, janela de 24h,
/// template aprovado). O canal fica atrás do `IClienteWhatsApp` (o roteador).
/// ==========================================================================</summary>
public class EnviadorMensagem(
    IDadosEnvio dados, IClienteWhatsApp whatsapp, ISaidaDaAutomatica saidaAutomatica, ILogger<EnviadorMensagem> log)
{
    /// <summary>Texto livre. Quem chama já conferiu a janela (a resposta da recepção) — e o roteador
    /// barra o oficial fora do plano de qualquer jeito.</summary>
    public async Task<EnvioFeito> EnviarTextoAsync(NovaSaida saida, string telefone, CancellationToken ct)
    {
        var id = await dados.GravarAsync(saida, ct);
        return await DispararAsync(id, saida, c => whatsapp.EnviarTextoAsync(saida.InstanceName, telefone, saida.Texto, c), ct);
    }

    /// <summary>Template aprovado. `saida.Texto` é o template JÁ PREENCHIDO — o que o paciente lê.</summary>
    public async Task<EnvioFeito> EnviarModeloAsync(
        NovaSaida saida, string telefone, ModeloParaEnvio modelo, CancellationToken ct)
    {
        var id = await dados.GravarAsync(saida, ct);
        return await DispararAsync(id, saida, c => whatsapp.EnviarModeloAsync(saida.InstanceName, telefone, modelo, c), ct);
    }

    /// <summary>Anexo (foto, PDF, áudio) da recepção. `saida.Anexo` já está no armazenamento privado;
    /// `saida.Texto` é a legenda (pode ser vazia). Quem chama já conferiu a janela e o tipo.</summary>
    public async Task<EnvioFeito> EnviarAnexoAsync(
        NovaSaida saida, string telefone, byte[] conteudo, string mediatype, CancellationToken ct)
    {
        var a = saida.Anexo ?? throw new ArgumentException("Envio de anexo sem o anexo.", nameof(saida));
        var id = await dados.GravarAsync(saida, ct);
        var legenda = string.IsNullOrWhiteSpace(saida.Texto) ? null : saida.Texto;
        return await DispararAsync(id, saida, c => whatsapp.EnviarMidiaAsync(saida.InstanceName, telefone,
            Convert.ToBase64String(conteudo), mediatype, a.Mime, a.NomeArquivo, legenda, c), ct);
    }

    /// <summary>===================== A AUTOMÁTICA =====================
    /// Decide antes de gravar: sai como texto livre, como template, ou não sai. A que não sai também
    /// GRAVA a linha (descartada, com o motivo): a conversa mostra por que o paciente não recebeu.
    /// Opt-out do paciente (`NumeroListaNegra`) é uma das recusas — vale só aqui, na automática.
    /// =================================================================</summary>
    public async Task<EnvioFeito> EnviarAutomaticaAsync(
        PedidoAutomatico pedido, long conversaId, string instanceName, string textoLivre, CancellationToken ct)
    {
        var decisao = await saidaAutomatica.DecidirAsync(pedido, ct);
        var saida = new NovaSaida(pedido.ClinicaId, conversaId, pedido.ConexaoId, instanceName,
            OrigemMensagem.Automatica, null, decisao.Texto ?? textoLivre, decisao.ModeloId);

        var id = await dados.GravarAsync(saida, ct);
        if (decisao.Descartada)
        {
            using (Escopo(id, saida))
                log.LogInformation(EventoEnvio, "Envio {Resultado}: automática {Finalidade} não sai ({Motivo}).",
                    "descartada", pedido.Finalidade, decisao.Motivo);
            await dados.DescartarAsync(id, decisao.Motivo!, ct);
            return new EnvioFeito(id, ResultadoEnvio.Descartada, decisao.Motivo);
        }

        return decisao.Modelo is { } modelo
            ? await DispararAsync(id, saida, c => whatsapp.EnviarModeloAsync(instanceName, pedido.Telefone, modelo, c), ct)
            : await DispararAsync(id, saida, c => whatsapp.EnviarTextoAsync(instanceName, pedido.Telefone, saida.Texto, c), ct);
    }

    public const string MotivoIncerto =
        "Não deu para confirmar se esta mensagem chegou: a conexão caiu no meio do envio. " +
        "Ela não foi enviada de novo para o paciente não receber duas vezes.";

    /// <summary>O evento do log estruturado de envio (bloco 6): uma linha por mensagem que sai, ou
    /// que não sai, com clínica, conexão, conversa e mensagem como CAMPOS. Nunca o texto nem o
    /// telefone do paciente — quem precisa do conteúdo olha a conversa, com login e trilha.</summary>
    public static readonly EventId EventoEnvio = new(4100, "whatsapp.envio");

    private IDisposable? Escopo(long id, NovaSaida saida) => log.BeginScope(new Dictionary<string, object>
    {
        ["ClinicaId"] = saida.ClinicaId,
        ["ConexaoId"] = saida.ConexaoId,
        ["ConversaId"] = saida.ConversaId,
        ["MensagemId"] = id,
        ["Origem"] = saida.Origem.ToString()
    });

    private async Task<EnvioFeito> DispararAsync(
        long id, NovaSaida saida, Func<CancellationToken, Task<string>> postar, CancellationToken ct)
    {
        using var _ = Escopo(id, saida);
        await dados.IniciarAsync(id, ct);

        string waId;
        try
        {
            waId = await postar(ct);
        }
        catch (IntegracaoWhatsAppException ex)
        {
            // A falha fica gravada mesmo se a requisição de quem pediu foi cancelada.
            var erro = ex.Incerto ? MotivoIncerto : ex.Message;
            log.LogWarning(EventoEnvio, "Envio {Resultado}: {Erro}", ex.Incerto ? "incerta" : "falhou", ex.Message);
            await dados.RegistrarFalhaAsync(id, erro, CancellationToken.None);
            return new EnvioFeito(id, ex.Incerto ? ResultadoEnvio.Incerta : ResultadoEnvio.Falhou, erro);
        }

        // Saiu. Se gravar a confirmação falhar, a linha continua com o início marcado e sem erro:
        // "pode ter chegado", e nada a reenvia.
        await dados.ConfirmarAsync(id, waId, CancellationToken.None);
        log.LogInformation(EventoEnvio, "Envio {Resultado}.", "enviada");
        return new EnvioFeito(id, ResultadoEnvio.Enviada, null);
    }
}
