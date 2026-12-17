using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Npgsql;

namespace CareIn.Infra.Servicos;

/// <summary>As chaves de dados das clínicas (ver `CifraProntuario`). A primeira nasce no primeiro uso;
/// a aberta fica 10 min em memória para não desembrulhar a cada registro. A embrulhada pela mestra
/// ANTERIOR é reembrulhada pela atual quando aparece (troca da mestra sem parar nada).</summary>
public sealed class ChavesDoProntuario(CareInDbContext db, CifraProntuario cifra, IMemoryCache cache, TimeProvider relogio)
{
    private static readonly TimeSpan Guarda = TimeSpan.FromMinutes(10);

    /// <summary>A versão vigente (a mais alta) da clínica, criando a 1 se ainda não há.</summary>
    public async Task<(int Versao, byte[] Chave)> AtualAsync(long clinicaId, CancellationToken ct)
    {
        var versao = await db.ChavesProntuario.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.ClinicaId == clinicaId).MaxAsync(c => (int?)c.Versao, ct);
        if (versao is { } v) return (v, await AbrirAsync(clinicaId, v, ct));

        var nova = CifraProntuario.NovaChaveDeClinica();
        var linha = new ChaveProntuario
        {
            ClinicaId = clinicaId, Versao = 1, ChaveEmbrulhada = cifra.Embrulhar(nova, clinicaId, 1),
            CriadaEm = relogio.GetUtcNow().UtcDateTime
        };
        db.ChavesProntuario.Add(linha);
        try
        {
            await db.SaveChangesAsync(ct);
            return (1, nova);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Outra requisição criou ao mesmo tempo: vale a dela.
            db.Entry(linha).State = EntityState.Detached;
            return (1, await AbrirAsync(clinicaId, 1, ct));
        }
    }

    public async Task<byte[]> AbrirAsync(long clinicaId, int versao, CancellationToken ct)
    {
        var nome = $"prontuario:chave:{clinicaId}:{versao}";
        if (cache.TryGetValue(nome, out byte[]? guardada) && guardada is not null) return guardada;

        var linha = await db.ChavesProntuario.IgnoreQueryFilters()
                        .FirstOrDefaultAsync(c => c.ClinicaId == clinicaId && c.Versao == versao, ct)
                    ?? throw new InvalidOperationException($"Chave {versao} do prontuário da clínica {clinicaId} não existe.");
        var (chave, reembrulhar) = cifra.Desembrulhar(linha.ChaveEmbrulhada, clinicaId, versao);
        if (reembrulhar)
        {
            linha.ChaveEmbrulhada = cifra.Embrulhar(chave, clinicaId, versao);
            await db.SaveChangesAsync(ct);
        }
        else db.Entry(linha).State = EntityState.Detached;

        cache.Set(nome, chave, Guarda);
        return chave;
    }
}
