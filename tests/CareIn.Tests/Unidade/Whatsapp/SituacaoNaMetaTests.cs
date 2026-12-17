using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;
using CareIn.Infra.CloudApi;

namespace CareIn.Tests.Unidade.Whatsapp;

/// <summary>A SITUACAO DO NUMERO OFICIAL NA META (INT-XX): o que cada aviso significa, a severidade,
/// os textos — e os leitores, que aceitam as variacoes da documentacao da Meta.</summary>
public class SituacaoNaMetaTests
{
    // ==================================================================== qualidade e severidade
    [Theory]
    [InlineData("GREEN", QualidadeMeta.Verde)]
    [InlineData("yellow", QualidadeMeta.Amarelo)]
    [InlineData("RED", QualidadeMeta.Vermelho)]
    [InlineData("UNKNOWN", QualidadeMeta.Desconhecida)]
    [InlineData("ROXO", QualidadeMeta.Desconhecida)]
    public void A_COR_DA_META_VIRA_A_QUALIDADE(string meta, QualidadeMeta esperada) =>
        Assert.Equal(esperada, SituacaoNaMeta.QualidadeDe(meta));

    [Fact]
    public void SEM_COR_NAO_HA_QUALIDADE_INVENTADA() => Assert.Null(SituacaoNaMeta.QualidadeDe("  "));

    [Fact]
    public void A_SEVERIDADE_SEGUE_A_COR()
    {
        Assert.Equal(SeveridadeEvento.Info, SituacaoNaMeta.SeveridadeDa(QualidadeMeta.Verde));
        Assert.Equal(SeveridadeEvento.Atencao, SituacaoNaMeta.SeveridadeDa(QualidadeMeta.Amarelo));
        Assert.Equal(SeveridadeEvento.Critico, SituacaoNaMeta.SeveridadeDa(QualidadeMeta.Vermelho));
        Assert.Equal(SeveridadeEvento.Critico, SituacaoNaMeta.SeveridadeDa(QualidadeMeta.Verde, sinalizado: true));
        Assert.Equal(SeveridadeEvento.Atencao, SituacaoNaMeta.SeveridadeDa(QualidadeMeta.Verde, limiteCaiu: true));
    }

    // ==================================================================== o numero
    [Fact]
    public void SINALIZADO_SEM_A_LEITURA_DA_META_VALE_VERMELHO_E_E_CRITICO()
    {
        var (cor, sinalizado, evento) = SituacaoNaMeta.Numero(
            new AvisoQualidadeNumero("5584912345678", "FLAGGED", "TIER_1K"), lida: null);

        Assert.Equal(QualidadeMeta.Vermelho, cor);
        Assert.True(sinalizado);
        Assert.Equal(SeveridadeEvento.Critico, evento.Severidade);
        Assert.Equal(TipoEventoConexao.Qualidade, evento.Tipo);
        Assert.Contains("sinalizou", evento.Titulo);
    }

    [Fact]
    public void A_COR_LIDA_NA_META_MANDA_E_A_SINALIZACAO_SAI()
    {
        var (cor, sinalizado, evento) = SituacaoNaMeta.Numero(
            new AvisoQualidadeNumero("5584912345678", "UNFLAGGED", null), QualidadeMeta.Verde);

        Assert.Equal(QualidadeMeta.Verde, cor);
        Assert.False(sinalizado);
        Assert.Equal(SeveridadeEvento.Info, evento.Severidade);
    }

    [Fact]
    public void QUEDA_DE_LIMITE_E_ATENCAO_E_DIZ_O_LIMITE_NOVO()
    {
        var (_, sinalizado, evento) = SituacaoNaMeta.Numero(
            new AvisoQualidadeNumero("5584912345678", "DOWNGRADE", "TIER_250"), QualidadeMeta.Verde);

        Assert.Null(sinalizado);
        Assert.Equal(TipoEventoConexao.Limite, evento.Tipo);
        Assert.Equal(SeveridadeEvento.Atencao, evento.Severidade);
        Assert.Equal("A Meta reduziu o limite de envio do número para 250 conversas iniciadas por dia", evento.Titulo);
    }

    // ==================================================================== o template
    [Fact]
    public void O_TEMPLATE_QUE_CAI_PARA_VERMELHO_E_CRITICO()
    {
        var (cor, evento) = SituacaoNaMeta.Modelo(
            new AvisoQualidadeModelo("123", "retomada", "pt_BR", "RED", "GREEN"));

        Assert.Equal(QualidadeMeta.Vermelho, cor);
        Assert.Equal(SeveridadeEvento.Critico, evento.Severidade);
        Assert.Equal("A qualidade do template retomada (pt_BR) caiu para baixa", evento.Titulo);
    }

    [Fact]
    public void O_TEMPLATE_QUE_SOBE_E_INFORMATIVO()
    {
        var (_, evento) = SituacaoNaMeta.Modelo(new AvisoQualidadeModelo("1", "retomada", null, "GREEN", "YELLOW"));

        Assert.Equal(SeveridadeEvento.Info, evento.Severidade);
        Assert.Equal("A qualidade do template retomada subiu para alta", evento.Titulo);
    }

    // ==================================================================== a conta
    [Fact]
    public void A_RESTRICAO_DIZ_O_QUE_FOI_RESTRITO_E_E_CRITICA()
    {
        var m = SituacaoNaMeta.Conta(new AvisoConta("ACCOUNT_RESTRICTION", null, null,
            [new RestricaoConta("RESTRICTED_BIZ_INITIATED_MESSAGING", null)], null))!;

        Assert.Equal(StatusWaba.Restrita, m.Status);
        Assert.Equal("A conta não pode iniciar conversas, só responder.", m.Motivo);
        Assert.Equal(SeveridadeEvento.Critico, m.Evento.Severidade);
        Assert.False(m.Banir);
    }

    [Fact]
    public void A_RESTRICAO_SEM_LISTA_E_A_RESTRICAO_RETIRADA()
    {
        var m = SituacaoNaMeta.Conta(new AvisoConta("ACCOUNT_RESTRICTION", null, null, [], null))!;

        Assert.Equal(StatusWaba.Ativa, m.Status);
        Assert.True(m.LimparMotivo);
        Assert.Equal(SeveridadeEvento.Info, m.Evento.Severidade);
    }

    [Theory]
    [InlineData("DISABLED_UPDATE", "DISABLE")]
    [InlineData("ACCOUNT_DELETED", null)]
    public void DESATIVADA_OU_APAGADA_BANE_A_CONEXAO(string evento, string? estado)
    {
        var m = SituacaoNaMeta.Conta(new AvisoConta(evento, estado, null, [], null))!;

        Assert.Equal(StatusWaba.Banida, m.Status);
        Assert.True(m.Banir);
        Assert.Equal(SeveridadeEvento.Critico, m.Evento.Severidade);
    }

    [Fact]
    public void A_REATIVACAO_TIRA_O_BANIMENTO()
    {
        var m = SituacaoNaMeta.Conta(new AvisoConta("DISABLED_UPDATE", "REINSTATE", null, [], null))!;

        Assert.Equal(StatusWaba.Ativa, m.Status);
        Assert.True(m.Reativar);
        Assert.Equal(SeveridadeEvento.Info, m.Evento.Severidade);
    }

    [Theory]
    [InlineData("PARTNER_ADDED")]
    [InlineData("VERIFIED_ACCOUNT")]
    [InlineData("")]
    public void O_AVISO_QUE_NAO_MUDA_NADA_NAO_VIRA_EVENTO(string evento) =>
        Assert.Null(SituacaoNaMeta.Conta(new AvisoConta(evento, null, null, [], null)));

    [Theory]
    [InlineData("APPROVED", StatusWaba.Ativa, SeveridadeEvento.Info)]
    [InlineData("REJECTED", StatusWaba.Restrita, SeveridadeEvento.Critico)]
    [InlineData("PENDING", StatusWaba.EmRevisao, SeveridadeEvento.Info)]
    public void A_REVISAO_DA_CONTA(string decisao, StatusWaba status, SeveridadeEvento severidade)
    {
        var m = SituacaoNaMeta.Revisao(new AvisoRevisao(decisao))!;

        Assert.Equal(status, m.Status);
        Assert.Equal(severidade, m.Evento.Severidade);
    }

    /// <summary>⚠️ Banida so sai pela reativacao da Meta: uma revisao aprovada nao devolve o numero.</summary>
    [Fact]
    public void BANIDA_SO_SAI_PELA_REATIVACAO()
    {
        var agora = new DateTime(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
        var conexao = new Conexao { Canal = CanalWhatsapp.CloudApi, Status = StatusConexao.Conectado };

        Assert.True(SituacaoNaMeta.AplicarConta(conexao,
            SituacaoNaMeta.Conta(new AvisoConta("DISABLED_UPDATE", "DISABLE", null, [], null))!, agora));
        Assert.Equal(StatusConexao.Desconectado, conexao.Status);
        Assert.Equal(StatusWaba.Banida, conexao.StatusWaba);

        SituacaoNaMeta.AplicarConta(conexao, SituacaoNaMeta.Revisao(new AvisoRevisao("APPROVED"))!, agora);
        Assert.Equal(StatusWaba.Banida, conexao.StatusWaba);

        SituacaoNaMeta.AplicarConta(conexao,
            SituacaoNaMeta.Conta(new AvisoConta("DISABLED_UPDATE", "REINSTATE", null, [], null))!, agora);
        Assert.Equal(StatusWaba.Ativa, conexao.StatusWaba);
        Assert.Null(conexao.MotivoRestricao);
    }

    // ==================================================================== a tela
    [Fact]
    public void NA_EVOLUTION_A_SECAO_NAO_EXISTE() =>
        Assert.Null(SituacaoNaMeta.ParaTela(CanalWhatsapp.Evolution, QualidadeMeta.Verde, null, null, null, null, null, null));

    [Fact]
    public void A_TELA_RECEBE_ROTULOS_E_TONS_PRONTOS()
    {
        var vazia = SituacaoNaMeta.ParaTela(CanalWhatsapp.CloudApi, null, null, null, null, null, null, null)!;
        Assert.Equal("Ainda sem leitura", vazia.Qualidade);
        Assert.Equal(SituacaoNaMeta.TomNeutro, vazia.QualidadeTom);
        Assert.Equal("Sem aviso da Meta", vazia.Conta);

        var sinalizada = SituacaoNaMeta.ParaTela(CanalWhatsapp.CloudApi, QualidadeMeta.Vermelho, DateTime.UtcNow,
            "TIER_1K", StatusWaba.Restrita, "A conta não pode iniciar conversas, só responder.", null, "Alerta")!;
        Assert.Equal("Baixa · sinalizado pela Meta", sinalizada.Qualidade);
        Assert.Equal(SituacaoNaMeta.TomPerigo, sinalizada.QualidadeTom);
        Assert.Equal("1.000 conversas iniciadas por dia", sinalizada.Limite);
        Assert.Equal("Restrita", sinalizada.Conta);
        Assert.Equal(SituacaoNaMeta.TomPerigo, sinalizada.ContaTom);
        Assert.Equal("Alerta", sinalizada.Alerta);
    }

    [Theory]
    [InlineData("TIER_250", "250 conversas iniciadas por dia")]
    [InlineData("TIER_2K", "2.000 conversas iniciadas por dia")]
    [InlineData("TIER_100K", "100.000 conversas iniciadas por dia")]
    [InlineData("TIER_UNLIMITED", "Sem limite de conversas iniciadas por dia")]
    [InlineData("10000", "10.000 conversas iniciadas por dia")]
    [InlineData("FORMATO_NOVO", "FORMATO_NOVO")]
    public void O_LIMITE_DA_META_EM_PORTUGUES(string meta, string tela) =>
        Assert.Equal(tela, SituacaoNaMeta.RotuloLimite(meta));

    // ==================================================================== os leitores
    [Fact]
    public void LE_A_QUALIDADE_DO_NUMERO_NOS_DOIS_FORMATOS_DE_LIMITE()
    {
        var antigo = LeitorEventoCloudApi.LerQualidadeDoNumero("""
            {"field":"phone_number_quality_update","value":{"display_phone_number":"16505551111",
             "event":"FLAGGED","current_limit":"TIER_10K"}}
            """)!;
        Assert.Equal("16505551111", antigo.Numero);
        Assert.Equal("FLAGGED", antigo.Evento);
        Assert.Equal("TIER_10K", antigo.Limite);

        var novo = LeitorEventoCloudApi.LerQualidadeDoNumero("""
            {"field":"phone_number_quality_update","value":{"display_phone_number":"16505551111",
             "event":"UPGRADE","max_daily_conversations_per_business":2000}}
            """)!;
        Assert.Equal("2000", novo.Limite);
    }

    [Theory]
    [InlineData("123456789")]
    [InlineData("\"123456789\"")]
    public void LE_O_ID_DO_TEMPLATE_COMO_NUMERO_OU_TEXTO(string id)
    {
        var aviso = LeitorEventoCloudApi.LerQualidadeDoModelo($$"""
            {"field":"message_template_quality_update","value":{"previous_quality_score":"GREEN",
             "new_quality_score":"YELLOW","message_template_id":{{id}},
             "message_template_name":"retomada","message_template_language":"pt_BR"} }
            """)!;

        Assert.Equal("123456789", aviso.IdMeta);
        Assert.Equal("YELLOW", aviso.Nova);
        Assert.Equal("GREEN", aviso.Anterior);
    }

    [Theory]
    [InlineData("\"DISABLE\"")]
    [InlineData("[\"DISABLE\"]")]
    public void LE_O_BANIMENTO_COMO_TEXTO_OU_LISTA(string estado)
    {
        var aviso = LeitorEventoCloudApi.LerConta($$"""
            {"field":"account_update","value":{"event":"DISABLED_UPDATE",
             "ban_info":{"waba_ban_state":{{estado}},"waba_ban_date":"2026-10-20"} } }
            """)!;

        Assert.Equal("DISABLED_UPDATE", aviso.Evento);
        Assert.Equal("DISABLE", aviso.EstadoBanimento);
        Assert.Equal("2026-10-20", aviso.DataBanimento);
    }

    [Fact]
    public void LE_AS_RESTRICOES_E_A_VIOLACAO()
    {
        var aviso = LeitorEventoCloudApi.LerConta("""
            {"field":"account_update","value":{"event":"ACCOUNT_RESTRICTION",
             "restriction_info":[{"restriction_type":"RESTRICTED_ADD_PHONE_NUMBER_ACTION","expiration":1793750400}],
             "violation_info":{"violation_type":"SPAM"}}}
            """)!;

        var restricao = Assert.Single(aviso.Restricoes);
        Assert.Equal("RESTRICTED_ADD_PHONE_NUMBER_ACTION", restricao.Tipo);
        Assert.Equal("1793750400", restricao.Expira);
        Assert.Equal("SPAM", aviso.Violacao);
    }

    [Fact]
    public void LE_A_REVISAO_E_NAO_LANCA_COM_JSON_TORTO()
    {
        Assert.Equal("APPROVED",
            LeitorEventoCloudApi.LerRevisaoDaConta("""{"field":"account_review_update","value":{"decision":"APPROVED"}}""")!.Decisao);
        Assert.Null(LeitorEventoCloudApi.LerRevisaoDaConta("{ isto nao e json"));
        Assert.Null(LeitorEventoCloudApi.LerConta("""{"field":"account_update"}"""));
    }
}
