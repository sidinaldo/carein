using CareIn.Core.Entidades;
using CareIn.Infra.Evolution;
using CareIn.Infra.Midia;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CareIn.Infra;

/// <summary>===================== A SAÚDE DO CANAL (bloco 6) =====================
///
/// Entra no `/health`, que é anônimo: a resposta diz só o estado (Healthy/Degraded/Unhealthy), nunca
/// o detalhe — o motivo vai para o log.
///
/// A Evolution fora do ar é DEGRADADO, e não doente: a API continua servindo a agenda, o login e o
/// número oficial; reiniciar a API por isso não resolveria nada.
/// ==============================================================</summary>
public sealed class SaudeDaEvolution(IHttpClientFactory fabrica, OpcoesEvolution opcoes) : IHealthCheck
{
    public const string NomeDoCliente = "saude-evolution";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        if (!opcoes.Configurada) return HealthCheckResult.Healthy("Evolution não configurada: canal do QR desligado.");

        try
        {
            using var http = fabrica.CreateClient(NomeDoCliente);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            using var resp = await http.GetAsync("", cts.Token);
            return resp.IsSuccessStatusCode
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Degraded($"Evolution respondeu HTTP {(int)resp.StatusCode}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return HealthCheckResult.Degraded("Evolution inacessível.", ex);
        }
    }
}

/// <summary>O armazenamento das mídias aceita escrita, e a fila de download não está parada: anexo
/// pendente há mais de uma hora quer dizer baixador morto ou provedor recusando tudo.</summary>
public sealed class SaudeDaMidia(OpcoesMidia opcoes, CareInDbContext db, TimeProvider relogio) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            var pasta = Path.GetFullPath(opcoes.Pasta);
            Directory.CreateDirectory(pasta);
            var teste = Path.Combine(pasta, ".saude");
            await File.WriteAllTextAsync(teste, "ok", ct);
            File.Delete(teste);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return HealthCheckResult.Unhealthy("O armazenamento de mídia não aceita escrita.", ex);
        }

        var limite = relogio.GetUtcNow().UtcDateTime.AddHours(-1);
        var paradas = await db.Midias.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(a => a.Estado == EstadoMidia.Pendente && a.CriadoEm < limite, ct);
        return paradas > 0
            ? HealthCheckResult.Degraded($"{paradas} anexo(s) pendente(s) há mais de uma hora.")
            : HealthCheckResult.Healthy();
    }
}
