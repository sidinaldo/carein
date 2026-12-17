using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Evolution;
using CareIn.Infra.Midia;
using CareIn.Infra.Persistencia;
using CareIn.Infra.Whatsapp;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareIn.Tests.Integracao;

/// <summary>===================== A MÍDIA RECEBIDA (bloco 5, decisão do Muse) =====================
///
/// Assíncrona (o webhook só anota), armazenamento privado da clínica, download só autenticado e
/// isolado, limite de tamanho e de TIPO PELO CONTEÚDO, e retenção curta registrada. Nada de URL pública.
/// ==========================================================================================</summary>
[Collection("banco")]
public sealed class MidiasDbTests
{
    private const string JidPaciente = "5584988887777@s.whatsapp.net";
    private static readonly TimeProvider Relogio = TimeProvider.System;

    private static readonly OpcoesMidia Opcoes = new()
    {
        Pasta = Path.Combine(Path.GetTempPath(), "carein-testes-midias-db-" + Environment.ProcessId),
        RetencaoDias = 30,
        MaxTentativas = 3
    };

    private static readonly ArmazenamentoMidiaEmDisco Disco = new(Opcoes);

    private sealed record Cenario(Semente.ClinicaSemeada Clinica, Conexao Qr);

    private static async Task<Cenario> CenarioAsync(string marca)
    {
        var clinica = await Semente.ClinicaAsync(marca);
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var qr = new Conexao
        {
            ClinicaId = clinica.Id, Nome = "Recepção", Canal = CanalWhatsapp.Evolution,
            InstanceName = $"carein-{Guid.NewGuid():N}", Status = StatusConexao.Conectado
        };
        db.Conexoes.Add(qr);
        await db.SaveChangesAsync();
        return new Cenario(clinica, qr);
    }

    /// <summary>A foto chega pelo webhook da Evolution, como em produção. Devolve o id da mensagem.</summary>
    private static async Task<long> FotoRecebidaAsync(Cenario c, string waId)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        await new ProcessadorEventoEvolution(db, new EvolutionDeTeste().Cliente(), Relogio,
                NullLogger<ProcessadorEventoEvolution>.Instance)
            .ProcessarAsync(PayloadEvolution.Midia(c.Qr.InstanceName, JidPaciente, waId, "image/jpeg", "o exame"), default);
        return await db.Mensagens.IgnoreQueryFilters()
            .Where(m => m.ClinicaId == c.Clinica.Id && m.WaMessageId == waId).Select(m => m.Id).SingleAsync();
    }

    /// <summary>Rodadas até a fila esvaziar (o banco é compartilhado: outras mídias pendentes passam junto).</summary>
    private static async Task RodarAsync(MidiaDeTeste canal)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var baixador = new BaixadorMidias(db, canal, Disco, Opcoes, Relogio, NullLogger<BaixadorMidias>.Instance);
        while (await baixador.ProcessarLoteAsync(default) == BaixadorMidias.Lote) { }
    }

    private static async Task<ArquivoMidia> ArquivoAsync(long clinicaId, long mensagemId)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = clinicaId });
        return await db.Midias.SingleAsync(a => a.MensagemId == mensagemId);
    }

    [Fact]
    public async Task O_WEBHOOK_SO_ANOTA_E_A_RODADA_BAIXA_PARA_O_DISCO_PRIVADO_COM_RETENCAO()
    {
        var c = await CenarioAsync("MidBaixa");
        var mensagemId = await FotoRecebidaAsync(c, "FOTO-1");

        var pendente = await ArquivoAsync(c.Clinica.Id, mensagemId);
        Assert.Equal(EstadoMidia.Pendente, pendente.Estado);
        Assert.Null(pendente.Chave);

        var canal = new MidiaDeTeste { Entrega = () => new MidiaRecebida(Convert.ToBase64String(MidiaDeTeste.Jpeg), "image/jpeg", "foto.jpg") };
        await RodarAsync(canal);

        // A Evolution recebeu o nó `data` (a mensagem com a chave), e não o webhook inteiro.
        Assert.Contains(canal.JsonsRecebidos, j => j.Contains("\"FOTO-1\"") && !j.Contains("messages.upsert"));

        var a = await ArquivoAsync(c.Clinica.Id, mensagemId);
        Assert.Equal(EstadoMidia.Baixada, a.Estado);
        Assert.Equal("image/jpeg", a.Mime);
        Assert.Equal(MidiaDeTeste.Jpeg.Length, a.TamanhoBytes);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(MidiaDeTeste.Jpeg)).ToLowerInvariant(), a.Sha256);
        Assert.Matches($"^{c.Clinica.Id}/\\d{{4}}/\\d{{2}}/[0-9a-f]{{32}}$", a.Chave!);   // sem nome nem extensão
        Assert.InRange(a.ExpiraEm!.Value - a.BaixadaEm!.Value, TimeSpan.FromDays(30) - TimeSpan.FromSeconds(1), TimeSpan.FromDays(30) + TimeSpan.FromSeconds(1));

        await using var conteudo = Disco.Abrir(c.Clinica.Id, a.Chave!)!;
        using var copia = new MemoryStream();
        await conteudo.CopyToAsync(copia);
        Assert.Equal(MidiaDeTeste.Jpeg, copia.ToArray());
    }

    [Fact]
    public async Task O_TIPO_E_O_DO_CONTEUDO_E_NAO_O_ANUNCIADO()
    {
        var c = await CenarioAsync("MidTipo");
        var mensagemId = await FotoRecebidaAsync(c, "EXE-1");

        // Anunciado como JPEG, mas é um executável do Windows.
        byte[] executavel = [(byte)'M', (byte)'Z', 0x90, 0x00, 0x03, 0x00];
        await RodarAsync(new MidiaDeTeste { Entrega = () => new MidiaRecebida(Convert.ToBase64String(executavel), "image/jpeg", "foto.jpg") });

        var a = await ArquivoAsync(c.Clinica.Id, mensagemId);
        Assert.Equal(EstadoMidia.Recusada, a.Estado);
        Assert.Equal(ValidadorMidia.TipoNaoPermitido, a.Erro);
        Assert.Null(a.Chave);
    }

    [Fact]
    public async Task ACIMA_DO_LIMITE_E_RECUSADA_SEM_IR_PARA_O_DISCO()
    {
        var c = await CenarioAsync("MidGrande");
        var mensagemId = await FotoRecebidaAsync(c, "GRANDE-1");

        var grande = new byte[ValidadorMidia.TamanhoMaximoBytes + 1];
        MidiaDeTeste.Jpeg.CopyTo(grande, 0);
        await RodarAsync(new MidiaDeTeste { Entrega = () => new MidiaRecebida(Convert.ToBase64String(grande), "image/jpeg", null) });

        var a = await ArquivoAsync(c.Clinica.Id, mensagemId);
        Assert.Equal(EstadoMidia.Recusada, a.Estado);
        Assert.Contains("acima do limite de 16 MB", a.Erro);
        Assert.Null(a.Chave);
    }

    [Fact]
    public async Task FALHA_VOLTA_PARA_A_FILA_COM_ESPERA_E_DESISTE_NA_TERCEIRA()
    {
        var c = await CenarioAsync("MidFalha");
        var mensagemId = await FotoRecebidaAsync(c, "FALHA-1");
        var semEntrega = new MidiaDeTeste();

        await RodarAsync(semEntrega);
        var primeira = await ArquivoAsync(c.Clinica.Id, mensagemId);
        Assert.Equal(EstadoMidia.Pendente, primeira.Estado);
        Assert.Equal(1, primeira.Tentativas);
        Assert.True(primeira.ProximaTentativaEm > DateTime.UtcNow);   // espera antes de tentar de novo
        Assert.Equal(BaixadorMidias.NaoEntregou, primeira.Erro);

        // Uma rodada agora não a pega: ainda está esperando.
        await RodarAsync(semEntrega);
        Assert.Equal(1, (await ArquivoAsync(c.Clinica.Id, mensagemId)).Tentativas);

        for (var i = 0; i < 2; i++)
        {
            await AdiantarAsync(c.Clinica.Id, mensagemId);
            await RodarAsync(semEntrega);
        }

        var desistiu = await ArquivoAsync(c.Clinica.Id, mensagemId);
        Assert.Equal(EstadoMidia.Falhou, desistiu.Estado);
        Assert.Equal(3, desistiu.Tentativas);
        Assert.Null(desistiu.ProximaTentativaEm);
    }

    private static async Task AdiantarAsync(long clinicaId, long mensagemId)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        await db.Midias.IgnoreQueryFilters().Where(a => a.ClinicaId == clinicaId && a.MensagemId == mensagemId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ProximaTentativaEm, DateTime.UtcNow.AddSeconds(-1)));
    }

    [Fact]
    public async Task A_RETENCAO_TIRA_O_ARQUIVO_DO_DISCO_E_REGISTRA_QUANDO()
    {
        var c = await CenarioAsync("MidRetencao");
        var mensagemId = await FotoRecebidaAsync(c, "RET-1");
        await RodarAsync(new MidiaDeTeste { Entrega = () => new MidiaRecebida(Convert.ToBase64String(MidiaDeTeste.Jpeg), "image/jpeg", null) });
        var chave = (await ArquivoAsync(c.Clinica.Id, mensagemId)).Chave!;

        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            await db.Midias.IgnoreQueryFilters().Where(a => a.ClinicaId == c.Clinica.Id && a.MensagemId == mensagemId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.ExpiraEm, DateTime.UtcNow.AddMinutes(-1)));
            var baixador = new BaixadorMidias(db, new MidiaDeTeste(), Disco, Opcoes, Relogio, NullLogger<BaixadorMidias>.Instance);
            while (await baixador.LimparExpiradasAsync(default) == 100) { }
        }

        var a = await ArquivoAsync(c.Clinica.Id, mensagemId);
        Assert.Equal(EstadoMidia.Apagada, a.Estado);
        Assert.NotNull(a.ApagadaEm);
        Assert.Null(a.Chave);
        Assert.Null(Disco.Abrir(c.Clinica.Id, chave));
    }

    [Fact]
    public async Task O_DOWNLOAD_E_SO_DA_CLINICA_DO_LOGIN_E_FICA_NA_TRILHA()
    {
        var a = await CenarioAsync("MidIsoA");
        var b = await CenarioAsync("MidIsoB");
        var mensagemA = await FotoRecebidaAsync(a, "ISO-A");
        await RodarAsync(new MidiaDeTeste { Entrega = () => new MidiaRecebida(Convert.ToBase64String(MidiaDeTeste.Jpeg), "image/jpeg", null) });

        var ctxB = new ContextoMutavel { ClinicaId = b.Clinica.Id, UsuarioId = b.Clinica.Dono.Id };
        await using (var dbB = BancoTeste.NovoContexto(ctxB))
            await Assert.ThrowsAsync<NaoEncontradoException>(() =>
                new ServicoMidias(dbB, ctxB, Disco, Relogio).AbrirAsync(mensagemA, default));

        var ctxA = new ContextoMutavel { ClinicaId = a.Clinica.Id, UsuarioId = a.Clinica.Recepcionista.Id };
        await using var dbA = BancoTeste.NovoContexto(ctxA);
        var arquivo = await new ServicoMidias(dbA, ctxA, Disco, Relogio).AbrirAsync(mensagemA, default);
        await using (arquivo.Conteudo)
        {
            Assert.Equal("image/jpeg", arquivo.Mime);
            Assert.Equal($"anexo-{mensagemA}.jpg", arquivo.NomeArquivo);   // nunca o nome que o paciente mandou
        }
        Assert.True(await dbA.EventosAcesso.AnyAsync(e =>
            e.Acao == AcoesTrilha.MidiaBaixada && e.Alvo == $"mensagem:{mensagemA}" && e.UsuarioId == a.Clinica.Recepcionista.Id));
    }

    [Fact]
    public void A_CHAVE_ADULTERADA_OU_DE_OUTRA_CLINICA_NAO_ABRE_NADA()
    {
        Assert.Null(Disco.Abrir(1, "../../etc/passwd"));
        Assert.Null(Disco.Abrir(1, "1/2026/12/../../../segredo"));
        Assert.Null(Disco.Abrir(2, "1/2026/12/0123456789abcdef0123456789abcdef"));   // chave da clínica 1
    }

    [Fact]
    public async Task O_HISTORICO_DE_ANTES_DO_CAREIN_NAO_ENTRA_NA_FILA()
    {
        var c = await CenarioAsync("MidHist");
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var recepcao = new RecepcaoMensagem(db, Relogio, NullLogger.Instance);
        var id = await recepcao.ReceberAsync(c.Qr, new MensagemEntrante("HIST-1", "5584988887777", null, true,
            DateTime.UtcNow.AddMonths(-3), null, "Maria", null, "imageMessage", "{}",
            new MidiaAnunciada(TipoMidia.Imagem, "image/jpeg", null), Historico: true), default);

        Assert.NotNull(id);
        Assert.False(await db.Midias.IgnoreQueryFilters().AnyAsync(a => a.MensagemId == id));
    }

    [Fact]
    public async Task NA_API_OFICIAL_O_ANEXO_VEM_PELO_ID_DA_MIDIA_COM_O_TOKEN_DO_NUMERO()
    {
        var clinica = await Semente.ClinicaAsync("MidCloud");
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var oficial = new Conexao
        {
            ClinicaId = clinica.Id, Nome = "Oficial", Canal = CanalWhatsapp.CloudApi,
            InstanceName = $"cloud-{Guid.NewGuid():N}", PhoneNumberId = Guid.NewGuid().ToString("N"),
            WabaId = "waba-" + Guid.NewGuid().ToString("N")[..8],
            AccessTokenCifrado = CifraDeTeste.Cifra.Cifrar("token-de-teste", FinalidadeSegredo.AccessToken),
            AppSecretCifrado = CifraDeTeste.Cifra.Cifrar("segredo", FinalidadeSegredo.AppSecret),
            VerifyToken = Guid.NewGuid().ToString("N"), Status = StatusConexao.Conectado
        };
        db.Conexoes.Add(oficial);
        await db.SaveChangesAsync();

        var cloud = new CloudApiDeTeste { MidiaEntregue = MidiaDeTeste.Jpeg };
        var roteador = new RoteadorWhatsApp(db, new EvolutionDeTeste().Cliente(), cloud, CifraDeTeste.Cifra,
            new DireitoWhatsappOficialDaClinica(db));

        // Com o oficial FORA do plano: receber continua (só o envio é barrado).
        var mensagem = PayloadCloudApi.Midia("5584988887777", "wamid.FOTO", "image", "MEDIA-123", "image/jpeg");
        var midia = await roteador.ObterMidiaAsync(oficial.InstanceName, "wamid.FOTO", mensagem, default);

        Assert.Equal(["MEDIA-123"], cloud.MidiasPedidas);
        Assert.Equal(MidiaDeTeste.Jpeg, Convert.FromBase64String(midia!.Base64));
    }
}
