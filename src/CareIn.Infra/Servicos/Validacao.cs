using System.Net.Mail;
using System.Text.RegularExpressions;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;

namespace CareIn.Infra.Servicos;

/// <summary>As validações de entrada usadas por mais de um serviço, com frase para gente.</summary>
internal static partial class Validacao
{
    public static string Nome(string? nome, string campo = "nome")
    {
        var limpo = nome?.Trim();
        if (string.IsNullOrEmpty(limpo)) throw new RegraDeNegocioException($"Informe o {campo}.");
        if (limpo.Length > 120) throw new RegraDeNegocioException($"O {campo} passa de 120 caracteres.");
        return limpo;
    }

    /// <summary>E-mail aparado e minúsculo — o banco exige minúsculo (CHECK) e o índice único conta com isso.</summary>
    public static string Email(string? email)
    {
        var limpo = email?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(limpo) || limpo.Length > 200 || !MailAddress.TryCreate(limpo, out _))
            throw new RegraDeNegocioException("Informe um e-mail válido.");
        return limpo;
    }

    public static string Senha(string? senha)
    {
        if (senha is null || senha.Length < PoliticaLogin.TamanhoMinimoSenha)
            throw new RegraDeNegocioException(
                $"A senha precisa de ao menos {PoliticaLogin.TamanhoMinimoSenha} caracteres.");
        if (senha.Length > 200) throw new RegraDeNegocioException("A senha passa de 200 caracteres.");
        return senha;
    }

    public static PapelUsuario Papel(string? papel) =>
        Papeis.DoTexto(papel?.Trim().ToLowerInvariant())
        ?? throw new RegraDeNegocioException(
            $"Papel desconhecido. Use um destes: {string.Join(", ", Papeis.Todos)}.");

    public static string Slug(string? slug)
    {
        var limpo = slug?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(limpo) || limpo.Length > 60 || !RegexSlug().IsMatch(limpo))
            throw new RegraDeNegocioException(
                "O endereço da clínica aceita só letras minúsculas sem acento, números e hífen (ex.: clinica-bem-estar).");
        return limpo;
    }

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex RegexSlug();
}
