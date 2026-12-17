using CareIn.Core;
using CareIn.Core.Entidades;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CareIn.Infra.Persistencia;

/// <summary>Usado SÓ pelo `dotnet ef` (gerar migration e script). A conexão aqui serve para o EF
/// ler o modelo; `migrations add` e `migrations script` não conectam.</summary>
public sealed class FabricaDbContextDesignTime : IDesignTimeDbContextFactory<CareInDbContext>
{
    public CareInDbContext CreateDbContext(string[] args)
    {
        var conexao = Environment.GetEnvironmentVariable("CAREIN_CONN")
            ?? "Host=localhost;Database=carein_dev;Username=postgres;Password=postgres";
        var opcoes = new DbContextOptionsBuilder<CareInDbContext>().UseNpgsql(conexao).Options;
        return new CareInDbContext(opcoes, new SemClinica());
    }

    private sealed class SemClinica : IContextoClinica
    {
        public long ClinicaId => 0;
        public long UsuarioId => 0;
        public PapelUsuario? Papel => null;
    }
}
