using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using CareIn.Api.Controllers;
using CareIn.Core.Seguranca;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace CareIn.Tests.Http;

[Collection("banco")]
public sealed class AuthHttpTests(ApiDeTeste api) : IClassFixture<ApiDeTeste>
{
    [Fact]
    public async Task LOGIN_CERTO_EMITE_TOKEN_COM_CLINICA_E_PAPEL()
    {
        var a = await Semente.ClinicaAsync("LoginOk");
        var resp = await api.LoginAsync(a.Recepcionista.Email.ToUpperInvariant(), Semente.SenhaPadrao);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var corpo = (await resp.Content.ReadFromJsonAsync<RespostaTokenTeste>())!;
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(corpo.Token);
        Assert.Equal(a.Id.ToString(), jwt.Claims.Single(c => c.Type == "clinica_id").Value);
        Assert.Equal("recepcionista", jwt.Claims.Single(c => c.Type == "role").Value);
        Assert.Equal(a.Recepcionista.Id.ToString(), jwt.Subject);
        Assert.Equal("recepcionista", corpo.Usuario.Papel);

        var eu = await api.ComToken(corpo.Token).GetFromJsonAsync<UsuarioTeste>("/api/auth/eu");
        Assert.Equal(a.Recepcionista.Id, eu!.Id);
    }

    [Fact]
    public async Task SENHA_ERRADA_E_CONTA_INEXISTENTE_RECEBEM_A_MESMA_RECUSA()
    {
        var a = await Semente.ClinicaAsync("LoginErr");
        var errada = await api.LoginAsync(a.Dono.Email, "senha-errada-123");
        var inexistente = await api.LoginAsync("ninguem@teste.local", "senha-errada-123");

        Assert.Equal(HttpStatusCode.Unauthorized, errada.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, inexistente.StatusCode);
        Assert.Equal(await errada.Content.ReadAsStringAsync(), await inexistente.Content.ReadAsStringAsync());
        Assert.Contains(AuthController.Recusa, await errada.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task FALHAS_SEGUIDAS_BLOQUEIAM_A_CONTA_E_FICAM_NA_TRILHA()
    {
        var a = await Semente.ClinicaAsync("Bloq");
        for (var i = 0; i < PoliticaLogin.MaxFalhasConsecutivas; i++)
            await api.LoginAsync(a.Medico.Email, "senha-errada-123");

        // Bloqueada: nem a senha certa entra.
        var certa = await api.LoginAsync(a.Medico.Email, Semente.SenhaPadrao);
        Assert.Equal(HttpStatusCode.Unauthorized, certa.StatusCode);

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = a.Id });
        Assert.NotNull((await db.Usuarios.SingleAsync(u => u.Id == a.Medico.Id)).BloqueadoAte);
        var acoes = await db.EventosAcesso.Where(e => e.UsuarioId == a.Medico.Id).Select(e => e.Acao).ToListAsync();
        Assert.Equal(PoliticaLogin.MaxFalhasConsecutivas, acoes.Count(x => x == "login_falhou"));
        Assert.Contains("login_bloqueado", acoes);
    }

    [Fact]
    public async Task SEM_TOKEN_E_401_E_A_SAUDE_RESPONDE_SEM_TOKEN()
    {
        var anonimo = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync("/api/equipe")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync("/api/auth/eu")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonimo.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task TOKEN_VALIDO_SEM_CLINICA_E_RECUSADO()
    {
        var a = await Semente.ClinicaAsync("SemClin");
        var token = Forjar(
            new Claim("sub", a.Dono.Id.ToString()), new Claim("role", "dono"), new Claim("sv", "0"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.ComToken(token).GetAsync("/api/equipe")).StatusCode);
    }

    [Fact]
    public async Task TOKEN_COM_A_CLINICA_TROCADA_E_RECUSADO()
    {
        // Mesmo assinado com a chave certa: o usuário não pertence à clínica que o token diz.
        var a = await Semente.ClinicaAsync("TrocaA");
        var b = await Semente.ClinicaAsync("TrocaB");
        var token = Forjar(
            new Claim("sub", a.Dono.Id.ToString()), new Claim("role", "dono"), new Claim("sv", "0"),
            new Claim("clinica_id", b.Id.ToString()));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.ComToken(token).GetAsync("/api/equipe")).StatusCode);
    }

    [Fact]
    public async Task RECEPCIONISTA_NAO_GERE_A_EQUIPE_NEM_VE_A_TRILHA()
    {
        var a = await Semente.ClinicaAsync("Papel");
        var recepcao = await api.ComoAsync(a.Recepcionista.Email);

        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/equipe")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/trilha")).StatusCode);
        var criar = await recepcao.PostAsJsonAsync("/api/equipe",
            new { nome = "X", email = $"x{Guid.NewGuid():N}@teste.local", papel = "dono", senhaInicial = "senha-longa-123" });
        Assert.Equal(HttpStatusCode.Forbidden, criar.StatusCode);
    }

    [Fact]
    public async Task MUDAR_O_PAPEL_DERRUBA_O_TOKEN_ABERTO_NA_HORA()
    {
        var a = await Semente.ClinicaAsync("Sessao");
        var tokenDoMedico = await api.TokenAsync(a.Medico.Email);
        var medico = api.ComToken(tokenDoMedico);
        Assert.Equal(HttpStatusCode.OK, (await medico.GetAsync("/api/auth/eu")).StatusCode);

        var dono = await api.ComoAsync(a.Dono.Email);
        var mudou = await dono.PutAsJsonAsync($"/api/equipe/{a.Medico.Id}/papel", new { papel = "recepcionista" });
        Assert.Equal(HttpStatusCode.OK, mudou.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await medico.GetAsync("/api/auth/eu")).StatusCode);
    }

    [Fact]
    public async Task A_CLINICA_NAO_FICA_SEM_DONO()
    {
        var a = await Semente.ClinicaAsync("UltDono");
        var dono = await api.ComoAsync(a.Dono.Email);
        var resp = await dono.PutAsJsonAsync($"/api/equipe/{a.Dono.Id}/papel", new { papel = "medico" });
        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        Assert.Contains("sem dono", await resp.Content.ReadAsStringAsync());
    }

    private static string Forjar(params Claim[] claims)
    {
        var jwt = new JwtSecurityToken("carein", "carein-painel", claims, DateTime.UtcNow, DateTime.UtcNow.AddHours(1),
            new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(ApiDeTeste.ChaveJwt)),
                SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }
}
