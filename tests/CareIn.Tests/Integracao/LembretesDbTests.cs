using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using CareIn.Infra.Servicos;
using CareIn.Infra.Whatsapp;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareIn.Tests.Integracao;

/// <summary>===================== OS LEMBRETES D-1 E H-2 (Fase 3, bloco 2) =====================
///
/// A rodada de verdade (SQL com SKIP LOCKED, revalidação, envio pela automática) contra o Postgres,
/// com o relógio parado e o WhatsApp de mentira. Os testes exigidos pelo documento da fase:
/// consulta cancelada ou remarcada não recebe; retry nunca duplica; oficial fora da janela e sem
/// template não envia e a clínica fica sabendo (motivo no lembrete e na conversa).
/// ======================================================================================</summary>
[Collection("banco")]
public sealed class LembretesDbTests
{
    private const string Telefone = "5584988887777";

    private sealed class RelogioParado(DateTime agora) : TimeProvider
    {
        public DateTime Agora { get; set; } = agora;
        public override DateTimeOffset GetUtcNow() => new(Agora, TimeSpan.Zero);
    }

    private sealed record Cenario(
        Semente.ClinicaSemeada Clinica, Conexao Qr, Conexao Oficial, ModeloMensagem Aprovado, Consulta Consulta,
        RelogioParado Relogio);

    /// <summary>Clínica com um número QR e um oficial, um template de lembrete aprovado e uma consulta
    /// daqui a 2 dias; os lembretes ligados (`ativo`) pelo número `porOficial`.</summary>
    private static async Task<Cenario> CenarioAsync(string marca, bool porOficial = false, bool ativo = true,
        bool comTemplate = true, DateTime? ultimaEntrada = null)
    {
        var agora = DateTime.UtcNow.AddSeconds(-DateTime.UtcNow.Second);
        var clinica = await Semente.ClinicaAsync(marca);
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        await db.Clinicas.IgnoreQueryFilters().Where(c => c.Id == clinica.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.WhatsappOficialLiberado, true));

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

        var aprovado = new ModeloMensagem
        {
            ClinicaId = clinica.Id, ConexaoId = oficial.Id, WabaId = oficial.WabaId!, Nome = "lembrete_consulta",
            Corpo = "Olá {{nome}}, sua consulta na {{clinica}} é {{data}} às {{hora}}. Até lá!",
            Variaveis = ["nome", "clinica", "data", "hora"], Status = StatusModelo.Aprovado, CriadoEm = agora, AtualizadoEm = agora
        };
        db.ModelosMensagem.Add(aprovado);
        var prof = new Profissional { ClinicaId = clinica.Id, Nome = "Dra. Ana", Cor = "#336699", CriadoEm = agora };
        var pac = new Paciente
        {
            ClinicaId = clinica.Id, Nome = "Maria Souza", Telefone = CanonicalizadorTelefone.Chave(Telefone),
            CriadoEm = agora, AtualizadoEm = agora
        };
        db.AddRange(prof, pac);
        await db.SaveChangesAsync();

        if (ultimaEntrada is not null)
            db.Conversas.Add(new Conversa
            {
                ClinicaId = clinica.Id, ConexaoId = oficial.Id, Telefone = Telefone,
                TelefoneChave = CanonicalizadorTelefone.Chave(Telefone), UltimaEntradaEm = ultimaEntrada,
                UltimaMensagemEm = ultimaEntrada.Value, CriadoEm = agora
            });

        var consulta = new Consulta
        {
            ClinicaId = clinica.Id, ProfissionalId = prof.Id, PacienteId = pac.Id,
            Inicio = agora.AddDays(2), Fim = agora.AddDays(2).AddMinutes(30), CriadoEm = agora, AtualizadoEm = agora
        };
        db.Consultas.Add(consulta);
        db.ConfiguracoesLembretes.Add(new ConfiguracaoLembretes
        {
            ClinicaId = clinica.Id, Ativo = ativo, ConexaoId = porOficial ? oficial.Id : qr.Id,
            ModeloVesperaId = porOficial && comTemplate ? aprovado.Id : null, AtualizadoEm = agora
        });
        await db.SaveChangesAsync();

        // Os lembretes como a marcação os cria; o da véspera vence "agora".
        db.Lembretes.AddRange(
            Lembrete(clinica.Id, consulta.Id, TipoLembrete.D1, agora.AddMinutes(-1), agora),
            Lembrete(clinica.Id, consulta.Id, TipoLembrete.H2, consulta.Inicio.AddHours(-2), agora));
        await db.SaveChangesAsync();
        return new Cenario(clinica, qr, oficial, aprovado, consulta, new RelogioParado(agora));
    }

    private static Lembrete Lembrete(long clinicaId, long consultaId, TipoLembrete tipo, DateTime quando, DateTime agora) => new()
    {
        ClinicaId = clinicaId, ConsultaId = consultaId, Tipo = tipo, AgendadoPara = quando, ProximaTentativaEm = quando,
        CriadoEm = agora, AtualizadoEm = agora
    };

    private sealed class Rodada(CareInDbContext db, ProcessadorLembretes processador, EvolutionDeTeste evolution,
        CloudApiDeTeste cloud, long clinicaId) : IAsyncDisposable
    {
        public EvolutionDeTeste Evolution => evolution;
        public CloudApiDeTeste Cloud => cloud;
        public Task<int> RodarAsync() => processador.ProcessarLoteAsync(clinicaId, default);
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    /// <summary>Uma rodada como a do agendador: sem clínica no contexto.</summary>
    private static Rodada Montar(Cenario c, EvolutionDeTeste? evolution = null, CloudApiDeTeste? cloud = null)
    {
        var db = BancoTeste.NovoContexto(new ContextoMutavel());
        evolution ??= new EvolutionDeTeste { IdsSequenciais = true };
        cloud ??= new CloudApiDeTeste();
        var direitos = new DireitoWhatsappOficialDaClinica(db);
        var roteador = new RoteadorWhatsApp(db, evolution.Cliente(), cloud, CifraDeTeste.Cifra, direitos);
        var enviador = new EnviadorMensagem(new DadosEnvio(db, c.Relogio), roteador,
            new SaidaDaAutomatica(db, c.Relogio, direitos), NullLogger<EnviadorMensagem>.Instance);
        return new Rodada(db, new ProcessadorLembretes(db, enviador, c.Relogio, NullLogger<ProcessadorLembretes>.Instance),
            evolution, cloud, c.Clinica.Id);
    }

    private static async Task<List<Lembrete>> LembretesAsync(Cenario c)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        return await db.Lembretes.Where(l => l.ConsultaId == c.Consulta.Id).OrderBy(l => l.Tipo).ToListAsync();
    }

    private static async Task<List<Mensagem>> MensagensAsync(Cenario c)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        return await db.Mensagens.OrderBy(m => m.Id).ToListAsync();
    }

    private static async Task MudarConsultaAsync(Cenario c, EstadoConsulta estado)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        await db.Consultas.Where(x => x.Id == c.Consulta.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, estado));
    }

    // ==================================================================== envio
    [Fact]
    public async Task PELO_QR_SAI_O_TEXTO_LIVRE_UMA_VEZ_E_O_LEMBRETE_GUARDA_A_MENSAGEM()
    {
        var c = await CenarioAsync("LemQr");
        await using (var r = Montar(c))
        {
            Assert.Equal(1, await r.RodarAsync());
            Assert.Equal(1, r.Evolution.Envios);
            Assert.Equal(0, await r.RodarAsync());
            Assert.Equal(1, r.Evolution.Envios);
        }

        var (d1, h2) = (await LembretesAsync(c)) is [var a, var b] ? (a, b) : throw new Xunit.Sdk.XunitException("2 lembretes");
        Assert.Equal(EstadoLembrete.Enviado, d1.Estado);
        Assert.Equal(1, d1.Tentativas);
        Assert.Equal(EstadoLembrete.Pendente, h2.Estado); // o de 2 horas ainda não venceu
        var msg = Assert.Single(await MensagensAsync(c));
        Assert.Equal(d1.MensagemId, msg.Id);
        Assert.Equal(OrigemMensagem.Automatica, msg.Origem);
        Assert.Contains("Maria", msg.Texto);
        Assert.Contains("Dra. Ana", msg.Texto);
    }

    [Fact]
    public async Task CONSULTA_DA_AGENDA_IMPORTADA_NAO_MANDA_NADA_ATE_O_DONO_CONFERIR()
    {
        var c = await CenarioAsync("LemAgenda");
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
        {
            var i = new ImportacaoAgenda { ClinicaId = c.Clinica.Id, Fonte = "agenda.xlsx", Consultas = 1, CriadoPor = c.Clinica.Dono.Id, CriadoEm = DateTime.UtcNow };
            db.ImportacoesAgenda.Add(i);
            await db.SaveChangesAsync();
            await db.Consultas.Where(x => x.Id == c.Consulta.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ImportacaoAgendaId, i.Id));
        }
        // Mesmo com o lembrete na fila (por engano), a rodada confere de novo.
        await using (var r = Montar(c))
        {
            await r.RodarAsync();
            Assert.Equal(0, r.Evolution.Envios);
        }
        var d1 = (await LembretesAsync(c))[0];
        Assert.Equal((EstadoLembrete.Descartado, ImportacaoAgenda.LembreteParado), (d1.Estado, d1.Motivo));
    }

    [Fact]
    public async Task NO_OFICIAL_FORA_DA_JANELA_SAI_O_TEMPLATE_APROVADO()
    {
        var c = await CenarioAsync("LemTpl", porOficial: true);
        await using var r = Montar(c);
        await r.RodarAsync();

        var envio = Assert.Single(r.Cloud.Envios);
        Assert.StartsWith("modelo:lembrete_consulta:", envio.Oque);
        Assert.Equal(EstadoLembrete.Enviado, (await LembretesAsync(c))[0].Estado);
        Assert.Equal(c.Aprovado.Id, Assert.Single(await MensagensAsync(c)).ModeloId);
    }

    [Fact]
    public async Task NO_OFICIAL_FORA_DA_JANELA_SEM_TEMPLATE_NADA_SAI_E_A_CLINICA_FICA_SABENDO()
    {
        var c = await CenarioAsync("LemSemTpl", porOficial: true, comTemplate: false);
        await using (var r = Montar(c))
        {
            await r.RodarAsync();
            Assert.Empty(r.Cloud.Envios);
        }

        var d1 = (await LembretesAsync(c))[0];
        Assert.Equal(EstadoLembrete.Descartado, d1.Estado);
        Assert.Contains("janela de 24h", d1.Motivo);
        // A conversa mostra a linha que não saiu, com o mesmo motivo.
        var msg = Assert.Single(await MensagensAsync(c));
        Assert.Equal(d1.MensagemId, msg.Id);
        Assert.Contains("janela de 24h", msg.Erro);

        // E a tela de configuração avisa.
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id, UsuarioId = c.Clinica.Dono.Id });
        var cfg = await new ServicoLembretes(db, new ContextoMutavel { ClinicaId = c.Clinica.Id }, c.Relogio,
            new DireitoWhatsappOficialDaClinica(db)).ObterAsync(default);
        Assert.Contains(cfg.Avisos, a => a.Contains("Sem modelo para o lembrete da véspera"));
    }

    [Fact]
    public async Task NO_OFICIAL_COM_A_JANELA_ABERTA_SAI_TEXTO_LIVRE_MESMO_SEM_TEMPLATE()
    {
        var c = await CenarioAsync("LemJanela", porOficial: true, comTemplate: false, ultimaEntrada: DateTime.UtcNow.AddHours(-1));
        await using var r = Montar(c);
        await r.RodarAsync();
        Assert.StartsWith("texto:", Assert.Single(r.Cloud.Envios).Oque);
    }

    // ==================================================================== revalidação
    [Theory]
    [InlineData(EstadoConsulta.Cancelada)]
    [InlineData(EstadoConsulta.Remarcada)]
    [InlineData(EstadoConsulta.Faltou)]
    public async Task CONSULTA_QUE_SAIU_DA_AGENDA_NAO_RECEBE_LEMBRETE(EstadoConsulta estado)
    {
        var c = await CenarioAsync("LemReval" + estado);
        // Só a consulta muda: o lembrete continua pendente (como se o descarte da marcação tivesse
        // falhado). A rodada revalida na hora.
        await MudarConsultaAsync(c, estado);
        await using (var r = Montar(c))
        {
            await r.RodarAsync();
            Assert.Equal(0, r.Evolution.Envios);
        }
        var d1 = (await LembretesAsync(c))[0];
        Assert.Equal(EstadoLembrete.Descartado, d1.Estado);
        Assert.Contains("A consulta está", d1.Motivo);
        Assert.Empty(await MensagensAsync(c));
    }

    [Fact]
    public async Task LEMBRETES_DESLIGADOS_NAO_SAEM()
    {
        var c = await CenarioAsync("LemDesl", ativo: false);
        await using var r = Montar(c);
        await r.RodarAsync();
        Assert.Equal(0, r.Evolution.Envios);
        Assert.Equal(EstadoLembrete.Descartado, (await LembretesAsync(c))[0].Estado);
    }

    [Fact]
    public async Task OPT_OUT_DO_PACIENTE_E_RESPEITADO()
    {
        var c = await CenarioAsync("LemOptOut");
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
        {
            db.NumerosListaNegra.Add(new NumeroListaNegra
            {
                ClinicaId = c.Clinica.Id, TelefoneChave = CanonicalizadorTelefone.Chave(Telefone), Telefone = Telefone, CriadoEm = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }
        await using var r = Montar(c);
        await r.RodarAsync();
        Assert.Equal(0, r.Evolution.Envios);
        Assert.Equal(EstadoLembrete.Descartado, (await LembretesAsync(c))[0].Estado);
    }

    // ==================================================================== envio único
    [Fact]
    public async Task DUAS_RODADAS_AO_MESMO_TEMPO_MANDAM_UMA_VEZ_SO()
    {
        var c = await CenarioAsync("LemConc");
        var evolution = new EvolutionDeTeste { IdsSequenciais = true };
        await using var r1 = Montar(c, evolution);
        await using var r2 = Montar(c, evolution);
        var pegos = await Task.WhenAll(r1.RodarAsync(), r2.RodarAsync());

        Assert.Equal(1, pegos.Sum());
        Assert.Equal(1, evolution.Envios);
        Assert.Single(await MensagensAsync(c));
    }

    [Fact]
    public async Task FALHA_CERTA_TENTA_DE_NOVO_DEPOIS_DA_ESPERA_E_SAI_UMA_VEZ()
    {
        var c = await CenarioAsync("LemRetry", porOficial: true);
        var cloud = new CloudApiDeTeste { ErroNoEnvio = new IntegracaoWhatsAppException("A Meta recusou.") };
        await using var r = Montar(c, cloud: cloud);

        await r.RodarAsync();
        var d1 = (await LembretesAsync(c))[0];
        Assert.Equal(EstadoLembrete.Pendente, d1.Estado);
        Assert.Equal(1, d1.Tentativas);
        Assert.True(d1.ProximaTentativaEm > c.Relogio.Agora);

        // Antes da espera: nada. Depois: sai, uma vez.
        cloud.ErroNoEnvio = null;
        Assert.Equal(0, await r.RodarAsync());
        c.Relogio.Agora = d1.ProximaTentativaEm;
        Assert.Equal(1, await r.RodarAsync());
        Assert.Equal(0, await r.RodarAsync());

        Assert.Single(cloud.Envios);
        d1 = (await LembretesAsync(c))[0];
        Assert.Equal(EstadoLembrete.Enviado, d1.Estado);
        Assert.Equal(2, d1.Tentativas);
        // A tentativa que falhou fica na conversa com o erro; a que saiu é outra linha.
        var msgs = await MensagensAsync(c);
        Assert.Equal(2, msgs.Count);
        Assert.Equal(d1.MensagemId, msgs[1].Id);
    }

    [Fact]
    public async Task FALHA_INCERTA_NUNCA_E_REPETIDA()
    {
        var c = await CenarioAsync("LemIncerto", porOficial: true);
        var cloud = new CloudApiDeTeste { ErroNoEnvio = new IntegracaoWhatsAppException("Caiu no meio.", incerto: true) };
        await using var r = Montar(c, cloud: cloud);
        await r.RodarAsync();
        cloud.ErroNoEnvio = null;
        c.Relogio.Agora = c.Relogio.Agora.AddHours(1);
        await r.RodarAsync();

        Assert.Empty(cloud.Envios);
        Assert.Equal(EstadoLembrete.Incerto, (await LembretesAsync(c))[0].Estado);
    }

    [Fact]
    public async Task LEMBRETE_PRESO_EM_ENVIO_VIRA_INCERTO_E_NAO_SAI()
    {
        var c = await CenarioAsync("LemPreso");
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
            await db.Lembretes.Where(l => l.ConsultaId == c.Consulta.Id && l.Tipo == TipoLembrete.D1)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.Estado, EstadoLembrete.Enviando)
                    .SetProperty(l => l.AtualizadoEm, c.Relogio.Agora.AddMinutes(-11)));
        await using var r = Montar(c);
        await r.RodarAsync();

        Assert.Equal(0, r.Evolution.Envios);
        var d1 = (await LembretesAsync(c))[0];
        Assert.Equal(EstadoLembrete.Incerto, d1.Estado);
        Assert.Equal(ProcessadorLembretes.MotivoPreso, d1.Motivo);
    }

    [Fact]
    public async Task O_MESMO_LEMBRETE_NAO_NASCE_DUAS_VEZES()
    {
        var c = await CenarioAsync("LemUnico");
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        db.Lembretes.Add(Lembrete(c.Clinica.Id, c.Consulta.Id, TipoLembrete.D1, c.Relogio.Agora, c.Relogio.Agora));
        var erro = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("uq_lembretes_consulta_tipo", erro.InnerException!.Message);
    }

    [Fact]
    public async Task A_RODADA_NAO_PEGA_LEMBRETE_DE_OUTRA_CLINICA_PELO_FILTRO()
    {
        var a = await CenarioAsync("LemIsoA");
        var b = await CenarioAsync("LemIsoB");
        await using (var r = Montar(a))
            await r.RodarAsync();
        Assert.Equal(EstadoLembrete.Pendente, (await LembretesAsync(b))[0].Estado);

        // E a tela da clínica A não vê os lembretes da B.
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = a.Clinica.Id });
        Assert.False(await db.Lembretes.AnyAsync(l => l.ConsultaId == b.Consulta.Id));
    }
}
