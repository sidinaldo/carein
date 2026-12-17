using CareIn.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using CareIn.Infra.Whatsapp;

namespace CareIn.Infra.CloudApi;

/// <summary>===================== UMA MUDANÇA DA META, ABERTA =====================
///
/// Mensagem recebida vira `MensagemEntrante` e segue pela MESMA `RecepcaoMensagem` da Evolution:
/// a conversa do paciente não sabe de onde a mensagem veio. Status de mensagem nossa (`sent`,
/// `delivered`, `read`, `failed`) vira o `ack`, que só avança.
///
/// RODA SEM CLÍNICA NO CONTEXTO, na rodada da fila: a clínica vem da linha, que a recepção do
/// webhook gravou a partir da conexão — e a conexão é relida aqui com a clínica no `Where`.
///
/// Copiado do Nexora com cirurgia: saíram contato/lead, campanha, NPS e resposta automática; a
/// mídia não é baixada nesta fase (fica o tipo, o nome e a legenda).
/// ===============================================================================</summary>
public class ProcessadorWebhookCloudApi(
    CareInDbContext db,
    TimeProvider relogio,
    ILogger<ProcessadorWebhookCloudApi> log,
    EventosDaConta eventosDaConta,
    IAvisosAoVivo? avisos = null) : IProcessadorWebhookMeta
{
    // Coexistência: os campos do app WhatsApp Business ao lado da Cloud API.
    public const string CampoEcos = "smb_message_echoes";
    public const string CampoHistorico = "history";
    public const string CampoAgenda = "smb_app_state_sync";

    /// <summary>O erro que a Meta manda quando a clínica recusou, no celular, compartilhar o histórico.</summary>
    public const string CodigoHistoricoRecusado = "2593109";

    private RecepcaoMensagem? recepcao;
    private RecepcaoMensagem Recepcao => recepcao ??= new RecepcaoMensagem(db, relogio, log);

    public async Task ProcessarAsync(WebhookMetaRecebido linha, CancellationToken ct)
    {
        var conexao = await db.Conexoes.IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Id == linha.ConexaoId && c.ClinicaId == linha.ClinicaId, ct);
        if (conexao == null) return;

        switch (linha.Campo)
        {
            case "messages":
                break;

            case "message_template_status_update":
                await AtualizarModeloAsync(linha, ct);
                return;

            case EventosDaConta.QualidadeDoNumero:
            case EventosDaConta.QualidadeDoModelo:
            case EventosDaConta.ContaAtualizada:
            case EventosDaConta.RevisaoDaConta:
                await eventosDaConta.ProcessarAsync(linha, conexao, ct);
                return;

            // Só numa conexão em coexistência — em outra, é a Meta mandando o que não foi pedido.
            case CampoEcos:
            case CampoHistorico:
            case CampoAgenda:
                if (!conexao.Coexistencia)
                {
                    log.LogInformation("Mudança {Campo} numa conexão sem coexistência — ignorada.", linha.Campo);
                    return;
                }
                if (linha.Campo == CampoEcos) await EcosAsync(conexao, linha.Payload, ct);
                else if (linha.Campo == CampoHistorico) await HistoricoAsync(conexao, linha, ct);
                else await AgendaAsync(conexao, linha.Payload, ct);
                await Avisar(conexao);
                return;

            // Os outros campos inscritos param aqui, sem erro: erro faria a Meta reenviar e, depois,
            // desinscrever o app.
            default:
                log.LogDebug("Mudança {Campo} da Meta sem tratamento.", linha.Campo);
                return;
        }

        var evento = LeitorEventoCloudApi.Ler(linha.Payload);

        foreach (var mensagem in evento.Mensagens)
            await ReceberAsync(conexao, mensagem, evento.Nomes, ct);

        foreach (var status in evento.Status)
            await AtualizarStatusAsync(conexao, status, ct);
        await Avisar(conexao);
    }

    private Task Avisar(Conexao conexao) => avisos?.ConversasMudaramAsync(conexao.ClinicaId) ?? Task.CompletedTask;

    // ==================================================================== mensagem recebida
    private async Task ReceberAsync(
        Conexao conexao, MensagemCloud m, IReadOnlyDictionary<string, string> nomes, CancellationToken ct)
    {
        // Reação não é mensagem: virar linha acenderia a espera por causa de um 👍.
        if (m.Tipo == "reaction") return;

        var telefone = CanonicalizadorTelefone.Canonicalizar(m.De);
        if (telefone.Length == 0) return;

        nomes.TryGetValue(m.De, out var nome);

        await Recepcao.ReceberAsync(conexao, new MensagemEntrante(
            WaMessageId: m.Id,
            Telefone: telefone,
            WaId: m.De,
            // A Cloud API não ecoa o que NÓS mandamos: toda mensagem daqui é do paciente.
            Entrada: true,
            Quando: QuandoDe(m),
            Texto: m.Texto,
            NomePerfil: nome,
            CitadaWaId: m.CitadaId,
            TipoParaRotulo: m.Tipo,
            PayloadRaw: m.Json,
            Midia: MidiaDe(m)), ct);
    }

    /// <summary>Sem `timestamp` (não deveria acontecer), vale a hora em que chegou.</summary>
    private DateTime QuandoDe(MensagemCloud m) =>
        m.Quando == DateTime.UnixEpoch ? relogio.GetUtcNow().UtcDateTime : m.Quando;

    internal static MidiaAnunciada? MidiaDe(MensagemCloud m)
    {
        if (m.MidiaId == null) return null;
        var tipo = m.Tipo switch
        {
            "image" or "sticker" => TipoMidia.Imagem,
            "audio" => TipoMidia.Audio,
            "video" => TipoMidia.Video,
            _ => TipoMidia.Documento
        };
        return new MidiaAnunciada(tipo, null, m.NomeArquivo);
    }

    // ==================================================================== coexistência
    /// <summary>`smb_message_echoes`: o que a clínica mandou pelo app do celular. Vira mensagem de
    /// SAÍDA, como o `fromMe` da Evolution: apaga a espera e aparece na conversa.</summary>
    private async Task EcosAsync(Conexao conexao, string payload, CancellationToken ct)
    {
        foreach (var eco in LeitorEventoCloudApi.LerEcos(payload))
        {
            var m = eco.Mensagem;
            if (m.Tipo == "reaction") continue;

            var telefone = CanonicalizadorTelefone.Canonicalizar(eco.Para);
            if (telefone.Length == 0) continue;

            await Recepcao.ReceberAsync(conexao, new MensagemEntrante(
                WaMessageId: m.Id, Telefone: telefone, WaId: eco.Para, Entrada: false, Quando: QuandoDe(m),
                Texto: m.Texto, NomePerfil: null, CitadaWaId: m.CitadaId, TipoParaRotulo: m.Tipo,
                PayloadRaw: m.Json, Midia: MidiaDe(m)), ct);
        }
    }

    /// <summary>`history`: as conversas do app, aos pedaços, em MODO HISTÓRICO — só a gravação, sem
    /// espera nem não lidas. Repetir um pedaço não duplica nada: a mensagem é única pelo id da Meta.</summary>
    private async Task HistoricoAsync(Conexao conexao, WebhookMetaRecebido linha, CancellationToken ct)
    {
        foreach (var pedaco in LeitorEventoCloudApi.LerHistorico(linha.Payload))
        {
            foreach (var erro in pedaco.Erros)
                await ErroDoHistoricoAsync(conexao, linha, erro, ct);

            foreach (var conversa in pedaco.Conversas)
            {
                foreach (var m in conversa.Mensagens.OrderBy(x => x.Quando).ThenBy(x => x.Id))
                {
                    if (m.Tipo == "reaction") continue;
                    // Sem a data, a mensagem antiga entraria como a mais nova da conversa.
                    if (m.Quando == DateTime.UnixEpoch) continue;

                    var saida = Coexistencia.SaidaDaClinica(m.De, conexao.Numero);
                    var paciente = CanonicalizadorTelefone.Canonicalizar(conversa.Cliente);
                    if (paciente.Length == 0 && !saida) paciente = CanonicalizadorTelefone.Canonicalizar(m.De);
                    if (paciente.Length == 0) continue;

                    await Recepcao.ReceberAsync(conexao, new MensagemEntrante(
                        WaMessageId: m.Id, Telefone: paciente, WaId: conversa.Cliente, Entrada: !saida,
                        Quando: m.Quando, Texto: Coexistencia.TextoDoHistorico(m.Tipo, m.Texto, m.MidiaId != null),
                        NomePerfil: null, CitadaWaId: m.CitadaId, TipoParaRotulo: m.Tipo, PayloadRaw: m.Json,
                        Midia: null, Historico: true), ct);
                }
            }

            if (pedaco.Progresso != null)
                await AvancarProgressoAsync(conexao, linha, (short)Math.Clamp(pedaco.Progresso.Value, 0, 100), ct);
        }
    }

    /// <summary>O progresso do histórico só avança. No primeiro 100%, um evento na conexão.</summary>
    private async Task AvancarProgressoAsync(Conexao conexao, WebhookMetaRecebido linha, short progresso, CancellationToken ct)
    {
        var mudou = await db.Conexoes.IgnoreQueryFilters()
            .Where(c => c.Id == conexao.Id && c.ClinicaId == conexao.ClinicaId
                     && (c.HistoricoProgresso == null || c.HistoricoProgresso < progresso))
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.HistoricoProgresso, progresso), ct);
        if (mudou == 0 || progresso < 100) return;

        db.EventosConexao.Add(new EventoConexao
        {
            ClinicaId = conexao.ClinicaId,
            ConexaoId = conexao.Id,
            Tipo = TipoEventoConexao.Coexistencia,
            Severidade = SeveridadeEvento.Info,
            Titulo = "O histórico do app WhatsApp Business foi importado",
            PayloadBruto = "{}",
            CriadoEm = relogio.GetUtcNow().UtcDateTime
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>O histórico que não veio vira evento na conexão — uma vez por motivo —, e não erro: a
    /// Meta reenviaria a entrega e, depois, desinscreveria o app.</summary>
    private async Task ErroDoHistoricoAsync(Conexao conexao, WebhookMetaRecebido linha, ErroDoHistorico erro, CancellationToken ct)
    {
        string titulo;
        string detalhe;
        if (erro.Codigo == CodigoHistoricoRecusado)
        {
            titulo = "O histórico do app foi recusado no celular";
            detalhe = "A clínica não autorizou, no app WhatsApp Business, compartilhar as conversas antigas. "
                    + "As conversas novas chegam normalmente.";
        }
        else
        {
            titulo = "A Meta não entregou o histórico do app";
            detalhe = string.IsNullOrWhiteSpace(erro.Titulo)
                ? "As conversas novas chegam normalmente."
                : $"{erro.Titulo.Trim()} As conversas novas chegam normalmente.";
        }

        var jaTem = await db.EventosConexao.IgnoreQueryFilters()
            .AnyAsync(e => e.ConexaoId == conexao.Id && e.ClinicaId == conexao.ClinicaId && e.Titulo == titulo, ct);
        if (jaTem) return;

        db.EventosConexao.Add(new EventoConexao
        {
            ClinicaId = conexao.ClinicaId,
            ConexaoId = conexao.Id,
            Tipo = TipoEventoConexao.Coexistencia,
            Severidade = SeveridadeEvento.Atencao,
            Titulo = titulo,
            Detalhe = detalhe,
            PayloadBruto = linha.Payload,
            CriadoEm = relogio.GetUtcNow().UtcDateTime
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>`smb_app_state_sync`: a agenda do app. Só dá NOME a conversa que já existe e ainda não
    /// tem nome. Não cria conversa (a agenda não é paciente) e não apaga nada.</summary>
    private async Task AgendaAsync(Conexao conexao, string payload, CancellationToken ct)
    {
        foreach (var item in LeitorEventoCloudApi.LerAgenda(payload))
        {
            if (item.Remover || string.IsNullOrWhiteSpace(item.Nome)) continue;

            var chave = CanonicalizadorTelefone.Chave(item.Telefone);
            var nome = item.Nome.Trim();
            if (nome.Length > 120) nome = nome[..120];

            await db.Conversas.IgnoreQueryFilters()
                .Where(c => c.ClinicaId == conexao.ClinicaId && c.ConexaoId == conexao.Id
                         && c.TelefoneChave == chave && c.NomePerfil == null)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.NomePerfil, nome), ct);
        }
    }

    // ==================================================================== revisão de template
    /// <summary>A Meta decidiu sobre um template. Achado pelo id dela DENTRO DA CLÍNICA da conexão.</summary>
    private async Task AtualizarModeloAsync(WebhookMetaRecebido linha, CancellationToken ct)
    {
        var evento = LeitorEventoCloudApi.LerEventoDeModelo(linha.Payload);
        if (evento == null) return;

        var modelo = await db.ModelosMensagem.IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.ClinicaId == linha.ClinicaId && m.IdMeta == evento.IdMeta, ct);
        if (modelo == null)
        {
            log.LogInformation("Revisão de um template da Meta que não é do CareIn — ignorada.");
            return;
        }

        if (RevisaoModelo.Aplicar(modelo, evento.Evento, evento.Motivo))
            await db.SaveChangesAsync(ct);
    }

    // ==================================================================== status
    private async Task AtualizarStatusAsync(Conexao conexao, StatusCloud s, CancellationToken ct)
    {
        short ack;
        if (s.Status == "sent") ack = 2;
        else if (s.Status == "delivered") ack = 3;
        else if (s.Status == "read") ack = 4;
        else if (s.Status == "failed") ack = 0;
        else return;

        await Recepcao.AvancarStatusAsync(conexao, s.Id, ack, ack == 0 ? MotivoDaFalha(s.Erro) : null, ct);
    }

    private static int? CodigoDoErro(string? erro)
    {
        var primeiro = erro?.Split(' ', 2)[0];
        return int.TryParse(primeiro, out var codigo) ? codigo : null;
    }

    /// <summary>O `failed` em português: o código conhecido vira a mesma frase do envio.</summary>
    internal static string MotivoDaFalha(string? erro)
    {
        var codigo = CodigoDoErro(erro);
        if (ClienteCloudApi.PorCodigo(codigo) is { } conhecido) return conhecido;
        if (codigo != null) return $"A Meta não entregou esta mensagem (código {codigo}).";
        return "A Meta não entregou esta mensagem.";
    }
}
