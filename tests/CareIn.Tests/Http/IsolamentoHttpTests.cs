using System.Net;
using System.Net.Http.Json;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Tests.Http;

/// <summary>O isolamento pelo caminho que o atacante usa: a API, com o token de uma clínica e os
/// ids da outra (IDOR).</summary>
[Collection("banco")]
public sealed class IsolamentoHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    private const string Marca = "VazouDaA";

    [Fact]
    public async Task O_DONO_DA_B_NAO_LE_NEM_ALTERA_NADA_DA_A_PELA_API()
    {
        var a = await Semente.ClinicaAsync(Marca);
        var b = await Semente.ClinicaAsync("OutraB");
        var donoB = await api.ComoAsync(b.Dono.Email);

        // Controle: a marca aparece para o dono da A (senão o teste seria cego).
        var donoA = await api.ComoAsync(a.Dono.Email);
        Assert.Contains(Marca, await donoA.GetStringAsync("/api/equipe"));

        // Listagens da B: nada da A.
        Assert.DoesNotContain(Marca, await donoB.GetStringAsync("/api/equipe"));
        Assert.DoesNotContain(Marca, await donoB.GetStringAsync("/api/trilha"));
        Assert.DoesNotContain(Marca, await donoB.GetStringAsync("/api/auth/eu"));

        // Por id direto: 404, igual a id inexistente.
        foreach (var id in new[] { a.Dono.Id, a.Medico.Id, a.Recepcionista.Id })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await donoB.GetAsync($"/api/equipe/{id}")).StatusCode);
            var put = await donoB.PutAsJsonAsync($"/api/equipe/{id}/papel", new { papel = "recepcionista" });
            Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        }
        var inexistente = await donoB.GetAsync("/api/equipe/999999999");
        Assert.Equal(HttpStatusCode.NotFound, inexistente.StatusCode);

        // Nada da A mudou.
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = a.Id });
        var papeis = await db.Usuarios.OrderBy(u => u.Id).Select(u => u.Papel).ToListAsync();
        Assert.Equal([a.Dono.Papel, a.Recepcionista.Papel, a.Medico.Papel], papeis);
    }

    [Fact]
    public async Task QUEM_O_DONO_DA_B_CRIA_NASCE_NA_B()
    {
        var b = await Semente.ClinicaAsync("CriaB");
        var donoB = await api.ComoAsync(b.Dono.Email);
        var email = $"nova.{Guid.NewGuid():N}@teste.local";

        var resp = await donoB.PostAsJsonAsync("/api/equipe",
            new { nome = "Nova Pessoa", email, papel = "medico", senhaInicial = "senha-longa-123" });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel());
        var criada = await db.Usuarios.IgnoreQueryFilters().SingleAsync(u => u.Email == email);
        Assert.Equal(b.Id, criada.ClinicaId);
        Assert.Contains(await db.EventosAcesso.IgnoreQueryFilters()
            .Where(e => e.ClinicaId == b.Id).Select(e => e.Acao).ToListAsync(), x => x == "usuario_criado");

        // E entra com a senha inicial.
        Assert.Equal(HttpStatusCode.OK, (await api.LoginAsync(email, "senha-longa-123")).StatusCode);
    }
}
