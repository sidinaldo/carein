using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Infra;
using CareIn.Infra.Evolution;
using CareIn.Infra.Midia;
using CareIn.Infra.Whatsapp;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareIn.Tests.Integracao;

/// <summary>Bloco 6: a mídia parada na fila aparece no `/health`, e o recebimento deixa no log os ids
/// — nunca o telefone nem o texto do paciente.</summary>
[Collection("banco")]
public sealed class SaudeDaMidiaDbTests
{
    private const string JidPaciente = "5584977776666@s.whatsapp.net";

    private static readonly OpcoesMidia Opcoes = new()
    {
        Pasta = Path.Combine(Path.GetTempPath(), "carein-testes-saude-" + Environment.ProcessId)
    };

    /// <summary>Um relógio adiantado: o que entrou agora parece pendente há horas.</summary>
    private sealed class Adiantado(TimeSpan quanto) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + quanto;
    }

    private static async Task<Conexao> ConexaoQrAsync(string marca)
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
        return qr;
    }

    [Fact]
    public async Task ANEXO_PENDENTE_HA_MAIS_DE_UMA_HORA_DEGRADA_A_SAUDE()
    {
        var qr = await ConexaoQrAsync("SaudeMidia");
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
            await new ProcessadorEventoEvolution(db, new EvolutionDeTeste().Cliente(), TimeProvider.System,
                    NullLogger<ProcessadorEventoEvolution>.Instance)
                .ProcessarAsync(PayloadEvolution.Midia(qr.InstanceName, JidPaciente, "SAUDE-1", "image/jpeg"), default);

        try
        {
            await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
            var agora = await new SaudeDaMidia(Opcoes, db, TimeProvider.System).CheckHealthAsync(new HealthCheckContext());
            var depois = await new SaudeDaMidia(Opcoes, db, new Adiantado(TimeSpan.FromHours(2)))
                .CheckHealthAsync(new HealthCheckContext());

            Assert.NotEqual(HealthStatus.Unhealthy, agora.Status);
            Assert.Equal(HealthStatus.Degraded, depois.Status);
        }
        finally
        {
            // A fila é do banco compartilhado: o anexo de mentira não fica para os outros testes.
            await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
            await db.Midias.IgnoreQueryFilters().Where(a => a.ClinicaId == qr.ClinicaId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Estado, EstadoMidia.Falhou));
        }
    }

    [Fact]
    public async Task PASTA_DE_MIDIA_SEM_ESCRITA_E_DOENCA()
    {
        var arquivo = Path.GetTempFileName(); // um ARQUIVO onde devia ser pasta: não dá para criar nada
        try
        {
            await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
            var r = await new SaudeDaMidia(new OpcoesMidia { Pasta = arquivo }, db, TimeProvider.System)
                .CheckHealthAsync(new HealthCheckContext());
            Assert.Equal(HealthStatus.Unhealthy, r.Status);
        }
        finally { File.Delete(arquivo); }
    }

    [Fact]
    public async Task O_LOG_DO_RECEBIMENTO_LEVA_OS_IDS_E_NUNCA_TELEFONE_NEM_TEXTO()
    {
        var qr = await ConexaoQrAsync("SaudeLog");
        var log = new LogDeTeste<ProcessadorEventoEvolution>();
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        await new ProcessadorEventoEvolution(db, new EvolutionDeTeste().Cliente(), TimeProvider.System, log)
            .ProcessarAsync(PayloadEvolution.Mensagem(qr.InstanceName, JidPaciente, "SAUDE-LOG-1",
                "minha receita do remedio", pushName: "Joana Lima"), default);

        var linha = Assert.Single(log.Linhas, l => l.Evento.Id == RecepcaoMensagem.EventoRecebimento.Id);
        Assert.Equal(qr.ClinicaId, linha.Campos["ClinicaId"]);
        Assert.Equal(qr.Id, linha.Campos["ConexaoId"]);
        Assert.Equal("recebida", linha.Campos["Direcao"]);
        Assert.True(linha.Campos.ContainsKey("MensagemId"));

        foreach (var l in log.Linhas)
        {
            var tudo = l.Texto + " " + string.Join(" ", l.Campos.Values);
            Assert.DoesNotContain("77776666", tudo);
            Assert.DoesNotContain("receita", tudo);
            Assert.DoesNotContain("Joana", tudo);
        }
    }
}
