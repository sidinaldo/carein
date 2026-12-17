using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using CareIn.Infra.Servicos;

namespace CareIn.Infra.Whatsapp;

/// <summary>O anexo que a mensagem anunciou. Nesta fase o arquivo não é baixado: ficam o tipo, o
/// mime e o nome, e a legenda vai no texto.</summary>
public sealed record MidiaAnunciada(TipoMidia Tipo, string? Mime, string? Nome);

/// <summary>===================== A MENSAGEM QUE CHEGOU, SEM SOTAQUE DE PROVEDOR =====================
///
/// O que a `RecepcaoMensagem` precisa saber de uma mensagem, venha ela da Evolution ou da Cloud API.
/// Cada processador traduz o próprio payload para isto; daqui para frente ninguém sabe de onde veio.
///
/// `Texto` já é o texto LEGÍVEL (o provedor resolve template, botão, localização antes).
/// `TipoParaRotulo` só aparece quando não há texto nem anexo. `WaId` é o número exato da Cloud API;
/// nulo na Evolution. `Historico` = veio do histórico do app WhatsApp Business (coexistência).
/// ==============================================================================================</summary>
public sealed record MensagemEntrante(
    string WaMessageId,
    string Telefone,
    string? WaId,
    bool Entrada,
    DateTime Quando,
    string? Texto,
    string? NomePerfil,
    string? CitadaWaId,
    string TipoParaRotulo,
    string PayloadRaw,
    MidiaAnunciada? Midia,
    bool Historico = false);

/// <summary>===================== O CAMINHO DE TODA MENSAGEM RECEBIDA =====================
///
/// Copiado do Nexora com a cirurgia da Fase 1: lá a mensagem achava (ou criava) um CONTATO de CRM,
/// abria lead, rodava triagem, NPS, resposta automática e webhooks de saída. Aqui a mensagem vira
/// CONVERSA DO PACIENTE — achada pelo número da clínica (conexão) e pela chave do telefone do
/// paciente — e fica visível para a recepção. Confirmar/cancelar consulta é Fase 3.
///
/// ⚠️ RODA SEM CLÍNICA NO CONTEXTO (webhook, fila). A clínica é a DA CONEXÃO, explícita em toda
/// consulta (`IgnoreQueryFilters()` + `Where` por clínica) e em toda linha gravada.
///
/// ⚠️ IDEMPOTENTE: a mensagem entra com `ON CONFLICT DO NOTHING` contra `uq_mensagens_wa_id`, e a
/// conversa só muda quando a linha é nova. O mesmo webhook duas vezes = uma mensagem, um efeito.
/// ==============================================================================</summary>
public class RecepcaoMensagem(CareInDbContext db, TimeProvider relogio, ILogger log)
{
    private const string PontoDaRecepcao = "recepcao_mensagem";

    public static readonly EventId EventoRecebimento = new(4200, "whatsapp.recebimento");

    /// <summary>Devolve o id da mensagem gravada, ou nulo quando ela já existia (reentrega).
    ///
    /// DUAS PRIMEIRAS MENSAGENS AO MESMO TEMPO (BUG do Nexora): o álbum de 3 fotos chega em três
    /// webhooks juntos, os três não acham a conversa e tentam criá-la. O índice barra o segundo e o
    /// terceiro; aqui a corrida tenta de novo, uma vez, e então acha a conversa que o outro gravou.</summary>
    public async Task<long?> ReceberAsync(Conexao conexao, MensagemEntrante m, CancellationToken ct)
    {
        var externa = db.Database.CurrentTransaction;
        if (externa is not null) await externa.CreateSavepointAsync(PontoDaRecepcao, ct);

        try
        {
            return await ReceberUmaVezAsync(conexao, m, ct);
        }
        catch (Exception ex) when (EhCorrida(ex))
        {
            if (externa is not null) await externa.RollbackToSavepointAsync(PontoDaRecepcao, ct);
            db.ChangeTracker.Clear();

            log.LogInformation("Mensagem {Id}: outra entrega gravou a mesma conversa ao mesmo tempo. Recebendo de novo.",
                m.WaMessageId);
            return await ReceberUmaVezAsync(conexao, m, ct);
        }
    }

    private static bool EhCorrida(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
            if (e is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) return true;
        return false;
    }

    private async Task<long?> ReceberUmaVezAsync(Conexao conexao, MensagemEntrante m, CancellationToken ct)
    {
        // Conversa, mensagem e a atualização da conversa caem juntas: a mensagem gravada sem a
        // espera acesa faria a recepção não ver o paciente esperando, sem erro nenhum.
        var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var conversa = await ObterOuCriarConversaAsync(conexao, m, ct);

            var texto = m.Texto;
            if (string.IsNullOrWhiteSpace(texto) && m.Midia is null)
            {
                texto = $"[mensagem não suportada: {m.TipoParaRotulo}]";
                log.LogInformation("Mensagem {Id} do tipo {Tipo} sem texto legível.", m.WaMessageId, m.TipoParaRotulo);
            }

            var id = await InserirMensagemAsync(conexao, conversa, m, texto, ct);
            if (id is null)
            {
                // Reentrega do mesmo webhook, ou o eco de um envio já gravado: nada muda.
                log.LogDebug("Mensagem {Id} já recebida — sem efeito.", m.WaMessageId);
                if (tx is not null) await tx.CommitAsync(ct);
                return null;
            }

            await AtualizarConversaAsync(conversa, m, texto, ct);

            // A resposta a um lembrete (Fase 3, bloco 3) entra na fila na MESMA transação: o webhook
            // não decide nada, só garante que a rodada vai olhar. Só quando há o que responder.
            if (m.Entrada && !m.Historico && !string.IsNullOrWhiteSpace(m.Texto)
                && await EsperaRespostaAsync(conexao.ClinicaId, conversa.Id, ct))
            {
                db.RespostasPaciente.Add(new RespostaPaciente
                {
                    ClinicaId = conexao.ClinicaId, MensagemId = id.Value, ConversaId = conversa.Id,
                    CriadoEm = relogio.GetUtcNow().UtcDateTime
                });
                await db.SaveChangesAsync(ct);
            }

            // O anexo entra na fila do `BaixadorMidias` (decisão do Muse: download assíncrono, fora do
            // webhook). O do histórico de antes do CareIn não: são meses de arquivos que a clínica não
            // pediu para guardar.
            if (m.Midia is not null && !m.Historico)
            {
                db.Midias.Add(new ArquivoMidia
                {
                    ClinicaId = conexao.ClinicaId,
                    MensagemId = id.Value,
                    Estado = EstadoMidia.Pendente,
                    CriadoEm = relogio.GetUtcNow().UtcDateTime
                });
                await db.SaveChangesAsync(ct);
            }

            if (tx is not null) await tx.CommitAsync(ct);

            // Log estruturado de recebimento (bloco 6): ids como campos, nunca texto nem telefone.
            log.LogInformation(EventoRecebimento,
                "Mensagem {Direcao} gravada: clínica {ClinicaId}, conexão {ConexaoId}, conversa {ConversaId}, mensagem {MensagemId}, anexo {Anexo}, histórico {Historico}.",
                m.Entrada ? "recebida" : "eco", conexao.ClinicaId, conexao.Id, conversa.Id, id.Value,
                m.Midia?.Tipo.ToString() ?? "nenhum", m.Historico);
            return id;
        }
        finally
        {
            if (tx is not null) await tx.DisposeAsync();
        }
    }

    /// <summary>A conversa tem um lembrete ENVIADO de consulta que ainda vai acontecer e segue de pé,
    /// ou uma oferta da lista de espera (em aberto, ou vencida há menos de 24h).</summary>
    private async Task<bool> EsperaRespostaAsync(long clinicaId, long conversaId, CancellationToken ct)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;
        var escutaDesde = agora - ServicoListaEspera.EscutaDepoisDoPrazo;
        if (await db.OfertasVaga.IgnoreQueryFilters().AnyAsync(o => o.ClinicaId == clinicaId && o.ConversaId == conversaId
                && o.MensagemId != null
                && (o.Estado == EstadoOferta.Ofertada || (o.Estado == EstadoOferta.Expirada && o.PrazoAte > escutaDesde)), ct))
            return true;
        return await db.Lembretes.IgnoreQueryFilters().AnyAsync(l => l.ClinicaId == clinicaId && l.Estado == EstadoLembrete.Enviado
            && db.Mensagens.IgnoreQueryFilters().Any(x => x.Id == l.MensagemId && x.ClinicaId == clinicaId && x.ConversaId == conversaId)
            && db.Consultas.IgnoreQueryFilters().Any(c => c.Id == l.ConsultaId && c.ClinicaId == clinicaId && c.Inicio > agora
                && (c.Estado == EstadoConsulta.Agendada || c.Estado == EstadoConsulta.Confirmada)), ct);
    }

    /// <summary>Pela chave do telefone, DENTRO da conexão e da clínica dela. Os dados de exibição (nome
    /// do perfil, `wa_id`) só são gravados quando chegam, e nunca apagam o que já havia.</summary>
    private async Task<Conversa> ObterOuCriarConversaAsync(Conexao conexao, MensagemEntrante m, CancellationToken ct)
    {
        var chave = CanonicalizadorTelefone.Chave(m.Telefone);

        var conversa = await db.Conversas.IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.ClinicaId == conexao.ClinicaId && c.ConexaoId == conexao.Id
                                   && c.TelefoneChave == chave, ct);

        var nome = m.Entrada && !string.IsNullOrWhiteSpace(m.NomePerfil) ? Cortar(m.NomePerfil.Trim(), 120) : null;

        if (conversa is null)
        {
            conversa = new Conversa
            {
                // A clínica EXPLÍCITA, a da conexão: o contexto vale 0 aqui.
                ClinicaId = conexao.ClinicaId,
                ConexaoId = conexao.Id,
                TelefoneChave = chave,
                Telefone = m.Telefone,
                WaId = m.WaId,
                NomePerfil = nome,
                // O ponto de partida: a primeira mensagem é "a mais recente" (>=) da conversa nova.
                UltimaMensagemEm = m.Quando,
                CriadoEm = relogio.GetUtcNow().UtcDateTime
            };
            db.Conversas.Add(conversa);
            await db.SaveChangesAsync(ct);
            return conversa;
        }

        var mudou = false;
        if (m.WaId is not null && conversa.WaId != m.WaId) { conversa.WaId = m.WaId; mudou = true; }
        if (nome is not null && !m.Historico && conversa.NomePerfil != nome) { conversa.NomePerfil = nome; mudou = true; }
        if (mudou) await db.SaveChangesAsync(ct);
        return conversa;
    }

    /// <summary>INSERT ... ON CONFLICT DO NOTHING contra `uq_mensagens_wa_id`. Nulo = já existia.
    /// SQL cru de propósito: o EF não expressa ON CONFLICT, e capturar a exceção envenenaria o
    /// ChangeTracker numa operação que barra de propósito.</summary>
    private async Task<long?> InserirMensagemAsync(
        Conexao conexao, Conversa conversa, MensagemEntrante m, string? texto, CancellationToken ct)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;
        var midia = m.Midia;

        var ids = await db.Database.SqlQueryRaw<long>("""
            INSERT INTO mensagens (
                clinica_id, conversa_id, conexao_id, instance_name, direcao, wa_message_id, texto,
                tipo_midia, midia_mime, midia_nome, citada_wa_id, historico, payload_raw,
                criado_em, gravada_em)
            VALUES (
                {0}, {1}, {2}, {3}, {4}, {5}, {6},
                {7}, {8}, {9}, {10}, {11}, CAST({12} AS jsonb),
                {13}, {14})
            ON CONFLICT (instance_name, wa_message_id) WHERE wa_message_id IS NOT NULL DO NOTHING
            RETURNING id AS "Value"
            """,
            conexao.ClinicaId, conversa.Id, conexao.Id, conexao.InstanceName,
            TextosWhatsapp.Direcao.Texto(m.Entrada ? DirecaoMensagem.Entrada : DirecaoMensagem.Saida),
            m.WaMessageId,
            Nulavel(texto),
            TextosWhatsapp.TipoMidia.Texto(midia?.Tipo ?? TipoMidia.Nenhum),
            Nulavel(midia?.Mime is { } mime ? Cortar(mime, 120) : null),
            Nulavel(midia?.Nome is { } nomeArq ? Cortar(nomeArq, 255) : null),
            Nulavel(m.CitadaWaId),
            m.Historico,
            m.PayloadRaw,
            m.Quando,
            agora).ToListAsync(ct);

        return ids.Count > 0 ? ids[0] : null;
    }

    private static object Nulavel(string? valor) => (object?)valor ?? DBNull.Value;

    /// <summary>===== A CONVERSA, NUM COMANDO SÓ, SOBRE A LINHA DE AGORA =====
    ///
    /// As regras do Nexora, sem a parte do CRM (resolvida/aberta, responsável):
    ///   • "mais recente" = `quando >= ultima_mensagem_em`. Só ela anda com a prévia e a direção.
    ///   • "respondida depois" = não é a mais recente E a última é da clínica: a entrada atrasada não
    ///     reacende espera nem soma não lida.
    ///   • ENTRADA acende a espera no MENOR instante; SAÍDA zera só quando é a última palavra.
    ///   • `ultima_entrada_em` (a janela de 24h) só anda para frente.
    ///   • O histórico do app anda com a prévia e a ordem, e não mexe em espera nem não lidas.
    /// No SET do Postgres toda coluna citada é o valor de ANTES: a ordem dos `SetProperty` não importa.
    /// Duas gravações ao mesmo tempo não se apagam: o UPDATE trava a linha até o commit.</summary>
    private async Task AtualizarConversaAsync(Conversa conversa, MensagemEntrante m, string? texto, CancellationToken ct)
    {
        var quando = m.Quando;
        var direcao = m.Entrada ? DirecaoMensagem.Entrada : DirecaoMensagem.Saida;
        var previa = Previa(texto, m.Midia);
        var acendeEspera = m.Entrada && !m.Historico;
        var zeraEspera = !m.Entrada && !m.Historico;
        var entrada = m.Entrada;

        await db.Conversas.IgnoreQueryFilters()
            .Where(c => c.Id == conversa.Id && c.ClinicaId == conversa.ClinicaId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.AguardandoDesde, c =>
                    acendeEspera && !(quando < c.UltimaMensagemEm && c.UltimaMensagemDirecao == DirecaoMensagem.Saida)
                        ? (c.AguardandoDesde != null && c.AguardandoDesde < quando ? c.AguardandoDesde : quando)
                        : (zeraEspera && quando >= c.UltimaMensagemEm ? null : c.AguardandoDesde))
                .SetProperty(c => c.NaoLidas, c =>
                    acendeEspera && !(quando < c.UltimaMensagemEm && c.UltimaMensagemDirecao == DirecaoMensagem.Saida)
                        ? c.NaoLidas + 1
                        : (zeraEspera && quando >= c.UltimaMensagemEm ? 0 : c.NaoLidas))
                .SetProperty(c => c.UltimaEntradaEm, c =>
                    entrada && (c.UltimaEntradaEm == null || c.UltimaEntradaEm < quando) ? quando : c.UltimaEntradaEm)
                .SetProperty(c => c.UltimaMensagemDirecao, c =>
                    quando >= c.UltimaMensagemEm ? direcao : c.UltimaMensagemDirecao)
                .SetProperty(c => c.UltimaMensagemPrevia, c =>
                    quando >= c.UltimaMensagemEm ? previa : c.UltimaMensagemPrevia)
                .SetProperty(c => c.UltimaMensagemEm, c =>
                    quando >= c.UltimaMensagemEm ? quando : c.UltimaMensagemEm), ct);
    }

    /// <summary>A prévia da lista: o texto, cortado sem partir emoji, ou o tipo do anexo.</summary>
    internal static string? Previa(string? texto, MidiaAnunciada? midia)
    {
        if (!string.IsNullOrWhiteSpace(texto)) return CortarGrafemas(texto.Trim(), 200);
        return midia?.Tipo switch
        {
            TipoMidia.Imagem => "📷 Imagem",
            TipoMidia.Audio => "🎤 Áudio",
            TipoMidia.Video => "🎥 Vídeo",
            TipoMidia.Documento => "📄 Documento",
            _ => null
        };
    }

    /// <summary>Corte por cluster de grafema: cortar por unidade de código partia emoji ao meio.</summary>
    internal static string CortarGrafemas(string texto, int maximo)
    {
        if (texto.Length <= maximo) return texto;
        var e = System.Globalization.StringInfo.GetTextElementEnumerator(texto);
        var fim = 0;
        while (e.MoveNext())
        {
            var proximo = e.ElementIndex + ((string)e.Current).Length;
            if (proximo > maximo - 1) break;
            fim = proximo;
        }
        return texto[..fim] + "…";
    }

    private static string Cortar(string valor, int maximo) => valor.Length <= maximo ? valor : valor[..maximo];

    // ==================================================================== status, edição, LID
    /// <summary>O status (ack) que SÓ AVANÇA, dentro da clínica e da conexão. `failed` (0) depois de
    /// "servidor" também entra: a Meta dizendo que não entregou precisa aparecer; depois de
    /// "entregue" não volta atrás. Devolve se mudou alguma linha.</summary>
    public async Task<bool> AvancarStatusAsync(
        Conexao conexao, string waMessageId, short ack, string? erro, CancellationToken ct)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;
        var linhas = db.Mensagens.IgnoreQueryFilters()
            .Where(x => x.ClinicaId == conexao.ClinicaId && x.ConexaoId == conexao.Id && x.WaMessageId == waMessageId);

        int afetadas;
        if (ack == 0)
            afetadas = await linhas.Where(x => x.Ack == null || x.Ack < 3)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Ack, (short?)0).SetProperty(x => x.AckEm, agora)
                    .SetProperty(x => x.Erro, erro), ct);
        else
            afetadas = await linhas.Where(x => x.Ack == null || x.Ack < ack)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Ack, (short?)ack).SetProperty(x => x.AckEm, agora), ct);

        return afetadas > 0;
    }
}
