using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using Microsoft.IdentityModel.Tokens;

namespace CareIn.Api.Seguranca;

public sealed class OpcoesJwt
{
    /// <summary>≥ 32 caracteres; vem do user-secrets (dev) ou do `.env` (produção). Do CAREIN.</summary>
    public string Chave { get; set; } = "";
    public string Emissor { get; set; } = "carein";
    public string Audiencia { get; set; } = "carein-painel";
    public int HorasDeValidade { get; set; } = 12; // um turno de clínica
}

/// <summary>Emite o JWT. Fica na Api de propósito: token é detalhe do transporte HTTP. Quem decide
/// se a senha confere é o `IServicoAutenticacao`.</summary>
public sealed class GeradorToken(OpcoesJwt opcoes, TimeProvider relogio)
{
    public TimeSpan Validade => TimeSpan.FromHours(opcoes.HorasDeValidade);

    public (string Token, DateTime ExpiraEm) Gerar(UsuarioAutenticado u)
    {
        var expira = relogio.GetUtcNow().UtcDateTime.AddHours(opcoes.HorasDeValidade);

        Claim[] claims =
        [
            new(ClaimsDoToken.Usuario, u.Id.ToString()),
            new(ClaimsDoToken.Nome, u.Nome),
            new(ClaimsDoToken.Email, u.Email),
            new(ClaimsDoToken.Papel, Papeis.Texto(u.Papel)),
            // O claim que sustenta TODO o isolamento: o filtro global do DbContext sai daqui.
            new(ClaimsDoToken.Clinica, u.ClinicaId.ToString()),
            new(ClaimsDoToken.VersaoSessao, u.VersaoSessao.ToString())
        ];

        var jwt = new JwtSecurityToken(
            issuer: opcoes.Emissor,
            audience: opcoes.Audiencia,
            claims: claims,
            notBefore: relogio.GetUtcNow().UtcDateTime,
            expires: expira,
            signingCredentials: new SigningCredentials(Chave(opcoes), SecurityAlgorithms.HmacSha256));

        return (new JwtSecurityTokenHandler().WriteToken(jwt), expira);
    }

    public static SymmetricSecurityKey Chave(OpcoesJwt opcoes) => new(Encoding.UTF8.GetBytes(opcoes.Chave));
}
