using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Tests.Integracao;

/// <summary>===================== AS TABELAS DO CANAL WHATSAPP =====================
///
/// O isolamento da Fase 0 vale para o canal: a clínica A não vê conexão, template, evento, fila de
/// webhook nem opt-out da B — nem por id direto. O banco recusa filha apontando para a conexão de
/// outra clínica, e as travas do canal (Cloud API completa, coexistência só pelo botão) são do banco.
/// =================================================================================</summary>
[Collection("banco")]
public sealed class CanalWhatsappDbTests
{
    private static Conexao Evolution(long clinicaId, string nome) => new()
    {
        ClinicaId = clinicaId, Nome = nome, Canal = CanalWhatsapp.Evolution,
        InstanceName = $"carein-{Guid.NewGuid():N}", Status = StatusConexao.NaoCriada
    };

    private static Conexao Oficial(long clinicaId, string nome) => new()
    {
        ClinicaId = clinicaId, Nome = nome, Canal = CanalWhatsapp.CloudApi,
        InstanceName = $"cloud-{Guid.NewGuid():N}", PhoneNumberId = Guid.NewGuid().ToString("N"),
        WabaId = "waba-" + Guid.NewGuid().ToString("N")[..8], AccessTokenCifrado = "v1.token",
        AppSecretCifrado = "v1.segredo", VerifyToken = Guid.NewGuid().ToString("N"),
        Status = StatusConexao.Conectado
    };

    /// <summary>Uma clínica com um número de cada canal, um template, um evento, uma entrega do
    /// webhook na fila e um número no opt-out. Gravado SEM clínica no contexto, como o webhook faz.</summary>
    private static async Task<(Semente.ClinicaSemeada Clinica, Conexao Qr, Conexao Oficial, ModeloMensagem Modelo)>
        ClinicaComCanalAsync(string marca)
    {
        var clinica = await Semente.ClinicaAsync(marca);
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());

        var qr = Evolution(clinica.Id, "Recepção");
        var oficial = Oficial(clinica.Id, "Oficial");
        db.Conexoes.AddRange(qr, oficial);
        await db.SaveChangesAsync();

        var modelo = new ModeloMensagem
        {
            ClinicaId = clinica.Id, ConexaoId = oficial.Id, WabaId = oficial.WabaId!, Nome = "lembrete_consulta",
            Corpo = "Olá {{nome}}, sua consulta é {{data}} às {{hora}}. Até lá!",
            Variaveis = ["nome", "data", "hora"], Status = StatusModelo.Aprovado
        };
        db.ModelosMensagem.Add(modelo);
        db.EventosConexao.Add(new EventoConexao
        {
            ClinicaId = clinica.Id, ConexaoId = oficial.Id, Tipo = TipoEventoConexao.Qualidade,
            Severidade = SeveridadeEvento.Info, Titulo = "Qualidade do número na Meta: alta", PayloadBruto = "{}"
        });
        db.WebhooksMetaRecebidos.Add(new WebhookMetaRecebido
        {
            ClinicaId = clinica.Id, ConexaoId = oficial.Id, Campo = "messages", Payload = "{\"field\":\"messages\"}",
            RecebidoEm = DateTime.UtcNow
        });
        db.NumerosListaNegra.Add(new NumeroListaNegra
        {
            ClinicaId = clinica.Id, Telefone = "5584988887777",
            TelefoneChave = CanonicalizadorTelefone.Chave("(84) 98888-7777"), IncluidoPor = clinica.Dono.Id
        });
        await db.SaveChangesAsync();

        return (clinica, qr, oficial, modelo);
    }

    [Fact]
    public async Task A_CLINICA_A_NAO_VE_NADA_DO_CANAL_DA_B_NEM_POR_ID()
    {
        var a = await ClinicaComCanalAsync("CanalA");
        var b = await ClinicaComCanalAsync("CanalB");
        var ctx = new ContextoMutavel { ClinicaId = a.Clinica.Id };
        await using var db = BancoTeste.NovoContexto(ctx);

        Assert.Equal(2, await db.Conexoes.CountAsync());
        Assert.All(await db.Conexoes.ToListAsync(), c => Assert.Equal(a.Clinica.Id, c.ClinicaId));
        Assert.Equal(1, await db.ModelosMensagem.CountAsync());
        Assert.Equal(1, await db.EventosConexao.CountAsync());
        Assert.Equal(1, await db.WebhooksMetaRecebidos.CountAsync());
        Assert.Equal(1, await db.NumerosListaNegra.CountAsync());

        // IDOR: os ids da B, pedidos direto, não existem para a A.
        Assert.Null(await db.Conexoes.FindAsync(b.Qr.Id));
        Assert.Null(await db.Conexoes.FirstOrDefaultAsync(c => c.InstanceName == b.Qr.InstanceName));
        Assert.Null(await db.ModelosMensagem.FirstOrDefaultAsync(m => m.Id == b.Modelo.Id));
        Assert.False(await db.EventosConexao.AnyAsync(e => e.ConexaoId == b.Oficial.Id));
        Assert.False(await db.WebhooksMetaRecebidos.AnyAsync(w => w.ConexaoId == b.Oficial.Id));

        // Sem clínica no contexto (webhook), nada aparece — a não ser pedindo EXPLICITAMENTE, pela chave
        // global, e recortando pela clínica que ela revela.
        ctx.ClinicaId = 0;
        Assert.Equal(0, await db.Conexoes.CountAsync());
        var achada = await db.Conexoes.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(c => c.PhoneNumberId == b.Oficial.PhoneNumberId);
        Assert.Equal(b.Clinica.Id, achada.ClinicaId);
        Assert.Equal(1, await db.ModelosMensagem.IgnoreQueryFilters()
            .CountAsync(m => m.ClinicaId == achada.ClinicaId && m.WabaId == achada.WabaId));
    }

    [Fact]
    public async Task A_CLINICA_A_NAO_ALTERA_NEM_APAGA_A_CONEXAO_DA_B()
    {
        var a = await ClinicaComCanalAsync("EscCanalA");
        var b = await ClinicaComCanalAsync("EscCanalB");
        var ctx = new ContextoMutavel { ClinicaId = a.Clinica.Id };

        await using (var db = BancoTeste.NovoContexto(ctx))
        {
            var forjada = Evolution(b.Clinica.Id, "Invadida");
            forjada.Id = b.Qr.Id;
            forjada.InstanceName = b.Qr.InstanceName;
            db.Conexoes.Update(forjada);
            await Assert.ThrowsAsync<IsolamentoVioladoException>(() => db.SaveChangesAsync());
        }

        await using (var db = BancoTeste.NovoContexto(ctx))
        {
            db.Conexoes.Remove(new Conexao { Id = b.Oficial.Id, ClinicaId = b.Clinica.Id });
            await Assert.ThrowsAsync<IsolamentoVioladoException>(() => db.SaveChangesAsync());
        }

        await using (var db = BancoTeste.NovoContexto(ctx))
        {
            db.NumerosListaNegra.Add(new NumeroListaNegra
            {
                ClinicaId = b.Clinica.Id, Telefone = "5584911112222", TelefoneChave = "5584911112222"
            });
            await Assert.ThrowsAsync<IsolamentoVioladoException>(() => db.SaveChangesAsync());
        }

        await using (var db = BancoTeste.NovoContexto(ctx))
            await db.Conexoes.ExecuteUpdateAsync(s => s.SetProperty(c => c.Nome, c => c.Nome + " (massa)"));

        await using var conferencia = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = b.Clinica.Id });
        var daB = await conferencia.Conexoes.OrderBy(c => c.Id).Select(c => c.Nome).ToListAsync();
        Assert.Equal(["Recepção", "Oficial"], daB);
        Assert.Equal(1, await conferencia.NumerosListaNegra.CountAsync());
    }

    /// <summary>⚠️ A chave `(id, clinica_id)` da conexão: mesmo sem passar pelo DbContext com clínica
    /// (o webhook grava com o contexto vazio), o BANCO recusa template, evento ou entrega do webhook
    /// da clínica A apontando para o número da B.</summary>
    [Fact]
    public async Task O_BANCO_NAO_DEIXA_FILHA_DA_A_APONTAR_PARA_A_CONEXAO_DA_B()
    {
        var a = await ClinicaComCanalAsync("FkCanalA");
        var b = await ClinicaComCanalAsync("FkCanalB");

        async Task RecusadoAsync(Action<CareInDbContext> incluir)
        {
            await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
            incluir(db);
            var erro = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ((PostgresException)erro.InnerException!).SqlState);
        }

        await RecusadoAsync(db => db.ModelosMensagem.Add(new ModeloMensagem
        {
            ClinicaId = a.Clinica.Id, ConexaoId = b.Oficial.Id, WabaId = "x", Nome = "cruzado",
            Corpo = "Olá {{nome}}, tudo bem?", Variaveis = ["nome"]
        }));
        await RecusadoAsync(db => db.EventosConexao.Add(new EventoConexao
        {
            ClinicaId = a.Clinica.Id, ConexaoId = b.Oficial.Id, Tipo = TipoEventoConexao.Limite,
            Severidade = SeveridadeEvento.Atencao, Titulo = "cruzado", PayloadBruto = "{}"
        }));
        await RecusadoAsync(db => db.WebhooksMetaRecebidos.Add(new WebhookMetaRecebido
        {
            ClinicaId = a.Clinica.Id, ConexaoId = b.Oficial.Id, Campo = "messages", Payload = "{}",
            RecebidoEm = DateTime.UtcNow
        }));
        await RecusadoAsync(db => db.NumerosListaNegra.Add(new NumeroListaNegra
        {
            ClinicaId = a.Clinica.Id, Telefone = "5584933334444", TelefoneChave = "5584933334444",
            IncluidoPor = b.Clinica.Dono.Id
        }));
    }

    /// <summary>As travas do canal são do banco: o canal nunca muda, então não há estado intermediário
    /// legítimo de uma Cloud API sem credencial.</summary>
    [Fact]
    public async Task O_BANCO_RECUSA_CLOUD_API_INCOMPLETA_E_COEXISTENCIA_FORA_DO_BOTAO()
    {
        var a = await Semente.ClinicaAsync("CheckCanal");

        async Task RecusadoAsync(Conexao conexao, string restricao)
        {
            await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = a.Id });
            db.Conexoes.Add(conexao);
            var erro = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            var pg = (PostgresException)erro.InnerException!;
            Assert.Equal(PostgresErrorCodes.CheckViolation, pg.SqlState);
            Assert.Equal(restricao, pg.ConstraintName);
        }

        var semToken = Oficial(a.Id, "Sem token");
        semToken.AccessTokenCifrado = null;
        await RecusadoAsync(semToken, "ck_conexoes_cloud_api");

        var semSegredo = Oficial(a.Id, "Sem segredo");
        semSegredo.AppSecretCifrado = null;
        await RecusadoAsync(semSegredo, "ck_conexoes_cloud_api");

        var qrViaMeta = Evolution(a.Id, "QR pela Meta");
        qrViaMeta.ViaMeta = true;
        await RecusadoAsync(qrViaMeta, "ck_conexoes_cloud_api");

        var coexAvancado = Oficial(a.Id, "Coex avançado");
        coexAvancado.Coexistencia = true;
        await RecusadoAsync(coexAvancado, "ck_conexoes_coexistencia");

        // Pelo botão da Meta: sem app secret próprio, e com coexistência, vale.
        await using var ok = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = a.Id });
        var viaMeta = Oficial(a.Id, "Pelo botão");
        viaMeta.AppSecretCifrado = null;
        viaMeta.VerifyToken = null;
        viaMeta.ViaMeta = true;
        viaMeta.Coexistencia = true;
        ok.Conexoes.Add(viaMeta);
        await ok.SaveChangesAsync();
    }

    /// <summary>O enum vai como TEXTO MINÚSCULO, e o banco recusa um valor fora da lista mesmo por SQL.</summary>
    [Fact]
    public async Task ENUM_VAI_COMO_TEXTO_MINUSCULO_COM_CHECK()
    {
        var a = await ClinicaComCanalAsync("EnumCanal");
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = a.Clinica.Id });

        var canal = await db.Database
            .SqlQuery<string>($"SELECT canal AS \"Value\" FROM conexoes WHERE id = {a.Oficial.Id}").SingleAsync();
        Assert.Equal("cloud_api", canal);

        var erro = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE conexoes SET status = 'Conectado' WHERE id = {a.Qr.Id}"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, erro.SqlState);
    }

    /// <summary>Os webhooks acham a clínica pela chave global: o mesmo número em duas clínicas tornaria a
    /// clínica ambígua, e o banco recusa.</summary>
    [Fact]
    public async Task CHAVES_DOS_WEBHOOKS_SAO_UNICAS_ENTRE_CLINICAS()
    {
        var a = await ClinicaComCanalAsync("UnicaA");
        var b = await Semente.ClinicaAsync("UnicaB");

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var copia = Oficial(b.Id, "Copiado");
        copia.PhoneNumberId = a.Oficial.PhoneNumberId;
        db.Conexoes.Add(copia);
        var erro = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, ((PostgresException)erro.InnerException!).SqlState);
    }

    /// <summary>O opt-out vale pelo número, com ou sem o 9º dígito: as duas formas são a mesma linha.</summary>
    [Fact]
    public async Task OPT_OUT_VALE_PELO_NUMERO_COM_OU_SEM_O_NONO_DIGITO()
    {
        var a = await ClinicaComCanalAsync("OptOut");
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = a.Clinica.Id });

        var chave = CanonicalizadorTelefone.Chave("558488887777");
        Assert.True(await db.NumerosListaNegra.AnyAsync(n => n.TelefoneChave == chave));

        db.NumerosListaNegra.Add(new NumeroListaNegra { Telefone = "558488887777", TelefoneChave = chave });
        var erro = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, ((PostgresException)erro.InnerException!).SqlState);
    }
}
