using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;
using CareIn.Infra.CloudApi;
using CareIn.Infra.Persistencia;
using CareIn.Infra.Servicos;
using CareIn.Infra.Whatsapp;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareIn.Tests.Integracao;

/// <summary>===================== O ONBOARDING DO NÚMERO (bloco 4) =====================
///
/// O `ServicoConexoes` de verdade, contra o banco, com o dono da clínica no contexto. A rede é de
/// mentira (Evolution e Graph API). O que o plano pede: o canal escolhido não troca; o oficial só
/// nasce com a chave do operador; desligado, só recebe e a tela de templates some; a clínica B não
/// enxerga nada da A; os segredos nunca voltam.
/// ===============================================================================</summary>
[Collection("banco")]
public sealed class ConexoesDbTests
{
    private static readonly TimeProvider Relogio = TimeProvider.System;

    private sealed class Mundo : IAsyncDisposable
    {
        public required CareInDbContext Db { get; init; }
        public required ServicoConexoes Servico { get; init; }
        public required EvolutionDeTeste Evolution { get; init; }
        public required CloudApiDeTeste Cloud { get; init; }
        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private static Mundo Como(Semente.ClinicaSemeada clinica, OpcoesMeta? meta = null)
    {
        var contexto = new ContextoMutavel { ClinicaId = clinica.Id, UsuarioId = clinica.Dono.Id, Papel = PapelUsuario.Dono };
        var db = BancoTeste.NovoContexto(contexto);
        var evolution = new EvolutionDeTeste();
        var cloud = new CloudApiDeTeste();
        var direitos = new DireitoWhatsappOficialDaClinica(db);
        var roteador = new RoteadorWhatsApp(db, evolution.Cliente(), cloud, CifraDeTeste.Cifra, direitos);
        var importacao = new ImportacaoDoApp(db, cloud, CifraDeTeste.Cifra, Relogio, NullLogger<ImportacaoDoApp>.Instance);
        var servico = new ServicoConexoes(db, roteador, contexto, Relogio, cloud, CifraDeTeste.Cifra, direitos, importacao,
            NullLogger<ServicoConexoes>.Instance, meta);
        return new Mundo { Db = db, Servico = servico, Evolution = evolution, Cloud = cloud };
    }

    private static async Task LigarOficialAsync(long clinicaId, bool liberado)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        await new ServicoCadastro(db, Relogio).AlterarWhatsappOficialAsync(clinicaId, liberado, "127.0.0.1", default);
    }

    private static NovaConexao Oficial(string nome = "Oficial") =>
        new(nome, "cloud_api", Random.Shared.NextInt64(10_000_000, 99_999_999).ToString(), "123456789",
            "token-secreto-de-teste", "app-secret-de-teste");

    [Fact]
    public async Task O_QR_NASCE_SEM_INSTANCIA_COM_NOME_DERIVADO_E_NA_TRILHA()
    {
        var c = await Semente.ClinicaAsync("ConQr");
        await using var m = Como(c);

        var id = await m.Servico.CriarAsync(new NovaConexao("Recepção"), default);

        var conexao = await m.Db.Conexoes.SingleAsync(x => x.Id == id);
        Assert.Equal(CanalWhatsapp.Evolution, conexao.Canal);
        Assert.Equal(StatusConexao.NaoCriada, conexao.Status);
        Assert.Equal($"carein-{c.Id}-{id}", conexao.InstanceName);
        Assert.True(await m.Db.EventosAcesso.AnyAsync(e => e.Acao == AcoesTrilha.ConexaoCriada && e.Alvo == $"conexao:{id}:evolution"));
    }

    [Fact]
    public async Task UM_NUMERO_COM_TOKEN_ILEGIVEL_NAO_IMPEDE_A_CONFERENCIA_DOS_OUTROS()
    {
        var c = await Semente.ClinicaAsync("ConConfIsola");
        await LigarOficialAsync(c.Id, true);
        await using var m = Como(c);

        // O ruim vem primeiro (a conferência anda por id): antes, ele derrubava a lista inteira.
        var ruim = await m.Servico.CriarAsync(Oficial("Ruim"), default);
        var bom = await m.Servico.CriarAsync(Oficial("Bom"), default);
        var linhaRuim = await m.Db.Conexoes.SingleAsync(x => x.Id == ruim);
        linhaRuim.AccessTokenCifrado = "isto-nao-e-um-segredo-cifrado";
        var linhaBoa = await m.Db.Conexoes.SingleAsync(x => x.Id == bom);
        linhaBoa.Status = StatusConexao.Desconectado;
        await m.Db.SaveChangesAsync();

        var lista = await m.Servico.ConferirAsync(default);

        var itemRuim = lista.Itens.Single(i => i.Id == ruim);
        Assert.Contains("Reconecte o número", itemRuim.Problema);
        Assert.Equal(("reconectar", false), (itemRuim.Situacao!.Codigo, itemRuim.Situacao.Envia));
        Assert.NotNull(itemRuim.Situacao.VerificadaEm);
        Assert.Equal("conectado", itemRuim.Status); // fica como estava: não se inventa queda
        var itemBom = lista.Itens.Single(i => i.Id == bom);
        Assert.Null(itemBom.Problema);
        Assert.Equal("conectado", itemBom.Status); // o bom foi conferido e corrigido
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Id });
        Assert.Equal(StatusConexao.Conectado, (await db.Conexoes.SingleAsync(x => x.Id == bom)).Status);
        // A lista do banco diz o MESMO que a conferência: não volta a "Funcionando" sozinha.
        var relida = (await m.Servico.ListarAsync(default)).Itens;
        Assert.Equal(itemRuim.Situacao, relida.Single(i => i.Id == ruim).Situacao);
        Assert.Equal("funcionando", relida.Single(i => i.Id == bom).Situacao!.Codigo);
    }

    [Fact]
    public async Task O_OFICIAL_SEM_A_CHAVE_DO_OPERADOR_E_RECUSADO_ANTES_DA_META()
    {
        var c = await Semente.ClinicaAsync("ConOfiNao");
        await using var m = Como(c);

        var ex = await Assert.ThrowsAsync<RecursoNaoLiberadoException>(() => m.Servico.CriarAsync(Oficial(), default));
        Assert.Equal(ServicoConexoes.OficialNaoLiberado, ex.Message);
        Assert.Empty(m.Cloud.Chamadas);
        Assert.False(await m.Db.Conexoes.AnyAsync());

        var lista = await m.Servico.ListarAsync(default);
        Assert.False(lista.OficialLiberado);
        Assert.False(lista.TemplatesVisiveis);
    }

    [Fact]
    public async Task O_OFICIAL_COM_A_CHAVE_NASCE_CONFERIDO_E_OS_SEGREDOS_NAO_VOLTAM()
    {
        var c = await Semente.ClinicaAsync("ConOfiSim");
        await LigarOficialAsync(c.Id, true);
        await using var m = Como(c);

        var id = await m.Servico.CriarAsync(Oficial(), default);

        Assert.Contains("assinar:123456789", m.Cloud.Chamadas);
        var conexao = await m.Db.Conexoes.SingleAsync(x => x.Id == id);
        Assert.Equal(CanalWhatsapp.CloudApi, conexao.Canal);
        Assert.Equal(StatusConexao.Conectado, conexao.Status);
        Assert.Equal($"cloud-{c.Id}-{id}", conexao.InstanceName);
        Assert.DoesNotContain("token-secreto-de-teste", conexao.AccessTokenCifrado);
        Assert.Equal("token-secreto-de-teste", CifraDeTeste.Cifra.Decifrar(conexao.AccessTokenCifrado!, FinalidadeSegredo.AccessToken));
        Assert.False(string.IsNullOrEmpty(conexao.VerifyToken));

        var lista = await m.Servico.ListarAsync(default);
        var item = Assert.Single(lista.Itens);
        Assert.True(item.TokenConfigurado);
        Assert.True(item.AppSecretConfigurado);
        Assert.False(item.SoRecebe);
        Assert.True(lista.TemplatesVisiveis);
        Assert.NotNull(item.Meta);
        Assert.DoesNotContain("token-secreto", System.Text.Json.JsonSerializer.Serialize(lista));
        Assert.DoesNotContain("app-secret-de-teste", System.Text.Json.JsonSerializer.Serialize(lista));
    }

    [Fact]
    public async Task DESLIGADO_DEPOIS_O_OFICIAL_SO_RECEBE_E_OS_TEMPLATES_SOMEM()
    {
        var c = await Semente.ClinicaAsync("ConOfiDesl");
        await LigarOficialAsync(c.Id, true);
        await using (var m = Como(c)) await m.Servico.CriarAsync(Oficial(), default);
        await LigarOficialAsync(c.Id, false);

        await using var depois = Como(c);
        var lista = await depois.Servico.ListarAsync(default);
        Assert.True(Assert.Single(lista.Itens).SoRecebe);
        Assert.False(lista.TemplatesVisiveis);
        Assert.Equal(OficialForaDoPlano.Motivo, lista.AvisoOficial);
        Assert.Null(lista.CadastroMeta);
    }

    [Fact]
    public async Task NOME_REPETIDO_SO_NA_CAIXA_E_RECUSADO_E_CANAL_DESCONHECIDO_TAMBEM()
    {
        var c = await Semente.ClinicaAsync("ConNome");
        await using var m = Como(c);
        await m.Servico.CriarAsync(new NovaConexao("Recepção"), default);

        var repetido = await Assert.ThrowsAsync<RegraDeNegocioException>(() => m.Servico.CriarAsync(new NovaConexao("RECEPÇÃO"), default));
        Assert.True(repetido.Conflito);
        await Assert.ThrowsAsync<RegraDeNegocioException>(() => m.Servico.CriarAsync(new NovaConexao("Outra", "telegram"), default));
    }

    [Fact]
    public async Task QR_NAO_SE_APLICA_AO_OFICIAL()
    {
        var c = await Semente.ClinicaAsync("ConQrOfi");
        await LigarOficialAsync(c.Id, true);
        await using var m = Como(c);
        var id = await m.Servico.CriarAsync(Oficial(), default);

        await Assert.ThrowsAsync<RegraDeNegocioException>(() => m.Servico.ConectarAsync(id, default));
        await Assert.ThrowsAsync<RegraDeNegocioException>(() => m.Servico.DesconectarAsync(id, default));
    }

    [Fact]
    public async Task NUMERO_COM_CONVERSA_NAO_SE_APAGA_E_SEM_CONVERSA_SAI_DO_PROVEDOR_PRIMEIRO()
    {
        var c = await Semente.ClinicaAsync("ConRemover");
        await using var m = Como(c);
        var comConversa = await m.Servico.CriarAsync(new NovaConexao("Com conversa"), default);
        var vazia = await m.Servico.CriarAsync(new NovaConexao("Vazia"), default);

        m.Db.Conversas.Add(new Conversa
        {
            ConexaoId = comConversa, TelefoneChave = "5584988887777", Telefone = "5584988887777",
            UltimaMensagemEm = DateTime.UtcNow, CriadoEm = DateTime.UtcNow
        });
        await m.Db.SaveChangesAsync();

        var lista = await m.Servico.ListarAsync(default);
        var travada = lista.Itens.Single(i => i.Id == comConversa);
        Assert.False(travada.PodeRemover);
        var recusa = await Assert.ThrowsAsync<RegraDeNegocioException>(() => m.Servico.RemoverAsync(comConversa, default));
        Assert.Equal(travada.MotivoNaoRemove, recusa.Message);

        await m.Servico.RemoverAsync(vazia, default);
        Assert.Contains(m.Evolution.Pedidos, p => p.Contains("/instance/delete/"));
        Assert.False(await m.Db.Conexoes.AnyAsync(x => x.Id == vazia));
        Assert.True(await m.Db.EventosAcesso.AnyAsync(e => e.Acao == AcoesTrilha.ConexaoRemovida && e.Alvo == $"conexao:{vazia}"));
    }

    [Fact]
    public async Task A_CLINICA_B_NAO_ALCANCA_A_CONEXAO_DA_A()
    {
        var a = await Semente.ClinicaAsync("ConIsoA");
        var b = await Semente.ClinicaAsync("ConIsoB");
        long daA;
        await using (var ma = Como(a)) daA = await ma.Servico.CriarAsync(new NovaConexao("Da A"), default);

        await using var mb = Como(b);
        Assert.Empty((await mb.Servico.ListarAsync(default)).Itens);
        await Assert.ThrowsAsync<NaoEncontradoException>(() => mb.Servico.RenomearAsync(daA, "Minha", default));
        await Assert.ThrowsAsync<NaoEncontradoException>(() => mb.Servico.RemoverAsync(daA, default));
        await Assert.ThrowsAsync<NaoEncontradoException>(() => mb.Servico.StatusAsync(daA, default));
        await Assert.ThrowsAsync<NaoEncontradoException>(() => mb.Servico.ConectarAsync(daA, default));
        await Assert.ThrowsAsync<NaoEncontradoException>(() => mb.Servico.EventosAsync(daA, default));
        await Assert.ThrowsAsync<NaoEncontradoException>(() => mb.Servico.MarcarEventosLidosAsync(daA, default));
        await Assert.ThrowsAsync<NaoEncontradoException>(() =>
            mb.Servico.AtualizarCredenciaisAsync(daA, new CredenciaisCloud("x", null), default));
    }

    [Fact]
    public async Task CREDENCIAL_NOVA_E_CONFERIDA_E_A_TRILHA_NAO_GUARDA_O_VALOR()
    {
        var c = await Semente.ClinicaAsync("ConCred");
        await LigarOficialAsync(c.Id, true);
        await using var m = Como(c);
        var id = await m.Servico.CriarAsync(Oficial(), default);

        // O token que não enxerga o número não substitui o que funcionava.
        m.Cloud.NumeroNaWaba = false;
        await Assert.ThrowsAsync<RegraDeNegocioException>(() =>
            m.Servico.AtualizarCredenciaisAsync(id, new CredenciaisCloud("token-ruim", null), default));
        var guardado = await m.Db.Conexoes.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Equal("token-secreto-de-teste", CifraDeTeste.Cifra.Decifrar(guardado.AccessTokenCifrado!, FinalidadeSegredo.AccessToken));

        m.Cloud.NumeroNaWaba = true;
        await m.Servico.AtualizarCredenciaisAsync(id, new CredenciaisCloud("token-novo-123", "secret-novo-456"), default);

        var trilha = await m.Db.EventosAcesso.Where(e => e.Acao == AcoesTrilha.ConexaoCredenciais).Select(e => e.Alvo).ToListAsync();
        Assert.Equal($"conexao:{id}:token+app_secret", Assert.Single(trilha));
        Assert.DoesNotContain(trilha, t => t!.Contains("token-novo") || t.Contains("secret-novo"));
    }

    [Fact]
    public async Task O_AVISO_CRITICO_DA_META_APARECE_NA_LISTA_E_NO_OPERADOR_ATE_SER_LIDO()
    {
        var c = await Semente.ClinicaAsync("ConAlerta");
        await LigarOficialAsync(c.Id, true);
        await using var m = Como(c);
        var id = await m.Servico.CriarAsync(Oficial(), default);

        m.Db.EventosConexao.Add(new EventoConexao
        {
            ConexaoId = id, Tipo = TipoEventoConexao.Restricao, Severidade = SeveridadeEvento.Critico,
            Titulo = "A Meta restringiu a conta", PayloadBruto = "{}", CriadoEm = DateTime.UtcNow
        });
        await m.Db.Conexoes.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.MensagensSoLid, 3));
        await m.Db.SaveChangesAsync();

        Assert.Equal("A Meta restringiu a conta", Assert.Single((await m.Servico.ListarAsync(default)).Itens).Meta!.Alerta);

        await using (var semClinica = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            var doOperador = await new AlertasWhatsappDoOperador(semClinica).LerAsync(default);
            Assert.Contains(doOperador.Criticos, a => a.ConexaoId == id && a.ClinicaId == c.Id);
            Assert.Contains(doOperador.SoLid, s => s.ConexaoId == id && s.Mensagens == 3);
        }

        await m.Servico.MarcarEventosLidosAsync(id, default);
        Assert.Null(Assert.Single((await m.Servico.ListarAsync(default)).Itens).Meta!.Alerta);
        await using (var semClinica = BancoTeste.NovoContexto(new ContextoMutavel()))
            Assert.DoesNotContain((await new AlertasWhatsappDoOperador(semClinica).LerAsync(default)).Criticos, a => a.ConexaoId == id);
    }

    [Fact]
    public async Task CONECTAR_PELA_META_SEM_A_CHAVE_NAO_GASTA_O_CODIGO()
    {
        var c = await Semente.ClinicaAsync("ConMetaNao");
        var meta = new OpcoesMeta { AppId = "123", AppSecret = "segredo-do-app", ConfigId = "456", VerifyToken = "vt" };
        await using var m = Como(c, meta);

        await Assert.ThrowsAsync<RecursoNaoLiberadoException>(() => m.Servico.ConectarPelaMetaAsync(
            new ConexaoPelaMeta("Oficial", "codigo-da-meta", "123456789", "987654321"), default));
        Assert.DoesNotContain("trocar-codigo", m.Cloud.Chamadas);
    }

    [Fact]
    public async Task CONECTAR_PELA_META_COM_A_CHAVE_REGISTRA_O_NUMERO_E_NASCE_SEM_SEGREDO_PROPRIO()
    {
        var c = await Semente.ClinicaAsync("ConMetaSim");
        await LigarOficialAsync(c.Id, true);
        var meta = new OpcoesMeta { AppId = "123", AppSecret = "segredo-do-app", ConfigId = "456", VerifyToken = "vt" };
        await using var m = Como(c, meta);
        var pnid = Random.Shared.NextInt64(10_000_000, 99_999_999).ToString();

        var id = await m.Servico.ConectarPelaMetaAsync(new ConexaoPelaMeta("Pela Meta", "codigo-da-meta", "123456789", pnid), default);

        Assert.Contains("trocar-codigo", m.Cloud.Chamadas);
        Assert.Contains("registrar:" + pnid, m.Cloud.Chamadas);
        var conexao = await m.Db.Conexoes.SingleAsync(x => x.Id == id);
        Assert.True(conexao.ViaMeta);
        Assert.Null(conexao.AppSecretCifrado);
        Assert.Null(conexao.VerifyToken);
        Assert.NotNull((await m.Servico.ListarAsync(default)).CadastroMeta);
    }

    // ==================================================================== teto de números (Muse)

    [Fact]
    public async Task O_TETO_PADRAO_E_5_E_O_SEXTO_E_RECUSADO_ANTES_DA_META()
    {
        var c = await Semente.ClinicaAsync("ConTeto");
        await LigarOficialAsync(c.Id, true);
        await using var m = Como(c);
        for (var i = 1; i <= 5; i++) await m.Servico.CriarAsync(new NovaConexao($"Número {i}"), default);

        var lista = await m.Servico.ListarAsync(default);
        Assert.Equal(5, lista.Limite);
        Assert.Equal(5, lista.EmUso);
        Assert.False(lista.PodeAdicionar);

        var qr = await Assert.ThrowsAsync<RegraDeNegocioException>(() => m.Servico.CriarAsync(new NovaConexao("Sexto"), default));
        Assert.True(qr.Conflito);
        Assert.Equal(ServicoConexoes.SemVaga, qr.Message);
        await Assert.ThrowsAsync<RegraDeNegocioException>(() => m.Servico.CriarAsync(Oficial("Sexto oficial"), default));
        Assert.Empty(m.Cloud.Chamadas);
        Assert.Equal(5, await m.Db.Conexoes.CountAsync());
    }

    [Fact]
    public async Task CONECTAR_PELA_META_SEM_VAGA_NAO_GASTA_O_CODIGO()
    {
        var c = await Semente.ClinicaAsync("ConTetoMeta");
        await LigarOficialAsync(c.Id, true);
        await AlterarLimiteAsync(c.Id, 1);
        var meta = new OpcoesMeta { AppId = "123", AppSecret = "segredo-do-app", ConfigId = "456", VerifyToken = "vt" };
        await using var m = Como(c, meta);
        await m.Servico.CriarAsync(new NovaConexao("Único"), default);

        await Assert.ThrowsAsync<RegraDeNegocioException>(() => m.Servico.ConectarPelaMetaAsync(
            new ConexaoPelaMeta("Pela Meta", "codigo-da-meta", "123456789", "987654321"), default));
        Assert.DoesNotContain("trocar-codigo", m.Cloud.Chamadas);
    }

    [Fact]
    public async Task SO_O_OPERADOR_MUDA_O_TETO_E_NAO_ABAIXO_DO_QUE_JA_SE_USA()
    {
        var c = await Semente.ClinicaAsync("ConTetoOp");
        await using (var m = Como(c))
        {
            await m.Servico.CriarAsync(new NovaConexao("Um"), default);
            await m.Servico.CriarAsync(new NovaConexao("Dois"), default);
        }

        var abaixo = await Assert.ThrowsAsync<RegraDeNegocioException>(() => AlterarLimiteAsync(c.Id, 1));
        Assert.True(abaixo.Conflito);
        await Assert.ThrowsAsync<RegraDeNegocioException>(() => AlterarLimiteAsync(c.Id, 0));
        await Assert.ThrowsAsync<RegraDeNegocioException>(() => AlterarLimiteAsync(c.Id, Clinica.LimiteConexoesMaximo + 1));
        await Assert.ThrowsAsync<NaoEncontradoException>(() => AlterarLimiteAsync(long.MaxValue, 6));

        var novo = await AlterarLimiteAsync(c.Id, 7);
        Assert.Equal(7, novo.Limite);
        Assert.Equal(2, novo.EmUso);

        await using var depois = Como(c);
        Assert.Equal(7, (await depois.Servico.ListarAsync(default)).Limite);
        Assert.True(await depois.Db.EventosAcesso.AnyAsync(e =>
            e.Acao == AcoesTrilha.LimiteConexoesAlterado && e.Alvo == "limite_conexoes:5->7;motivo:teste"));
    }

    private static async Task<LimiteConexoesDaClinica> AlterarLimiteAsync(long clinicaId, int limite)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        return await new ServicoCadastro(db, Relogio).AlterarLimiteConexoesAsync(clinicaId, new(limite, Motivo: "teste"), "127.0.0.1", default);
    }
}
