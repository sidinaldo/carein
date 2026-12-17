using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Tests.Infra;

/// <summary>Contexto de clínica MUTÁVEL, só para teste: troca de clínica sem trocar de DbContext —
/// é o que prova o isolamento com DUAS clínicas no MESMO DbContext (o EF lê `ClinicaId` a cada
/// consulta, não na construção do modelo).</summary>
public sealed class ContextoMutavel : IContextoClinica
{
    public long ClinicaId { get; set; }
    public long UsuarioId { get; set; }
    public PapelUsuario? Papel { get; set; }
}

/// <summary>===================== O BANCO DE TESTE =====================
///
/// Postgres REAL, nunca provider in-memory: filtro global, CHECK, índice único, FK composta e
/// gatilho não existem em memória — testar lá daria verde sem provar nada (lição do Nexora).
///
/// O banco é RECRIADO do zero uma vez por execução e recebe as MIGRATIONS: o teste confere o schema
/// que vai para produção, não um criado pelo `EnsureCreated`. Cada teste usa dados com sufixo
/// próprio, então não há ordem entre eles. Sobrescreva com CAREIN_TESTE_CONN.
/// ======================================================================</summary>
public sealed class BancoTeste
{
    public static string StringDeConexao =>
        Environment.GetEnvironmentVariable("CAREIN_TESTE_CONN")
        ?? "Host=localhost;Port=5432;Database=carein_teste;Username=postgres;Password=postgres";

    private static readonly Lazy<bool> Preparado = new(Preparar, LazyThreadSafetyMode.ExecutionAndPublication);

    public BancoTeste() => _ = Preparado.Value;

    public static void Garantir() => _ = Preparado.Value;

    private static bool Preparar()
    {
        var alvo = new NpgsqlConnectionStringBuilder(StringDeConexao);
        var nome = alvo.Database ?? throw new InvalidOperationException("A connection string de teste precisa de Database.");
        if (!nome.Contains("teste", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Recuso apagar '{nome}': o banco de teste precisa ter 'teste' no nome.");

        var admin = new NpgsqlConnectionStringBuilder(StringDeConexao) { Database = "postgres" };
        using (var conn = new NpgsqlConnection(admin.ConnectionString))
        {
            conn.Open();
            using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{nome}\" WITH (FORCE)", conn);
            drop.ExecuteNonQuery();
            using var criar = new NpgsqlCommand($"CREATE DATABASE \"{nome}\"", conn);
            criar.ExecuteNonQuery();
        }

        using var db = NovoContexto(new ContextoMutavel());
        db.Database.Migrate();
        return true;
    }

    public static CareInDbContext NovoContexto(IContextoClinica contexto) =>
        new(new DbContextOptionsBuilder<CareInDbContext>().UseNpgsql(StringDeConexao).Options, contexto);
}

/// <summary>Dados de teste gravados direto no banco, SEM clínica no contexto (como o cadastro faz).</summary>
public static class Semente
{
    public const string SenhaPadrao = "senha-de-teste-123";
    private static readonly string HashPadrao = HashSenha.Gerar(SenhaPadrao);

    public sealed record ClinicaSemeada(long Id, string Slug, Usuario Dono, Usuario Recepcionista, Usuario Medico);

    public static async Task<ClinicaSemeada> ClinicaAsync(string marca)
    {
        var sufixo = Guid.NewGuid().ToString("N")[..10];
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());

        var clinica = new Clinica
        {
            Nome = $"Clinica {marca} {sufixo}",
            Slug = $"{marca.ToLowerInvariant()}-{sufixo}",
            CriadoEm = DateTime.UtcNow
        };
        db.Clinicas.Add(clinica);
        await db.SaveChangesAsync();
        // Como o cadastro: toda clínica nasce no piloto, sem prazo.
        db.AssinaturasClinica.Add(new AssinaturaClinica
        {
            ClinicaId = clinica.Id, PlanoId = await db.Planos.Where(p => p.Codigo == Plano.CodigoPiloto).Select(p => p.Id).FirstAsync(),
            Situacao = SituacaoAssinatura.Piloto, CriadoEm = DateTime.UtcNow, AtualizadoEm = DateTime.UtcNow
        });

        Usuario Pessoa(PapelUsuario papel) => new()
        {
            ClinicaId = clinica.Id,
            Nome = $"{marca} {papel}",
            Email = $"{papel.ToString().ToLowerInvariant()}.{marca.ToLowerInvariant()}.{sufixo}@teste.local",
            SenhaHash = HashPadrao,
            Papel = papel,
            CriadoEm = DateTime.UtcNow
        };

        var dono = Pessoa(PapelUsuario.Dono);
        var recepcionista = Pessoa(PapelUsuario.Recepcionista);
        var medico = Pessoa(PapelUsuario.Medico);
        db.Usuarios.AddRange(dono, recepcionista, medico);
        db.EventosAcesso.Add(new EventoAcesso
        {
            ClinicaId = clinica.Id, Acao = AcoesTrilha.ClinicaCriada, Alvo = $"clinica:{marca}", Quando = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        return new ClinicaSemeada(clinica.Id, clinica.Slug, dono, recepcionista, medico);
    }
}

[CollectionDefinition("banco")]
public sealed class ColecaoBanco : ICollectionFixture<BancoTeste>;
