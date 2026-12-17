using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using CareIn.Infra.Servicos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CareIn.Infra;

public static class ServicosInfra
{
    public static IServiceCollection AdicionarInfra(this IServiceCollection services, string conexao)
    {
        services.AddDbContext<CareInDbContext>(o => o.UseNpgsql(conexao));
        services.AddSingleton(TimeProvider.System);

        services.AddScoped<IServicoAutenticacao, ServicoAutenticacao>();
        services.AddScoped<IServicoEquipe, ServicoEquipe>();
        services.AddScoped<IServicoCadastro, ServicoCadastro>();
        services.AddScoped<IServicoTrilha, ServicoTrilha>();
        return services;
    }
}
