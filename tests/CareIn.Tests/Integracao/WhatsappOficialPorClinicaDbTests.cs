using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Servicos;
using CareIn.Infra.Whatsapp;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Integracao;

/// <summary>===================== O OFICIAL LIBERADO, POR CLÍNICA (decisão do Muse) =====================
///
/// A chave nasce DESLIGADA e só o operador a liga. Desligada: o número oficial não envia — nem pelo
/// roteador (a última barreira), nem pela automática. Ligada: envia. O QR da mesma clínica nunca é
/// afetado. O roteador e a saída automática são os de verdade, contra o banco; só a rede é de mentira.
/// ==============================================================================================</summary>
[Collection("banco")]
public sealed class WhatsappOficialPorClinicaDbTests
{
    private const string Paciente = "5584988887777";
    private static readonly TimeProvider Relogio = TimeProvider.System;

    private sealed record Cenario(long ClinicaId, Conexao Qr, Conexao Oficial, ModeloMensagem Modelo);

    private static async Task<Cenario> CenarioAsync(string marca)
    {
        var clinica = await Semente.ClinicaAsync(marca);
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());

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
            AppSecretCifrado = CifraDeTeste.Cifra.Cifrar("segredo-de-teste", FinalidadeSegredo.AppSecret),
            VerifyToken = Guid.NewGuid().ToString("N"), Status = StatusConexao.Conectado
        };
        db.Conexoes.AddRange(qr, oficial);
        await db.SaveChangesAsync();

        var modelo = new ModeloMensagem
        {
            ClinicaId = clinica.Id, ConexaoId = oficial.Id, WabaId = oficial.WabaId!, Nome = "lembrete_consulta",
            Corpo = "Olá {{nome}}, sua consulta na {{clinica}} é {{data}} às {{hora}}. Até lá!",
            Variaveis = ["nome", "clinica", "data", "hora"], Status = StatusModelo.Aprovado
        };
        db.ModelosMensagem.Add(modelo);
        await db.SaveChangesAsync();
        return new Cenario(clinica.Id, qr, oficial, modelo);
    }

    private static async Task LigarAsync(long clinicaId, bool liberado)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        await new ServicoCadastro(db, Relogio).AlterarWhatsappOficialAsync(clinicaId, liberado, "127.0.0.1", default);
    }

    private static RoteadorWhatsApp Roteador(
        CareIn.Infra.Persistencia.CareInDbContext db, EvolutionDeTeste evolution, CloudApiDeTeste cloud) =>
        new(db, evolution.Cliente(), cloud, CifraDeTeste.Cifra, new DireitoWhatsappOficialDaClinica(db));

    [Fact]
    public async Task A_CHAVE_NASCE_DESLIGADA()
    {
        var c = await CenarioAsync("OfiPadrao");
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());

        Assert.False(await new DireitoWhatsappOficialDaClinica(db).LiberadoAsync(c.ClinicaId, default));
        Assert.False(await db.Clinicas.IgnoreQueryFilters().Where(x => x.Id == c.ClinicaId)
            .Select(x => x.WhatsappOficialLiberado).SingleAsync());
    }

    [Fact]
    public async Task OFICIAL_DESLIGADO_NAO_ENVIA_E_NADA_CHEGA_A_META()
    {
        var c = await CenarioAsync("OfiDesl");
        var evolution = new EvolutionDeTeste();
        var cloud = new CloudApiDeTeste();
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var roteador = Roteador(db, evolution, cloud);

        var texto = await Assert.ThrowsAsync<IntegracaoWhatsAppException>(() =>
            roteador.EnviarTextoAsync(c.Oficial.InstanceName, Paciente, "Olá!", default));
        Assert.Equal(OficialForaDoPlano.Motivo, texto.Message);

        var modelo = new ModeloParaEnvio("lembrete_consulta", "pt_BR", ["Maria", "Clínica", "18/03/2026", "14:30"]);
        await Assert.ThrowsAsync<IntegracaoWhatsAppException>(() =>
            roteador.EnviarModeloAsync(c.Oficial.InstanceName, Paciente, modelo, default));
        await Assert.ThrowsAsync<IntegracaoWhatsAppException>(() =>
            roteador.EnviarMidiaAsync(c.Oficial.InstanceName, Paciente, Convert.ToBase64String([1, 2, 3]),
                "document", "application/pdf", "a.pdf", null, default));

        Assert.Empty(cloud.Envios);

        // Recebe e lê: marcar como lida não é envio.
        await roteador.MarcarComoLidaAsync(c.Oficial.InstanceName, "wamid.X", default);
    }

    [Fact]
    public async Task OFICIAL_LIGADO_ENVIA_E_DESLIGAR_VALE_NO_ENVIO_SEGUINTE()
    {
        var c = await CenarioAsync("OfiLig");
        await LigarAsync(c.ClinicaId, true);
        var evolution = new EvolutionDeTeste();
        var cloud = new CloudApiDeTeste();
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var roteador = Roteador(db, evolution, cloud);

        Assert.Equal("wamid.TEXTO", await roteador.EnviarTextoAsync(c.Oficial.InstanceName, Paciente, "Olá!", default));
        var modelo = new ModeloParaEnvio("lembrete_consulta", "pt_BR", ["Maria", "Clínica", "18/03/2026", "14:30"]);
        Assert.Equal("wamid.MODELO", await roteador.EnviarModeloAsync(c.Oficial.InstanceName, Paciente, modelo, default));
        Assert.Equal(2, cloud.Envios.Count);
        Assert.All(cloud.Envios, e => Assert.Equal(c.Oficial.PhoneNumberId, e.PhoneNumberId));
        Assert.Equal(0, evolution.Envios);

        // Lido AO VIVO: o operador desliga, e o próximo envio já não sai.
        await LigarAsync(c.ClinicaId, false);
        await Assert.ThrowsAsync<IntegracaoWhatsAppException>(() =>
            roteador.EnviarTextoAsync(c.Oficial.InstanceName, Paciente, "De novo", default));
        Assert.Equal(2, cloud.Envios.Count);
    }

    [Fact]
    public async Task O_QR_NAO_E_AFETADO_PELA_CHAVE()
    {
        var c = await CenarioAsync("OfiQr");
        var evolution = new EvolutionDeTeste();
        var cloud = new CloudApiDeTeste();
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var roteador = Roteador(db, evolution, cloud);

        // Desligada: o QR envia.
        Assert.Equal("EVO-1", await roteador.EnviarTextoAsync(c.Qr.InstanceName, Paciente, "Olá!", default));

        // Ligada: o QR continua igual, e nada vai para a Meta.
        await LigarAsync(c.ClinicaId, true);
        Assert.Equal("EVO-1", await roteador.EnviarTextoAsync(c.Qr.InstanceName, Paciente, "Olá de novo", default));

        Assert.Equal(2, evolution.Envios);
        Assert.Empty(cloud.Envios);
    }

    [Fact]
    public async Task A_CHAVE_DE_UMA_CLINICA_NAO_LIBERA_A_OUTRA()
    {
        var a = await CenarioAsync("OfiA");
        var b = await CenarioAsync("OfiB");
        await LigarAsync(a.ClinicaId, true);
        var cloud = new CloudApiDeTeste();
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var roteador = Roteador(db, new EvolutionDeTeste(), cloud);

        await roteador.EnviarTextoAsync(a.Oficial.InstanceName, Paciente, "Da A", default);
        await Assert.ThrowsAsync<IntegracaoWhatsAppException>(() =>
            roteador.EnviarTextoAsync(b.Oficial.InstanceName, Paciente, "Da B", default));
        Assert.Single(cloud.Envios);
    }

    // ==================================================================== a automática

    private static PedidoAutomatico Pedido(Cenario c, Conexao conexao, DateTime? ultimaEntrada, long? modeloId) => new(
        c.ClinicaId, conexao.Id, "(84) 98888-7777", ultimaEntrada, modeloId, "o lembrete",
        new DadosDoModelo("Maria da Silva", "Clínica Teste", null, new DateTime(2026, 3, 18, 14, 30, 0)));

    private static async Task<SaidaAutomatica> DecidirAsync(PedidoAutomatico pedido)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        return await new SaidaDaAutomatica(db, Relogio, new DireitoWhatsappOficialDaClinica(db)).DecidirAsync(pedido, default);
    }

    [Fact]
    public async Task A_AUTOMATICA_PELO_OFICIAL_SO_SAI_COM_A_CHAVE_LIGADA()
    {
        var c = await CenarioAsync("AutoOfi");
        var agora = DateTime.UtcNow;

        var desligada = await DecidirAsync(Pedido(c, c.Oficial, agora.AddHours(-1), c.Modelo.Id));
        Assert.True(desligada.Descartada);
        Assert.Equal(OficialForaDoPlano.Motivo, desligada.Motivo);

        await LigarAsync(c.ClinicaId, true);

        // Janela aberta: texto livre.
        Assert.Same(SaidaAutomatica.TextoLivre, await DecidirAsync(Pedido(c, c.Oficial, agora.AddHours(-1), c.Modelo.Id)));

        // Janela fechada: o template aprovado, preenchido para a paciente.
        var porModelo = await DecidirAsync(Pedido(c, c.Oficial, agora.AddDays(-3), c.Modelo.Id));
        Assert.False(porModelo.Descartada);
        Assert.Equal(c.Modelo.Id, porModelo.ModeloId);
        Assert.Equal(["Maria", "Clínica Teste", "18/03/2026", "14:30"], porModelo.Modelo!.Parametros);
        Assert.Equal("Olá Maria, sua consulta na Clínica Teste é 18/03/2026 às 14:30. Até lá!", porModelo.Texto);

        // Janela fechada sem template: não sai, e diz por quê.
        var semModelo = await DecidirAsync(Pedido(c, c.Oficial, agora.AddDays(-3), null));
        Assert.True(semModelo.Descartada);
        Assert.Contains("o lembrete", semModelo.Motivo);
    }

    [Fact]
    public async Task A_AUTOMATICA_PELO_QR_SAI_COM_A_CHAVE_DESLIGADA_E_SEM_JANELA()
    {
        var c = await CenarioAsync("AutoQr");

        Assert.Same(SaidaAutomatica.TextoLivre, await DecidirAsync(Pedido(c, c.Qr, null, null)));
        Assert.Same(SaidaAutomatica.TextoLivre, await DecidirAsync(Pedido(c, c.Qr, DateTime.UtcNow.AddDays(-30), null)));
    }

    [Fact]
    public async Task O_OPT_OUT_BARRA_A_AUTOMATICA_NOS_DOIS_CANAIS()
    {
        var c = await CenarioAsync("AutoOpt");
        await LigarAsync(c.ClinicaId, true);
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            // Cadastrado SEM o nono dígito; o pedido vem com ele.
            db.NumerosListaNegra.Add(new NumeroListaNegra
            {
                ClinicaId = c.ClinicaId, Telefone = "558488887777", TelefoneChave = CanonicalizadorTelefone.Chave("558488887777")
            });
            await db.SaveChangesAsync();
        }

        var pelaQr = await DecidirAsync(Pedido(c, c.Qr, null, null));
        var peloOficial = await DecidirAsync(Pedido(c, c.Oficial, DateTime.UtcNow, c.Modelo.Id));
        Assert.Equal(SaidaDaAutomatica.PediuParaNaoReceber, pelaQr.Motivo);
        Assert.Equal(SaidaDaAutomatica.PediuParaNaoReceber, peloOficial.Motivo);
    }

    [Fact]
    public async Task CLINICA_BLOQUEADA_PELO_OPERADOR_NAO_SOLTA_AUTOMATICA_EM_CANAL_NENHUM()
    {
        var c = await CenarioAsync("AutoBloq");
        await LigarAsync(c.ClinicaId, true);
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            await db.Clinicas.IgnoreQueryFilters().Where(x => x.Id == c.ClinicaId)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Ativa, false));

        var pelaQr = await DecidirAsync(Pedido(c, c.Qr, null, null));
        var peloOficial = await DecidirAsync(Pedido(c, c.Oficial, DateTime.UtcNow, c.Modelo.Id));
        Assert.Equal(SaidaDaAutomatica.ClinicaBloqueada, pelaQr.Motivo);
        Assert.Equal(SaidaDaAutomatica.ClinicaBloqueada, peloOficial.Motivo);
    }

    [Fact]
    public async Task A_TROCA_DA_CHAVE_FICA_NA_TRILHA_DA_CLINICA()
    {
        var c = await CenarioAsync("OfiTrilha");
        await LigarAsync(c.ClinicaId, true);
        await LigarAsync(c.ClinicaId, true);   // repetir não muda nada nem grava de novo
        await LigarAsync(c.ClinicaId, false);

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.ClinicaId });
        var alvos = await db.EventosAcesso.Where(e => e.Acao == AcoesTrilha.WhatsappOficialAlterado)
            .OrderBy(e => e.Id).Select(e => e.Alvo).ToListAsync();
        Assert.Equal(["whatsapp_oficial:ligado", "whatsapp_oficial:desligado"], alvos);

        await using var semCtx = BancoTeste.NovoContexto(new ContextoMutavel());
        await Assert.ThrowsAsync<NaoEncontradoException>(() =>
            new ServicoCadastro(semCtx, Relogio).AlterarWhatsappOficialAsync(long.MaxValue, true, null, default));
    }

    // ==================================================================== plano (Fase 4, bloco 5)
    [Fact]
    public async Task PILOTO_VENCIDO_PARA_O_AUTOMATICO_E_PRORROGAR_VOLTA_NA_HORA()
    {
        var c = await CenarioAsync("PlanoVenc");
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            await db.AssinaturasClinica.IgnoreQueryFilters().Where(a => a.ClinicaId == c.ClinicaId)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.PilotoAte, DateTime.UtcNow.AddMinutes(-1)));

        Assert.Equal(CareIn.Core.Planos.VigenciaDoPlano.SemEnvioAutomatico, (await DecidirAsync(Pedido(c, c.Qr, null, null))).Motivo);

        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            await db.AssinaturasClinica.IgnoreQueryFilters().Where(a => a.ClinicaId == c.ClinicaId)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.PilotoAte, DateTime.UtcNow.AddDays(30)));
        Assert.False((await DecidirAsync(Pedido(c, c.Qr, null, null))).Descartada);
    }

    [Fact]
    public async Task O_OFICIAL_DERIVA_DO_PLANO_E_A_LIBERACAO_DO_OPERADOR_CONTINUA_VALENDO()
    {
        var c = await CenarioAsync("PlanoOfi");
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var direito = new DireitoWhatsappOficialDaClinica(db);
        Assert.False(await direito.LiberadoAsync(c.ClinicaId, default));   // o piloto não traz o oficial

        var plano = new Plano
        {
            Codigo = "com-oficial-" + Guid.NewGuid().ToString("N")[..8], Nome = "Com oficial " + Guid.NewGuid().ToString("N")[..8],
            WhatsappOficial = true, LimiteConexoes = 5, CriadoEm = DateTime.UtcNow, AtualizadoEm = DateTime.UtcNow
        };
        db.Planos.Add(plano);
        await db.SaveChangesAsync();
        await db.AssinaturasClinica.IgnoreQueryFilters().Where(a => a.ClinicaId == c.ClinicaId)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.PlanoId, plano.Id));
        Assert.True(await direito.LiberadoAsync(c.ClinicaId, default));

        // Fora do plano, a liberação individual do operador ainda libera.
        var piloto = await db.Planos.Where(p => p.Codigo == Plano.CodigoPiloto).Select(p => p.Id).SingleAsync();
        await db.AssinaturasClinica.IgnoreQueryFilters().Where(a => a.ClinicaId == c.ClinicaId)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.PlanoId, piloto));
        Assert.False(await direito.LiberadoAsync(c.ClinicaId, default));
        await LigarAsync(c.ClinicaId, true);
        Assert.True(await direito.LiberadoAsync(c.ClinicaId, default));
    }
}
