using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Evolution;
using CareIn.Infra.Midia;
using CareIn.Infra.Persistencia;
using CareIn.Infra.Servicos;
using CareIn.Infra.Whatsapp;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareIn.Tests.Integracao;

/// <summary>===================== O ENVIO E A CAIXA DE CONVERSAS (bloco 5) =====================
///
/// Os testes da fase: janela de 24h (dentro, texto livre; fora, template; sem template aprovado, a
/// automática não sai), QR envia texto livre a qualquer hora, oficial fora do plano não envia,
/// opt-out respeitado na automática, idempotência (o eco do webhook não duplica a saída), isolamento
/// (conversa de outra clínica = não encontrada) e telefone canonicalizado.
/// ======================================================================================</summary>
[Collection("banco")]
public sealed class EnvioEConversasDbTests
{
    private const string Paciente = "5584988887777";
    private static readonly TimeProvider Relogio = TimeProvider.System;
    private static DateTime Agora => DateTime.UtcNow;

    private sealed record Cenario(
        Semente.ClinicaSemeada Clinica, Conexao Qr, Conexao Oficial, Conversa PeloQr, Conversa PeloOficial,
        ModeloMensagem Aprovado, ModeloMensagem ComHorario);

    /// <param name="ultimaEntrada">A última mensagem do paciente, nas duas conversas.</param>
    private static async Task<Cenario> CenarioAsync(string marca, bool liberado, DateTime? ultimaEntrada)
    {
        var clinica = await Semente.ClinicaAsync(marca);
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());

        await db.Clinicas.IgnoreQueryFilters().Where(c => c.Id == clinica.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.WhatsappOficialLiberado, liberado));

        var qr = new Conexao
        {
            ClinicaId = clinica.Id, Nome = "Recepção", Canal = CanalWhatsapp.Evolution,
            InstanceName = $"carein-{Guid.NewGuid():N}", Status = StatusConexao.Conectado
        };
        var oficial = new Conexao
        {
            ClinicaId = clinica.Id, Nome = "Oficial", Canal = CanalWhatsapp.CloudApi,
            InstanceName = $"cloud-{Guid.NewGuid():N}", PhoneNumberId = Guid.NewGuid().ToString("N"),
            WabaId = "waba-" + Guid.NewGuid().ToString("N")[..8],
            AccessTokenCifrado = CifraDeTeste.Cifra.Cifrar("token-de-teste", FinalidadeSegredo.AccessToken),
            AppSecretCifrado = CifraDeTeste.Cifra.Cifrar("segredo", FinalidadeSegredo.AppSecret),
            VerifyToken = Guid.NewGuid().ToString("N"), Status = StatusConexao.Conectado
        };
        db.Conexoes.AddRange(qr, oficial);
        await db.SaveChangesAsync();

        Conversa Conversa(Conexao x, string? waId) => new()
        {
            ClinicaId = clinica.Id, ConexaoId = x.Id, Telefone = Paciente, TelefoneChave = CanonicalizadorTelefone.Chave(Paciente),
            WaId = waId, NomePerfil = "Maria Souza", UltimaEntradaEm = ultimaEntrada,
            UltimaMensagemEm = ultimaEntrada ?? Agora, NaoLidas = 2, AguardandoDesde = ultimaEntrada, CriadoEm = Agora
        };
        var peloQr = Conversa(qr, null);
        // O `wa_id` da Meta sem o nono dígito: é para ele que o oficial envia.
        var peloOficial = Conversa(oficial, "558488887777");
        db.Conversas.AddRange(peloQr, peloOficial);

        var aprovado = new ModeloMensagem
        {
            ClinicaId = clinica.Id, ConexaoId = oficial.Id, WabaId = oficial.WabaId!, Nome = "retorno_contato",
            Corpo = "Olá {{nome}}, aqui é da {{clinica}}. Podemos falar sobre o seu atendimento?",
            Variaveis = ["nome", "clinica"], Status = StatusModelo.Aprovado, CriadoEm = Agora, AtualizadoEm = Agora
        };
        var comHorario = new ModeloMensagem
        {
            ClinicaId = clinica.Id, ConexaoId = oficial.Id, WabaId = oficial.WabaId!, Nome = "lembrete_consulta",
            Corpo = "Olá {{nome}}, sua consulta é {{data}} às {{hora}}. Até lá!",
            Variaveis = ["nome", "data", "hora"], Status = StatusModelo.Aprovado, CriadoEm = Agora, AtualizadoEm = Agora
        };
        db.ModelosMensagem.AddRange(aprovado, comHorario);
        await db.SaveChangesAsync();

        return new Cenario(clinica, qr, oficial, peloQr, peloOficial, aprovado, comHorario);
    }

    private sealed class Montagem(CareInDbContext db, EvolutionDeTeste evolution, CloudApiDeTeste cloud,
        EnviadorMensagem enviador, ServicoConversas conversas) : IAsyncDisposable
    {
        public CareInDbContext Db => db;
        public EvolutionDeTeste Evolution => evolution;
        public CloudApiDeTeste Cloud => cloud;
        public EnviadorMensagem Enviador => enviador;
        public ServicoConversas Conversas => conversas;
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    /// <summary>Tudo de verdade (roteador, dados, decisão da automática) menos a rede.</summary>
    private static Montagem Montar(Semente.ClinicaSemeada clinica, Usuario? quem = null,
        Microsoft.Extensions.Logging.ILogger<EnviadorMensagem>? log = null)
    {
        var usuario = quem ?? clinica.Recepcionista;
        var ctx = new ContextoMutavel { ClinicaId = clinica.Id, UsuarioId = usuario.Id, Papel = usuario.Papel };
        var db = BancoTeste.NovoContexto(ctx);
        var evolution = new EvolutionDeTeste { IdsSequenciais = true };
        var cloud = new CloudApiDeTeste();
        var direitos = new DireitoWhatsappOficialDaClinica(db);
        var roteador = new RoteadorWhatsApp(db, evolution.Cliente(), cloud, CifraDeTeste.Cifra, direitos);
        var enviador = new EnviadorMensagem(new DadosEnvio(db, Relogio), roteador,
            new SaidaDaAutomatica(db, Relogio, direitos), log ?? NullLogger<EnviadorMensagem>.Instance);
        return new Montagem(db, evolution, cloud, enviador,
            new ServicoConversas(db, ctx, Relogio, direitos, enviador, new CareIn.Core.AvisosNulos(), new LeitorDeAgenda(db),
                new ArmazenamentoMidiaEmDisco(new OpcoesMidia { Pasta = ApiDeTeste.PastaMidia }), new OpcoesMidia()));
    }

    private static async Task<List<Mensagem>> MensagensAsync(long clinicaId, long conversaId)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = clinicaId });
        return await db.Mensagens.Where(m => m.ConversaId == conversaId).OrderBy(m => m.Id).ToListAsync();
    }

    // ==================================================================== log estruturado (bloco 6)
    [Fact]
    public async Task O_LOG_DO_ENVIO_LEVA_CLINICA_CONEXAO_E_MENSAGEM_E_NUNCA_TELEFONE_NEM_TEXTO()
    {
        var c = await CenarioAsync("EnvLog", liberado: false, ultimaEntrada: Agora.AddMinutes(-5));
        var log = new LogDeTeste<EnviadorMensagem>();
        await using var m = Montar(c.Clinica, log: log);

        var feito = await m.Conversas.EnviarTextoAsync(c.PeloQr.Id, new NovaMensagemTexto("Resultado do exame chegou"), default);

        var linha = Assert.Single(log.Linhas, l => l.Evento.Id == EnviadorMensagem.EventoEnvio.Id);
        Assert.Equal("whatsapp.envio", linha.Evento.Name);
        Assert.Equal(c.Clinica.Id, linha.Campos["ClinicaId"]);
        Assert.Equal(c.Qr.Id, linha.Campos["ConexaoId"]);
        Assert.Equal(c.PeloQr.Id, linha.Campos["ConversaId"]);
        Assert.Equal(feito.MensagemId, linha.Campos["MensagemId"]);
        Assert.Equal("enviada", linha.Campos["Resultado"]);

        foreach (var l in log.Linhas)
        {
            var tudo = l.Texto + " " + string.Join(" ", l.Campos.Values);
            Assert.DoesNotContain("88887777", tudo);
            Assert.DoesNotContain("exame", tudo);
        }
    }

    [Fact]
    public async Task O_LOG_DO_ENVIO_QUE_FALHA_TAMBEM_TEM_OS_IDS()
    {
        var c = await CenarioAsync("EnvLogFalha", liberado: true, ultimaEntrada: Agora.AddMinutes(-5));
        var log = new LogDeTeste<EnviadorMensagem>();
        await using var m = Montar(c.Clinica, log: log);
        m.Cloud.ErroNoEnvio = new IntegracaoWhatsAppException("A Meta recusou o envio.");

        await m.Conversas.EnviarTextoAsync(c.PeloOficial.Id, new NovaMensagemTexto("oi"), default);

        var linha = Assert.Single(log.Linhas, l => l.Evento.Id == EnviadorMensagem.EventoEnvio.Id);
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Warning, linha.Nivel);
        Assert.Equal(c.Clinica.Id, linha.Campos["ClinicaId"]);
        Assert.Equal(c.Oficial.Id, linha.Campos["ConexaoId"]);
        Assert.Equal("falhou", linha.Campos["Resultado"]);
    }

    // ==================================================================== QR Code
    [Fact]
    public async Task QR_ENVIA_TEXTO_LIVRE_A_QUALQUER_HORA()
    {
        // O paciente não escreve há 5 dias: no QR não há janela.
        var c = await CenarioAsync("EnvQr", liberado: false, ultimaEntrada: Agora.AddDays(-5));
        await using var m = Montar(c.Clinica);

        var envio = await m.Conversas.ObterAsync(c.PeloQr.Id, null, default);
        Assert.True(envio.Envio.TextoLivre);
        Assert.Null(envio.Envio.Janela);

        var feito = await m.Conversas.EnviarTextoAsync(c.PeloQr.Id, new NovaMensagemTexto("  Bom dia, Maria!  "), default);

        Assert.Equal("enviada", feito.Resultado);
        Assert.Equal(1, m.Evolution.Envios);
        var saida = Assert.Single(await MensagensAsync(c.Clinica.Id, c.PeloQr.Id));
        Assert.Equal(DirecaoMensagem.Saida, saida.Direcao);
        Assert.Equal("Bom dia, Maria!", saida.Texto);
        Assert.Equal(OrigemMensagem.Manual, saida.Origem);
        Assert.Equal(c.Clinica.Recepcionista.Id, saida.EnviadaPor);
        Assert.Equal("EVO-1", saida.WaMessageId);
        Assert.NotNull(saida.EnvioIniciadoEm);
        Assert.NotNull(saida.EnviadaEm);
        Assert.Equal(1, saida.Tentativas);

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        var conversa = await db.Conversas.SingleAsync(x => x.Id == c.PeloQr.Id);
        Assert.Null(conversa.AguardandoDesde);      // respondido
        Assert.Equal(0, conversa.NaoLidas);
        Assert.Equal("Bom dia, Maria!", conversa.UltimaMensagemPrevia);
    }

    [Fact]
    public async Task QR_NAO_E_AFETADO_PELO_OFICIAL_FORA_DO_PLANO_NA_AUTOMATICA()
    {
        var c = await CenarioAsync("EnvQrAuto", liberado: false, ultimaEntrada: Agora.AddDays(-3));
        await using var m = Montar(c.Clinica);

        var feito = await m.Enviador.EnviarAutomaticaAsync(Pedido(c, c.Qr, null), c.PeloQr.Id, c.Qr.InstanceName,
            "Lembrete: sua consulta é amanhã.", default);

        Assert.Equal(ResultadoEnvio.Enviada, feito.Resultado);
        Assert.Equal(1, m.Evolution.Envios);
        var saida = Assert.Single(await MensagensAsync(c.Clinica.Id, c.PeloQr.Id));
        Assert.Equal(OrigemMensagem.Automatica, saida.Origem);
        Assert.Null(saida.EnviadaPor);
    }

    // ==================================================================== janela de 24h
    [Fact]
    public async Task OFICIAL_DENTRO_DA_JANELA_SAI_TEXTO_LIVRE_PARA_O_WA_ID()
    {
        var c = await CenarioAsync("EnvJanAberta", liberado: true, ultimaEntrada: Agora.AddHours(-2));
        await using var m = Montar(c.Clinica);

        var dto = await m.Conversas.ObterAsync(c.PeloOficial.Id, null, default);
        Assert.True(dto.Envio.TextoLivre);
        Assert.NotNull(dto.Envio.Janela?.FechaEm);

        var feito = await m.Conversas.EnviarTextoAsync(c.PeloOficial.Id, new NovaMensagemTexto("Pode sim!"), default);

        Assert.Equal("enviada", feito.Resultado);
        var (pnid, para, oque) = Assert.Single(m.Cloud.Envios);
        Assert.Equal(c.Oficial.PhoneNumberId, pnid);
        Assert.Equal("558488887777", para);
        Assert.Equal("texto:Pode sim!", oque);
        Assert.Equal("wamid.TEXTO", Assert.Single(await MensagensAsync(c.Clinica.Id, c.PeloOficial.Id)).WaMessageId);
    }

    [Fact]
    public async Task OFICIAL_FORA_DA_JANELA_RECUSA_TEXTO_LIVRE_ANTES_DE_GRAVAR_E_OFERECE_TEMPLATE()
    {
        var c = await CenarioAsync("EnvJanFechada", liberado: true, ultimaEntrada: Agora.AddHours(-30));
        await using var m = Montar(c.Clinica);

        var dto = await m.Conversas.ObterAsync(c.PeloOficial.Id, null, default);
        Assert.False(dto.Envio.TextoLivre);
        Assert.Equal(ServicoConversas.JanelaFechada, dto.Envio.Motivo);
        // Só o aprovado SEM data/hora: a conversa não tem consulta.
        var oferecido = Assert.Single(dto.Envio.Modelos);
        Assert.Equal(c.Aprovado.Id, oferecido.Id);
        Assert.StartsWith("Olá Maria, aqui é da ", oferecido.Previa);

        var ex = await Assert.ThrowsAsync<RegraDeNegocioException>(() =>
            m.Conversas.EnviarTextoAsync(c.PeloOficial.Id, new NovaMensagemTexto("Oi"), default));
        Assert.True(ex.Conflito);
        Assert.Equal(ServicoConversas.JanelaFechada, ex.Message);
        Assert.Empty(m.Cloud.Envios);
        Assert.Empty(await MensagensAsync(c.Clinica.Id, c.PeloOficial.Id));
    }

    // ==================================================================== anexos (Muse 19/12)
    private static readonly byte[] Pdf = "%PDF-1.4\n1 0 obj\n<<>>\nendobj\n%%EOF"u8.ToArray();

    [Fact]
    public async Task ANEXO_PDF_SAI_PELO_QR_FICA_PRIVADO_COM_RETENCAO_E_NAO_VIRA_PRONTUARIO()
    {
        var c = await CenarioAsync("EnvAnexoQr", liberado: false, ultimaEntrada: Agora.AddDays(-5));
        await using var m = Montar(c.Clinica);

        var dto = await m.Conversas.ObterAsync(c.PeloQr.Id, null, default);
        Assert.True(dto.Envio.Anexo!.Pode);
        Assert.Null(dto.Envio.Anexo.LimiteFotoBytes);    // QR: só o teto de 16 MB

        // O nome anunciado diz .exe; o conteúdo é PDF: vale o conteúdo, e o nome sai sem a pasta.
        var feito = await m.Conversas.EnviarAnexoAsync(c.PeloQr.Id,
            new AnexoParaEnviar(Pdf, "C:\\Users\\x\\pedido de exame.exe", "application/octet-stream", "  Seu pedido de exame  "), default);

        Assert.Equal("enviada", feito.Resultado);
        Assert.Contains(m.Evolution.Pedidos, p => p.Contains("/message/sendMedia/"));
        var saida = Assert.Single(await MensagensAsync(c.Clinica.Id, c.PeloQr.Id));
        Assert.Equal(TipoMidia.Documento, saida.TipoMidia);
        Assert.Equal("pedido de exame.pdf", saida.MidiaNome);
        Assert.Equal("Seu pedido de exame", saida.Texto);

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        var arquivo = await db.Midias.SingleAsync(a => a.MensagemId == saida.Id);
        Assert.Equal(EstadoMidia.Baixada, arquivo.Estado);
        Assert.Equal("application/pdf", arquivo.Mime);
        Assert.Equal(Pdf.LongLength, arquivo.TamanhoBytes);
        Assert.True(arquivo.ExpiraEm > Agora.AddDays(29));
        Assert.StartsWith($"{c.Clinica.Id}/", arquivo.Chave);
        Assert.False(await db.DocumentosClinicos.AnyAsync());

        // Volta na conversa com nome e tamanho, e dá para baixar.
        var aberta = await m.Conversas.ObterAsync(c.PeloQr.Id, null, default);
        var midia = Assert.Single(aberta.Mensagens).Midia!;
        Assert.Equal("pedido de exame.pdf", midia.Nome);
        Assert.True(midia.PodeBaixar);
    }

    [Fact]
    public async Task ANEXO_RECUSADO_ANTES_DE_GRAVAR_TIPO_PELO_CONTEUDO_AUDIO_SEM_LEGENDA_E_JANELA()
    {
        var c = await CenarioAsync("EnvAnexoRecusa", liberado: true, ultimaEntrada: Agora.AddHours(-30));
        await using var m = Montar(c.Clinica);

        // Um "PDF" que não tem cabeçalho de PDF.
        var tipo = await Assert.ThrowsAsync<RegraDeNegocioException>(() => m.Conversas.EnviarAnexoAsync(c.PeloQr.Id,
            new AnexoParaEnviar("MZ\x90\0fake"u8.ToArray(), "exame.pdf", "application/pdf", null), default));
        Assert.Equal(ValidadorMidia.TipoNaoEnviavel, tipo.Message);

        var audio = await Assert.ThrowsAsync<RegraDeNegocioException>(() => m.Conversas.EnviarAnexoAsync(c.PeloQr.Id,
            new AnexoParaEnviar("OggS\0\0\0\0"u8.ToArray(), "recado.ogg", "audio/ogg", "oi"), default));
        Assert.Contains("sem legenda", audio.Message);

        var grande = new byte[ValidadorMidia.TamanhoMaximoBytes + 1];
        Pdf.CopyTo(grande, 0);
        var tamanho = await Assert.ThrowsAsync<RegraDeNegocioException>(() => m.Conversas.EnviarAnexoAsync(c.PeloQr.Id,
            new AnexoParaEnviar(grande, "grande.pdf", "application/pdf", null), default));
        Assert.Contains("acima do limite de 16 MB", tamanho.Message);

        // Oficial fora da janela: a tela já sabe antes (Anexo.Pode falso, com o motivo), e o envio é 409.
        var dto = await m.Conversas.ObterAsync(c.PeloOficial.Id, null, default);
        Assert.False(dto.Envio.Anexo!.Pode);
        Assert.Equal(ServicoConversas.AnexoForaDaJanela, dto.Envio.Anexo.Motivo);
        Assert.Equal(ValidadorMidia.LimiteFotoOficialBytes, dto.Envio.Anexo.LimiteFotoBytes);
        var janela = await Assert.ThrowsAsync<RegraDeNegocioException>(() => m.Conversas.EnviarAnexoAsync(c.PeloOficial.Id,
            new AnexoParaEnviar(Pdf, "exame.pdf", "application/pdf", null), default));
        Assert.True(janela.Conflito);

        Assert.Empty(m.Cloud.Envios);
        Assert.Equal(0, m.Evolution.Envios);
        Assert.Empty(await MensagensAsync(c.Clinica.Id, c.PeloQr.Id));
        Assert.Empty(await MensagensAsync(c.Clinica.Id, c.PeloOficial.Id));
    }

    [Fact]
    public async Task FOTO_PELO_OFICIAL_PASSA_DE_5_MB_E_RECUSADA_COM_O_CAMINHO()
    {
        var c = await CenarioAsync("EnvAnexoFoto", liberado: true, ultimaEntrada: Agora.AddHours(-1));
        await using var m = Montar(c.Clinica);
        var foto = new byte[ValidadorMidia.LimiteFotoOficialBytes + 10];
        MidiaDeTeste.Jpeg.CopyTo(foto, 0);

        var ex = await Assert.ThrowsAsync<RegraDeNegocioException>(() => m.Conversas.EnviarAnexoAsync(c.PeloOficial.Id,
            new AnexoParaEnviar(foto, "foto.jpg", "image/jpeg", null), default));
        Assert.Contains("foto vai até 5 MB", ex.Message);

        var pequena = await m.Conversas.EnviarAnexoAsync(c.PeloOficial.Id,
            new AnexoParaEnviar(MidiaDeTeste.Jpeg, "foto.jpg", "image/jpeg", "Receita"), default);
        Assert.Equal("enviada", pequena.Resultado);
        Assert.Contains(m.Cloud.Envios, e => e.Oque == "midia:image");
    }

    [Fact]
    public async Task OFICIAL_FORA_DA_JANELA_SAI_O_TEMPLATE_APROVADO_PREENCHIDO()
    {
        var c = await CenarioAsync("EnvTemplate", liberado: true, ultimaEntrada: Agora.AddDays(-2));
        await using var m = Montar(c.Clinica);

        var feito = await m.Conversas.EnviarModeloAsync(c.PeloOficial.Id, new NovaMensagemModelo(c.Aprovado.Id), default);

        Assert.Equal("enviada", feito.Resultado);
        var (_, para, oque) = Assert.Single(m.Cloud.Envios);
        Assert.Equal("558488887777", para);
        Assert.StartsWith("modelo:retorno_contato:Maria|", oque);

        var saida = Assert.Single(await MensagensAsync(c.Clinica.Id, c.PeloOficial.Id));
        Assert.Equal(c.Aprovado.Id, saida.ModeloId);
        Assert.StartsWith("Olá Maria, aqui é da ", saida.Texto);
        Assert.Equal("wamid.MODELO", saida.WaMessageId);
    }

    [Fact]
    public async Task TEMPLATE_COM_DATA_OU_HORA_NAO_SAI_DA_CONVERSA()
    {
        var c = await CenarioAsync("EnvTplHora", liberado: true, ultimaEntrada: Agora.AddDays(-2));
        await using var m = Montar(c.Clinica);

        var ex = await Assert.ThrowsAsync<RegraDeNegocioException>(() =>
            m.Conversas.EnviarModeloAsync(c.PeloOficial.Id, new NovaMensagemModelo(c.ComHorario.Id), default));
        Assert.Equal(ServicoConversas.ModeloComHorario, ex.Message);
        Assert.Empty(m.Cloud.Envios);
    }

    [Fact]
    public async Task AUTOMATICA_FORA_DA_JANELA_SEM_TEMPLATE_APROVADO_NAO_SAI_E_FICA_O_MOTIVO()
    {
        var c = await CenarioAsync("EnvAutoSemTpl", liberado: true, ultimaEntrada: Agora.AddDays(-2));
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            await db.ModelosMensagem.IgnoreQueryFilters().Where(x => x.Id == c.Aprovado.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, StatusModelo.Enviado));
        await using var m = Montar(c.Clinica);

        var feito = await m.Enviador.EnviarAutomaticaAsync(Pedido(c, c.Oficial, c.Aprovado.Id), c.PeloOficial.Id,
            c.Oficial.InstanceName, "texto livre", default);

        Assert.Equal(ResultadoEnvio.Descartada, feito.Resultado);
        Assert.Contains("não está aprovado", feito.Erro);
        Assert.Empty(m.Cloud.Envios);
        var linha = Assert.Single(await MensagensAsync(c.Clinica.Id, c.PeloOficial.Id));
        Assert.NotNull(linha.DescartadaEm);
        Assert.Null(linha.EnvioIniciadoEm);
        Assert.Equal(SituacaoMensagem.NaoSaiu,
            SituacaoMensagem.De(linha.Direcao, linha.Ack, linha.Erro, linha.EnvioIniciadoEm, linha.EnviadaEm, linha.DescartadaEm));
    }

    [Fact]
    public async Task AUTOMATICA_FORA_DA_JANELA_COM_TEMPLATE_APROVADO_SAI_O_TEMPLATE()
    {
        var c = await CenarioAsync("EnvAutoTpl", liberado: true, ultimaEntrada: Agora.AddDays(-2));
        await using var m = Montar(c.Clinica);

        var feito = await m.Enviador.EnviarAutomaticaAsync(Pedido(c, c.Oficial, c.ComHorario.Id), c.PeloOficial.Id,
            c.Oficial.InstanceName, "texto livre", default);

        Assert.Equal(ResultadoEnvio.Enviada, feito.Resultado);
        Assert.StartsWith("modelo:lembrete_consulta:", Assert.Single(m.Cloud.Envios).Oque);
        Assert.Equal(c.ComHorario.Id, Assert.Single(await MensagensAsync(c.Clinica.Id, c.PeloOficial.Id)).ModeloId);
    }

    [Fact]
    public async Task AUTOMATICA_COM_TEMPLATE_DE_DATA_E_SEM_CONSULTA_NAO_SAI_COM_BURACO()
    {
        var c = await CenarioAsync("EnvAutoBuraco", liberado: true, ultimaEntrada: Agora.AddDays(-2));
        await using var m = Montar(c.Clinica);

        var pedido = Pedido(c, c.Oficial, c.ComHorario.Id) with
        {
            Dados = new DadosDoModelo("Maria Souza", "Clínica Teste", null, null)
        };
        var feito = await m.Enviador.EnviarAutomaticaAsync(pedido, c.PeloOficial.Id, c.Oficial.InstanceName, "x", default);

        Assert.Equal(ResultadoEnvio.Descartada, feito.Resultado);
        Assert.Contains("{{data}} e {{hora}}", feito.Erro);
        Assert.Empty(m.Cloud.Envios);
        // A linha fica, visível, com o motivo: nada de mensagem invisível.
        Assert.NotNull(Assert.Single(await MensagensAsync(c.Clinica.Id, c.PeloOficial.Id)).DescartadaEm);
    }

    [Fact]
    public async Task ANEXO_DO_HISTORICO_APARECE_COMO_NAO_BAIXADO_COM_O_MOTIVO()
    {
        var c = await CenarioAsync("EnvHistMidia", liberado: false, ultimaEntrada: Agora.AddHours(-1));
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            await new RecepcaoMensagem(db, Relogio, NullLogger.Instance).ReceberAsync(c.Qr,
                new MensagemEntrante("HIST-" + Guid.NewGuid().ToString("N"), Paciente, null, true, Agora.AddMonths(-2),
                    null, "Maria", null, "imageMessage", "{}", new MidiaAnunciada(TipoMidia.Imagem, "image/jpeg", null),
                    Historico: true), default);
        await using var m = Montar(c.Clinica);

        var midia = (await m.Conversas.ObterAsync(c.PeloQr.Id, null, default)).Mensagens.Single(x => x.Historico).Midia!;
        Assert.Equal("anunciada", midia.Estado);
        Assert.False(midia.PodeBaixar);
        Assert.Contains("histórico", midia.Motivo);
    }

    // ==================================================================== oficial fora do plano
    [Fact]
    public async Task OFICIAL_FORA_DO_PLANO_NAO_ENVIA_NADA_NEM_COM_A_JANELA_ABERTA()
    {
        var c = await CenarioAsync("EnvForaPlano", liberado: false, ultimaEntrada: Agora.AddMinutes(-5));
        await using var m = Montar(c.Clinica);

        var dto = await m.Conversas.ObterAsync(c.PeloOficial.Id, null, default);
        Assert.False(dto.Envio.TextoLivre);
        Assert.Equal(OficialForaDoPlano.Motivo, dto.Envio.Motivo);
        Assert.Empty(dto.Envio.Modelos);

        var texto = await Assert.ThrowsAsync<RegraDeNegocioException>(() =>
            m.Conversas.EnviarTextoAsync(c.PeloOficial.Id, new NovaMensagemTexto("Oi"), default));
        Assert.Equal(OficialForaDoPlano.Motivo, texto.Message);
        var modelo = await Assert.ThrowsAsync<RegraDeNegocioException>(() =>
            m.Conversas.EnviarModeloAsync(c.PeloOficial.Id, new NovaMensagemModelo(c.Aprovado.Id), default));
        Assert.Equal(OficialForaDoPlano.Motivo, modelo.Message);

        var automatica = await m.Enviador.EnviarAutomaticaAsync(Pedido(c, c.Oficial, c.Aprovado.Id), c.PeloOficial.Id,
            c.Oficial.InstanceName, "Lembrete", default);
        Assert.Equal(ResultadoEnvio.Descartada, automatica.Resultado);

        Assert.Empty(m.Cloud.Envios);
        // Só a linha da automática descartada; as manuais nem foram gravadas.
        Assert.NotNull(Assert.Single(await MensagensAsync(c.Clinica.Id, c.PeloOficial.Id)).DescartadaEm);
    }

    // ==================================================================== opt-out
    [Fact]
    public async Task OPT_OUT_PELA_CONVERSA_BARRA_A_AUTOMATICA_PELO_NUMERO_SEM_O_NONO_DIGITO_E_NAO_A_RESPOSTA()
    {
        var c = await CenarioAsync("EnvOptOut", liberado: false, ultimaEntrada: Agora.AddHours(-1));
        await using var m = Montar(c.Clinica);

        await m.Conversas.AlterarOptOutAsync(c.PeloQr.Id, new AlteracaoOptOut(true, "Pediu por telefone"), default);
        await m.Conversas.AlterarOptOutAsync(c.PeloQr.Id, new AlteracaoOptOut(true, null), default);   // idempotente
        Assert.True((await m.Conversas.ObterAsync(c.PeloQr.Id, null, default)).Conversa.OptOut);

        // O pedido chega com o número na outra forma (sem o 9): a mesma chave.
        var pedido = Pedido(c, c.Qr, null) with { Telefone = "558488887777" };
        var automatica = await m.Enviador.EnviarAutomaticaAsync(pedido, c.PeloQr.Id, c.Qr.InstanceName, "Lembrete", default);
        Assert.Equal(ResultadoEnvio.Descartada, automatica.Resultado);
        Assert.Equal(SaidaDaAutomatica.PediuParaNaoReceber, automatica.Erro);
        Assert.Equal(0, m.Evolution.Envios);

        // A recepção continua respondendo.
        var resposta = await m.Conversas.EnviarTextoAsync(c.PeloQr.Id, new NovaMensagemTexto("Tudo certo!"), default);
        Assert.Equal("enviada", resposta.Resultado);
        Assert.Equal(1, m.Evolution.Envios);

        await m.Conversas.AlterarOptOutAsync(c.PeloQr.Id, new AlteracaoOptOut(false, null), default);
        var depois = await m.Enviador.EnviarAutomaticaAsync(pedido, c.PeloQr.Id, c.Qr.InstanceName, "Lembrete", default);
        Assert.Equal(ResultadoEnvio.Enviada, depois.Resultado);

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        var acoes = await db.EventosAcesso.Where(e => e.Alvo == $"conversa:{c.PeloQr.Id}").OrderBy(e => e.Id).Select(e => e.Acao).ToListAsync();
        Assert.Equal([AcoesTrilha.OptOutIncluido, AcoesTrilha.OptOutRemovido], acoes);
    }

    // ==================================================================== falha e idempotência
    [Fact]
    public async Task FALHA_DO_WHATSAPP_FICA_NA_CONVERSA_COM_O_ERRO_E_INCERTA_NAO_REENVIA()
    {
        var c = await CenarioAsync("EnvFalha", liberado: true, ultimaEntrada: Agora.AddHours(-1));
        await using var m = Montar(c.Clinica);

        m.Cloud.ErroNoEnvio = new IntegracaoWhatsAppException("Número sem WhatsApp.", null, false);
        var falhou = await m.Conversas.EnviarTextoAsync(c.PeloOficial.Id, new NovaMensagemTexto("um"), default);
        Assert.Equal("falhou", falhou.Resultado);

        m.Cloud.ErroNoEnvio = new IntegracaoWhatsAppException("timeout", null, true);
        var incerta = await m.Conversas.EnviarTextoAsync(c.PeloOficial.Id, new NovaMensagemTexto("dois"), default);
        Assert.Equal("incerta", incerta.Resultado);
        Assert.Equal(EnviadorMensagem.MotivoIncerto, incerta.Erro);

        var dto = await m.Conversas.ObterAsync(c.PeloOficial.Id, null, default);
        Assert.Equal([SituacaoMensagem.Falhou, SituacaoMensagem.Incerta], dto.Mensagens.Select(x => x.Situacao));
        Assert.Equal("Número sem WhatsApp.", dto.Mensagens[0].Erro);
        Assert.Equal(c.Clinica.Recepcionista.Nome, dto.Mensagens[0].EnviadaPor);
    }

    [Fact]
    public async Task O_ECO_DO_WEBHOOK_ANTES_OU_DEPOIS_DA_CONFIRMACAO_NAO_DUPLICA_A_SAIDA()
    {
        var c = await CenarioAsync("EnvEco", liberado: false, ultimaEntrada: Agora.AddHours(-1));
        var jid = Paciente + "@s.whatsapp.net";

        // 1. O eco chega ANTES de o envio confirmar (a Evolution é rápida): vira linha própria...
        await EcoAsync(c.Qr.InstanceName, jid, "EVO-1");
        await using (var m = Montar(c.Clinica))
            await m.Conversas.EnviarTextoAsync(c.PeloQr.Id, new NovaMensagemTexto("primeira"), default);
        // ...e a confirmação a recolhe: uma mensagem, a do CareIn.
        var linhas = await MensagensAsync(c.Clinica.Id, c.PeloQr.Id);
        var unica = Assert.Single(linhas);
        Assert.Equal(OrigemMensagem.Manual, unica.Origem);
        Assert.Equal("EVO-1", unica.WaMessageId);

        // 2. O eco chega DEPOIS: bate no índice e não vira segunda linha.
        await EcoAsync(c.Qr.InstanceName, jid, "EVO-1");
        Assert.Single(await MensagensAsync(c.Clinica.Id, c.PeloQr.Id));
    }

    private static async Task EcoAsync(string instancia, string jid, string waId)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        await new ProcessadorEventoEvolution(db, new EvolutionDeTeste().Cliente(), Relogio,
                NullLogger<ProcessadorEventoEvolution>.Instance)
            .ProcessarAsync(PayloadEvolution.Mensagem(instancia, jid, waId, "primeira", fromMe: true), default);
    }

    // ==================================================================== lista e isolamento
    [Fact]
    public async Task LISTA_POR_ULTIMA_MENSAGEM_E_MARCA_LIDA()
    {
        var c = await CenarioAsync("EnvLista", liberado: false, ultimaEntrada: Agora.AddHours(-1));
        await using var m = Montar(c.Clinica);

        await m.Conversas.EnviarTextoAsync(c.PeloQr.Id, new NovaMensagemTexto("mais recente"), default);
        var pagina = await m.Conversas.ListarAsync(1, null, default);
        Assert.Equal([c.PeloQr.Id, c.PeloOficial.Id], pagina.Itens.Select(i => i.Id));
        Assert.Equal("(84) 98888-7777", pagina.Itens[0].TelefoneFormatado);
        Assert.False(pagina.TemMais);

        await m.Conversas.MarcarLidaAsync(c.PeloOficial.Id, default);
        Assert.Equal(0, (await m.Conversas.ListarAsync(1, null, default)).Itens.Single(i => i.Id == c.PeloOficial.Id).NaoLidas);
    }

    [Fact]
    public async Task CONVERSA_DE_OUTRA_CLINICA_NAO_EXISTE_PARA_NINGUEM_DAQUI()
    {
        var a = await CenarioAsync("EnvIsoA", liberado: true, ultimaEntrada: Agora.AddHours(-1));
        var b = await CenarioAsync("EnvIsoB", liberado: true, ultimaEntrada: Agora.AddHours(-1));
        await using var m = Montar(a.Clinica);

        Assert.DoesNotContain((await m.Conversas.ListarAsync(1, null, default)).Itens, i => i.Id == b.PeloQr.Id);
        await Assert.ThrowsAsync<NaoEncontradoException>(() => m.Conversas.ObterAsync(b.PeloQr.Id, null, default));
        await Assert.ThrowsAsync<NaoEncontradoException>(() => m.Conversas.MarcarLidaAsync(b.PeloQr.Id, default));
        await Assert.ThrowsAsync<NaoEncontradoException>(() =>
            m.Conversas.EnviarTextoAsync(b.PeloQr.Id, new NovaMensagemTexto("oi"), default));
        await Assert.ThrowsAsync<NaoEncontradoException>(() =>
            m.Conversas.AlterarOptOutAsync(b.PeloQr.Id, new AlteracaoOptOut(true, null), default));
        // O template da B, pela conversa da A: não existe.
        await Assert.ThrowsAsync<NaoEncontradoException>(() =>
            m.Conversas.EnviarModeloAsync(a.PeloOficial.Id, new NovaMensagemModelo(b.Aprovado.Id), default));

        Assert.Equal(0, m.Evolution.Envios);
        Assert.Empty(m.Cloud.Envios);
    }

    private static PedidoAutomatico Pedido(Cenario c, Conexao conexao, long? modeloId) =>
        new(c.Clinica.Id, conexao.Id, Paciente, c.PeloOficial.UltimaEntradaEm, modeloId, "o lembrete",
            new DadosDoModelo("Maria Souza", "Clínica Teste", "Dra. Ana", new DateTime(2026, 12, 20, 14, 30, 0)));
}
