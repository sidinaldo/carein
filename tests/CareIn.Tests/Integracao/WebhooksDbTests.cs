using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Whatsapp;
using CareIn.Infra.CloudApi;
using CareIn.Infra.Evolution;
using CareIn.Infra.Persistencia;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareIn.Tests.Integracao;

/// <summary>===================== OS WEBHOOKS DOS DOIS CANAIS (bloco 3) =====================
///
/// Contra o Postgres de verdade, com o contexto SEM clínica (0) — como no webhook. Os casos do plano:
/// webhook repetido não duplica, a clínica sai da conexão e a outra não enxerga nada (nem por id),
/// variações do telefone caem na mesma conversa, status só avança.
/// ======================================================================================</summary>
[Collection("banco")]
public sealed class WebhooksDbTests
{
    private const string Paciente = "5584988887777";
    private const string JidPaciente = Paciente + "@s.whatsapp.net";
    private const string SegredoApp = "segredo-do-app-de-teste";
    private static readonly TimeProvider Relogio = TimeProvider.System;

    private sealed record Cenario(long ClinicaId, Conexao Qr, Conexao Oficial);

    private static async Task<Cenario> CenarioAsync(string marca, bool coexistencia = false)
    {
        var clinica = await Semente.ClinicaAsync(marca);
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());

        var qr = new Conexao
        {
            ClinicaId = clinica.Id, Nome = "Recepção", Canal = CanalWhatsapp.Evolution,
            InstanceName = $"carein-{Guid.NewGuid():N}", Status = StatusConexao.Conectado, Numero = "5584911112222"
        };
        var oficial = new Conexao
        {
            ClinicaId = clinica.Id, Nome = "Oficial", Canal = CanalWhatsapp.CloudApi,
            InstanceName = $"cloud-{Guid.NewGuid():N}", PhoneNumberId = Guid.NewGuid().ToString("N"),
            WabaId = "waba-" + Guid.NewGuid().ToString("N")[..8],
            AccessTokenCifrado = CifraDeTeste.Cifra.Cifrar("token-de-teste", FinalidadeSegredo.AccessToken),
            AppSecretCifrado = coexistencia ? null : CifraDeTeste.Cifra.Cifrar(SegredoApp, FinalidadeSegredo.AppSecret),
            ViaMeta = coexistencia, Coexistencia = coexistencia,
            VerifyToken = coexistencia ? null : Guid.NewGuid().ToString("N"), Status = StatusConexao.Conectado
        };
        db.Conexoes.AddRange(qr, oficial);
        await db.SaveChangesAsync();
        return new Cenario(clinica.Id, qr, oficial);
    }

    private static CareInDbContext SemClinica() => BancoTeste.NovoContexto(new ContextoMutavel());

    private static async Task EvolutionAsync(string payload)
    {
        await using var db = SemClinica();
        var processador = new ProcessadorEventoEvolution(
            db, new EvolutionDeTeste().Cliente(), Relogio, NullLogger<ProcessadorEventoEvolution>.Instance);
        await processador.ProcessarAsync(payload, default);
    }

    private static async Task<ResultadoWebhookMeta> MetaAsync(byte[] corpo, string? assinatura, OpcoesMeta? meta = null)
    {
        ResultadoWebhookMeta resultado;
        await using (var db = SemClinica())
        {
            resultado = await new RecepcaoWebhookMeta(db, CifraDeTeste.Cifra, new SinalWebhooksMeta(), Relogio,
                NullLogger<RecepcaoWebhookMeta>.Instance, meta).AceitarAsync(corpo, assinatura, default);
        }
        await DrenarAsync();
        return resultado;
    }

    private static async Task DrenarAsync()
    {
        await using var db = SemClinica();
        var eventos = new EventosDaConta(db, new CloudApiDeTeste(), CifraDeTeste.Cifra, Relogio,
            NullLogger<EventosDaConta>.Instance);
        var processador = new ProcessadorWebhookCloudApi(db, Relogio,
            NullLogger<ProcessadorWebhookCloudApi>.Instance, eventos);
        while (await new MotorWebhooksMeta(db, processador, Relogio, NullLogger<MotorWebhooksMeta>.Instance)
                   .DrenarAsync(default) == MotorWebhooksMeta.Lote) { }
    }

    private static async Task<List<Mensagem>> MensagensAsync(long clinicaId)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = clinicaId });
        return await db.Mensagens.OrderBy(m => m.Id).ToListAsync();
    }

    private static async Task<List<Conversa>> ConversasAsync(long clinicaId)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = clinicaId });
        return await db.Conversas.OrderBy(c => c.Id).ToListAsync();
    }

    // ==================================================================== Evolution
    [Fact]
    public async Task EVOLUTION_O_MESMO_WEBHOOK_DUAS_VEZES_E_UMA_MENSAGEM_SO()
    {
        var c = await CenarioAsync("WhEvoDup");
        var payload = PayloadEvolution.Mensagem(c.Qr.InstanceName, JidPaciente, "W-1", "Posso remarcar?", pushName: "Maria Souza");

        await EvolutionAsync(payload);
        await EvolutionAsync(payload);

        var mensagem = Assert.Single(await MensagensAsync(c.ClinicaId));
        Assert.Equal("Posso remarcar?", mensagem.Texto);
        Assert.Equal(DirecaoMensagem.Entrada, mensagem.Direcao);
        Assert.Equal(c.Qr.Id, mensagem.ConexaoId);

        var conversa = Assert.Single(await ConversasAsync(c.ClinicaId));
        Assert.Equal(1, conversa.NaoLidas);             // o efeito também não repetiu
        Assert.Equal("Maria Souza", conversa.NomePerfil);
        Assert.NotNull(conversa.AguardandoDesde);
        Assert.Equal(mensagem.CriadoEm, conversa.UltimaEntradaEm);
        Assert.Equal("Posso remarcar?", conversa.UltimaMensagemPrevia);
    }

    [Fact]
    public async Task VARIACOES_DO_TELEFONE_CAEM_NA_MESMA_CONVERSA()
    {
        var c = await CenarioAsync("WhEvoTel");
        // Com e sem o nono dígito: a mesma pessoa.
        await EvolutionAsync(PayloadEvolution.Mensagem(c.Qr.InstanceName, "5584988887777@s.whatsapp.net", "T-1", "um", timestamp: 1780000000));
        await EvolutionAsync(PayloadEvolution.Mensagem(c.Qr.InstanceName, "558488887777@s.whatsapp.net", "T-2", "dois", timestamp: 1780000060));

        var conversa = Assert.Single(await ConversasAsync(c.ClinicaId));
        Assert.Equal(CanonicalizadorTelefone.Chave(Paciente), conversa.TelefoneChave);
        Assert.Equal(2, conversa.NaoLidas);
        Assert.Equal(2, (await MensagensAsync(c.ClinicaId)).Count);
    }

    [Fact]
    public async Task A_MENSAGEM_DA_CLINICA_A_NUNCA_APARECE_NA_B_NEM_POR_ID()
    {
        var a = await CenarioAsync("WhIsoA");
        var b = await CenarioAsync("WhIsoB");

        await EvolutionAsync(PayloadEvolution.Mensagem(a.Qr.InstanceName, JidPaciente, "ISO-1", "só da A"));

        var daA = Assert.Single(await MensagensAsync(a.ClinicaId));
        Assert.Equal(a.ClinicaId, daA.ClinicaId);
        Assert.Empty(await MensagensAsync(b.ClinicaId));
        Assert.Empty(await ConversasAsync(b.ClinicaId));

        await using var comoB = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = b.ClinicaId });
        Assert.Null(await comoB.Mensagens.FirstOrDefaultAsync(m => m.Id == daA.Id));
        Assert.Null(await comoB.Conversas.FirstOrDefaultAsync(x => x.Id == daA.ConversaId));
    }

    [Fact]
    public async Task O_MESMO_PACIENTE_EM_DUAS_CLINICAS_SAO_DUAS_CONVERSAS()
    {
        var a = await CenarioAsync("WhDuasA");
        var b = await CenarioAsync("WhDuasB");

        await EvolutionAsync(PayloadEvolution.Mensagem(a.Qr.InstanceName, JidPaciente, "DUAS-A", "oi A"));
        await EvolutionAsync(PayloadEvolution.Mensagem(b.Qr.InstanceName, JidPaciente, "DUAS-B", "oi B"));

        Assert.Equal("oi A", Assert.Single(await MensagensAsync(a.ClinicaId)).Texto);
        Assert.Equal("oi B", Assert.Single(await MensagensAsync(b.ClinicaId)).Texto);
    }

    [Fact]
    public async Task INSTANCIA_DESCONHECIDA_NAO_GRAVA_NADA()
    {
        await using var db = SemClinica();
        var antes = await db.Mensagens.IgnoreQueryFilters().CountAsync();

        await EvolutionAsync(PayloadEvolution.Mensagem("instancia-que-nao-existe", JidPaciente, "X-1", "oi"));

        Assert.Equal(antes, await db.Mensagens.IgnoreQueryFilters().CountAsync());
    }

    [Fact]
    public async Task A_RESPOSTA_PELO_CELULAR_ZERA_A_ESPERA()
    {
        var c = await CenarioAsync("WhEvoEco");
        await EvolutionAsync(PayloadEvolution.Mensagem(c.Qr.InstanceName, JidPaciente, "E-1", "tem horário?", timestamp: 1780000000));
        await EvolutionAsync(PayloadEvolution.Mensagem(c.Qr.InstanceName, JidPaciente, "E-2", "tem sim", fromMe: true, timestamp: 1780000100));

        var conversa = Assert.Single(await ConversasAsync(c.ClinicaId));
        Assert.Null(conversa.AguardandoDesde);
        Assert.Equal(0, conversa.NaoLidas);
        Assert.Equal(DirecaoMensagem.Saida, conversa.UltimaMensagemDirecao);
        // A janela de 24h é da ÚLTIMA ENTRADA: a resposta da clínica não a move.
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1780000000).UtcDateTime, conversa.UltimaEntradaEm);
    }

    [Fact]
    public async Task A_ENTRADA_ATRASADA_NAO_REACENDE_CONVERSA_JA_RESPONDIDA()
    {
        var c = await CenarioAsync("WhEvoAtraso");
        await EvolutionAsync(PayloadEvolution.Mensagem(c.Qr.InstanceName, JidPaciente, "R-2", "respondido", fromMe: true, timestamp: 1780000100));
        await EvolutionAsync(PayloadEvolution.Mensagem(c.Qr.InstanceName, JidPaciente, "R-1", "pergunta velha", timestamp: 1780000000));

        var conversa = Assert.Single(await ConversasAsync(c.ClinicaId));
        Assert.Null(conversa.AguardandoDesde);
        Assert.Equal(0, conversa.NaoLidas);
        Assert.Equal("respondido", conversa.UltimaMensagemPrevia);
    }

    [Fact]
    public async Task O_STATUS_SO_AVANCA()
    {
        var c = await CenarioAsync("WhEvoAck");
        await EvolutionAsync(PayloadEvolution.Mensagem(c.Qr.InstanceName, JidPaciente, "A-1", "confirmado", fromMe: true));

        await EvolutionAsync(PayloadEvolution.AckPlano(c.Qr.InstanceName, "A-1", JidPaciente, "READ"));
        await EvolutionAsync(PayloadEvolution.AckPlano(c.Qr.InstanceName, "A-1", JidPaciente, "DELIVERY_ACK"));

        Assert.Equal((short)4, Assert.Single(await MensagensAsync(c.ClinicaId)).Ack);
    }

    [Fact]
    public async Task O_STATUS_DE_OUTRA_CLINICA_NAO_TOCA_A_MENSAGEM()
    {
        var a = await CenarioAsync("WhAckA");
        var b = await CenarioAsync("WhAckB");
        await EvolutionAsync(PayloadEvolution.Mensagem(a.Qr.InstanceName, JidPaciente, "ACK-ISO", "oi", fromMe: true));

        // A instância de B citando o id da mensagem de A.
        await EvolutionAsync(PayloadEvolution.AckPlano(b.Qr.InstanceName, "ACK-ISO", JidPaciente, "READ"));

        Assert.Null(Assert.Single(await MensagensAsync(a.ClinicaId)).Ack);
    }

    [Fact]
    public async Task REACAO_NAO_VIRA_MENSAGEM()
    {
        var c = await CenarioAsync("WhEvoReacao");
        await EvolutionAsync(PayloadEvolution.Mensagem(c.Qr.InstanceName, JidPaciente, "RE-1", null, messageType: "reactionMessage"));

        Assert.Empty(await MensagensAsync(c.ClinicaId));
        Assert.Empty(await ConversasAsync(c.ClinicaId));
    }

    [Fact]
    public async Task MIDIA_GUARDA_O_TIPO_E_A_LEGENDA()
    {
        var c = await CenarioAsync("WhEvoMidia");
        await EvolutionAsync(PayloadEvolution.Midia(c.Qr.InstanceName, JidPaciente, "M-1", "image/jpeg", legenda: "o pedido do exame"));

        var m = Assert.Single(await MensagensAsync(c.ClinicaId));
        Assert.Equal(TipoMidia.Imagem, m.TipoMidia);
        Assert.Equal("image/jpeg", m.MidiaMime);
        Assert.Equal("o pedido do exame", m.Texto);
    }

    [Fact]
    public async Task A_CONEXAO_CAIU_E_VOLTOU()
    {
        var c = await CenarioAsync("WhEvoConexao");

        await EvolutionAsync(PayloadEvolution.Conexao(c.Qr.InstanceName, "close"));
        await using (var db = SemClinica())
        {
            var conexao = await db.Conexoes.IgnoreQueryFilters().SingleAsync(x => x.Id == c.Qr.Id && x.ClinicaId == c.ClinicaId);
            Assert.Equal(StatusConexao.Desconectado, conexao.Status);
            Assert.NotNull(conexao.DesconectadoEm);
        }

        await EvolutionAsync(PayloadEvolution.Conexao(c.Qr.InstanceName, "open"));
        await using (var db = SemClinica())
        {
            var conexao = await db.Conexoes.IgnoreQueryFilters().SingleAsync(x => x.Id == c.Qr.Id && x.ClinicaId == c.ClinicaId);
            Assert.Equal(StatusConexao.Conectado, conexao.Status);
        }
    }

    [Fact]
    public async Task MENSAGEM_SO_COM_LID_E_IGNORADA_E_CONTADA_NA_CONEXAO()
    {
        var c = await CenarioAsync("WhEvoLid");
        await EvolutionAsync(PayloadEvolution.Mensagem(c.Qr.InstanceName, "181286291378345@lid", "LID-1", "oi"));
        await EvolutionAsync(PayloadEvolution.Mensagem(c.Qr.InstanceName, "181286291378345@lid", "LID-2", "oi de novo"));

        Assert.Empty(await MensagensAsync(c.ClinicaId));
        await using var db = SemClinica();
        var conexao = await db.Conexoes.IgnoreQueryFilters().SingleAsync(x => x.Id == c.Qr.Id && x.ClinicaId == c.ClinicaId);
        Assert.Equal(2, conexao.MensagensSoLid);
        Assert.NotNull(conexao.MensagemSoLidEm);
    }

    [Fact]
    public async Task PAYLOAD_QUE_NAO_E_JSON_E_DESCARTADO_SEM_ERRO()
    {
        await EvolutionAsync("isto não é json");
    }

    // ==================================================================== Meta
    private static byte[] Recebida(Conexao oficial, string id, string texto) =>
        PayloadCloudApi.Entrega(PayloadCloudApi.Conta(oficial.WabaId!,
            PayloadCloudApi.Recebidas(oficial.PhoneNumberId!, Paciente, "João Lima", PayloadCloudApi.Texto(Paciente, id, texto))));

    [Fact]
    public async Task META_A_MESMA_ENTREGA_DUAS_VEZES_E_UMA_MENSAGEM_SO()
    {
        var c = await CenarioAsync("WhMetaDup");
        var corpo = Recebida(c.Oficial, "wamid.DUP", "Confirmo a consulta");
        var assinatura = AssinaturaMeta.Assinar(corpo, SegredoApp);

        Assert.Equal(ResultadoWebhookMeta.Aceito, await MetaAsync(corpo, assinatura));
        Assert.Equal(ResultadoWebhookMeta.Aceito, await MetaAsync(corpo, assinatura));

        var m = Assert.Single(await MensagensAsync(c.ClinicaId));
        Assert.Equal(c.Oficial.Id, m.ConexaoId);
        Assert.Equal("Confirmo a consulta", m.Texto);

        var conversa = Assert.Single(await ConversasAsync(c.ClinicaId));
        Assert.Equal(Paciente, conversa.WaId);
        Assert.Equal("João Lima", conversa.NomePerfil);
        Assert.Equal(1, conversa.NaoLidas);
        Assert.NotNull(conversa.UltimaEntradaEm);   // abre a janela de 24h
    }

    [Fact]
    public async Task META_ASSINATURA_ERRADA_NAO_ENTRA_NA_FILA()
    {
        var c = await CenarioAsync("WhMetaAss");
        var corpo = Recebida(c.Oficial, "wamid.ASS", "forjada");

        Assert.Equal(ResultadoWebhookMeta.AssinaturaInvalida,
            await MetaAsync(corpo, AssinaturaMeta.Assinar(corpo, "outro-segredo")));
        Assert.Equal(ResultadoWebhookMeta.AssinaturaInvalida, await MetaAsync(corpo, null));

        Assert.Empty(await MensagensAsync(c.ClinicaId));
        await using var db = SemClinica();
        Assert.False(await db.WebhooksMetaRecebidos.IgnoreQueryFilters().AnyAsync(w => w.ClinicaId == c.ClinicaId));
    }

    [Fact]
    public async Task META_A_ASSINATURA_DE_UMA_CLINICA_NAO_ABRE_O_NUMERO_DE_OUTRA()
    {
        var a = await CenarioAsync("WhMetaCruzA");
        var b = await CenarioAsync("WhMetaCruzB");
        // O número de B, assinado com o segredo de A (que é o mesmo literal aqui, mas cifrado para A):
        // troca o segredo de B para provar que só o de B abre o número de B.
        await using (var db = SemClinica())
        {
            await db.Conexoes.IgnoreQueryFilters().Where(x => x.Id == b.Oficial.Id && x.ClinicaId == b.ClinicaId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.AppSecretCifrado,
                    CifraDeTeste.Cifra.Cifrar("segredo-so-de-b", FinalidadeSegredo.AppSecret)));
        }
        var corpo = Recebida(b.Oficial, "wamid.CRUZ", "forjada");

        Assert.Equal(ResultadoWebhookMeta.AssinaturaInvalida, await MetaAsync(corpo, AssinaturaMeta.Assinar(corpo, SegredoApp)));
        Assert.Empty(await MensagensAsync(b.ClinicaId));
        Assert.Empty(await MensagensAsync(a.ClinicaId));
    }

    [Fact]
    public async Task META_STATUS_FAILED_GRAVA_O_MOTIVO_E_NAO_VOLTA_DEPOIS_DE_ENTREGUE()
    {
        var c = await CenarioAsync("WhMetaStatus");
        // Uma saída da clínica (o eco do envio entra pelo bloco 5; aqui, gravada direto).
        await using (var db = SemClinica())
        {
            var conversa = new Conversa
            {
                ClinicaId = c.ClinicaId, ConexaoId = c.Oficial.Id, TelefoneChave = CanonicalizadorTelefone.Chave(Paciente),
                Telefone = Paciente, UltimaMensagemEm = DateTime.UtcNow, CriadoEm = DateTime.UtcNow
            };
            db.Conversas.Add(conversa);
            await db.SaveChangesAsync();
            db.Mensagens.AddRange(
                new Mensagem { ClinicaId = c.ClinicaId, ConversaId = conversa.Id, ConexaoId = c.Oficial.Id,
                    InstanceName = c.Oficial.InstanceName, Direcao = DirecaoMensagem.Saida, WaMessageId = "wamid.F1",
                    Texto = "lembrete", CriadoEm = DateTime.UtcNow },
                new Mensagem { ClinicaId = c.ClinicaId, ConversaId = conversa.Id, ConexaoId = c.Oficial.Id,
                    InstanceName = c.Oficial.InstanceName, Direcao = DirecaoMensagem.Saida, WaMessageId = "wamid.F2",
                    Texto = "lembrete 2", CriadoEm = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        byte[] Status(params string[] s) => PayloadCloudApi.Entrega(PayloadCloudApi.Conta(c.Oficial.WabaId!,
            PayloadCloudApi.Status(c.Oficial.PhoneNumberId!, s)));

        var corpo = Status(
            PayloadCloudApi.UmStatus("wamid.F1", "sent", Paciente),
            PayloadCloudApi.UmStatus("wamid.F1", "failed", Paciente, 131026, "Message undeliverable"),
            PayloadCloudApi.UmStatus("wamid.F2", "delivered", Paciente),
            PayloadCloudApi.UmStatus("wamid.F2", "failed", Paciente, 131026, "Message undeliverable"));
        await MetaAsync(corpo, AssinaturaMeta.Assinar(corpo, SegredoApp));

        var msgs = await MensagensAsync(c.ClinicaId);
        var f1 = msgs.Single(m => m.WaMessageId == "wamid.F1");
        var f2 = msgs.Single(m => m.WaMessageId == "wamid.F2");
        Assert.Equal((short)0, f1.Ack);
        Assert.False(string.IsNullOrWhiteSpace(f1.Erro));
        Assert.Equal((short)3, f2.Ack);   // entregue não volta atrás
        Assert.Null(f2.Erro);
    }

    [Fact]
    public async Task META_O_TEMPLATE_APROVADO_PELA_META_FICA_APROVADO()
    {
        var c = await CenarioAsync("WhMetaModelo");
        await using (var db = SemClinica())
        {
            db.ModelosMensagem.Add(new ModeloMensagem
            {
                ClinicaId = c.ClinicaId, ConexaoId = c.Oficial.Id, WabaId = c.Oficial.WabaId!, Nome = "lembrete",
                Corpo = "Olá {{nome}}", Variaveis = ["nome"], Status = StatusModelo.Enviado, IdMeta = "tpl-" + c.ClinicaId
            });
            await db.SaveChangesAsync();
        }

        var mudanca = $$"""{"field":"message_template_status_update","value":{"event":"APPROVED","message_template_id":"tpl-{{c.ClinicaId}}","message_template_name":"lembrete","message_template_language":"pt_BR","reason":"NONE"} }""";
        var corpo = PayloadCloudApi.Entrega(PayloadCloudApi.Conta(c.Oficial.WabaId!, mudanca));
        await MetaAsync(corpo, AssinaturaMeta.Assinar(corpo, SegredoApp));

        await using var leitura = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.ClinicaId });
        Assert.Equal(StatusModelo.Aprovado, (await leitura.ModelosMensagem.SingleAsync()).Status);
    }

    [Fact]
    public async Task COEXISTENCIA_O_ECO_DO_CELULAR_E_SAIDA_E_O_HISTORICO_NAO_ACENDE_ESPERA()
    {
        var c = await CenarioAsync("WhMetaCoex", coexistencia: true);
        var opcoes = new OpcoesMeta { AppSecret = SegredoApp };

        var historico = $$"""
            {"field":"history","value":{"messaging_product":"whatsapp",
             "metadata":{"display_phone_number":"15550001111","phone_number_id":"{{c.Oficial.PhoneNumberId}}"},
             "history":[{"metadata":{"phase":0,"chunk_order":1,"progress":100},
               "threads":[{"id":"{{Paciente}}","messages":[
                 {"from":"{{Paciente}}","id":"wamid.H1","timestamp":"1700000000","type":"text","text":{"body":"mensagem antiga"} } ] } ] } ] } }
            """;
        var corpo = PayloadCloudApi.Entrega(PayloadCloudApi.Conta(c.Oficial.WabaId!, historico));
        Assert.Equal(ResultadoWebhookMeta.Aceito, await MetaAsync(corpo, AssinaturaMeta.Assinar(corpo, SegredoApp), opcoes));

        var conversa = Assert.Single(await ConversasAsync(c.ClinicaId));
        Assert.Null(conversa.AguardandoDesde);
        Assert.Equal(0, conversa.NaoLidas);
        Assert.True(Assert.Single(await MensagensAsync(c.ClinicaId)).Historico);
    }
}
