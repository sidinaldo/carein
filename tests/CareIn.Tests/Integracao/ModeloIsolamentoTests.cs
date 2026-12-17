using CareIn.Core.Entidades;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Integracao;

/// <summary>A guarda para as tabelas que ainda vão nascer: toda entidade do modelo é de tenant
/// (`IPertenceAClinica`, com filtro) ou está na lista curta e explícita das que não são. Uma
/// entidade nova sem a interface quebra este teste — e obriga a decidir, por escrito, por quê.</summary>
[Collection("banco")]
public sealed class ModeloIsolamentoTests
{
    /// <summary>As únicas entidades que não carregam `clinica_id`. A `Clinica` filtra por `Id`.
    /// Catálogo global (planos, Fase 4) entra aqui, com o motivo ao lado.</summary>
    private static readonly HashSet<Type> ForaDoTenant =
    [
        typeof(Clinica),
        // Os documentos legais são da SoftIO e valem para todas as clínicas; o ACEITE é por clínica.
        typeof(DocumentoLegal),
        // O catálogo de planos é o mesmo para toda clínica (nome, preço, recursos); o que é POR
        // clínica (assinatura, cobranças) tem filtro.
        typeof(Plano)
    ];

    /// <summary>Globais de verdade: sem clínica, logo sem filtro. Nada de paciente mora aqui.</summary>
    private static readonly HashSet<Type> GlobaisSemFiltro = [typeof(DocumentoLegal), typeof(Plano)];

    [Fact]
    public void TODA_ENTIDADE_TEM_FILTRO_DE_CLINICA_OU_ESTA_NA_LISTA_EXPLICITA()
    {
        using var db = BancoTeste.NovoContexto(new ContextoMutavel());

        foreach (var tipo in db.Model.GetEntityTypes())
        {
            var deTenant = typeof(IPertenceAClinica).IsAssignableFrom(tipo.ClrType);
            Assert.True(deTenant || ForaDoTenant.Contains(tipo.ClrType),
                $"{tipo.ClrType.Name} não implementa IPertenceAClinica nem está na lista ForaDoTenant.");
            Assert.True(GlobaisSemFiltro.Contains(tipo.ClrType) || tipo.GetDeclaredQueryFilters().Any(),
                $"{tipo.ClrType.Name} está sem filtro global.");
            if (deTenant)
                Assert.Equal("clinica_id", tipo.FindProperty(nameof(IPertenceAClinica.ClinicaId))!.GetColumnName());
        }
    }
}
