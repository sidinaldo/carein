namespace CareIn.Core.Seguranca;

/// <summary>Endurecimento do login (do Nexora). Complementa o rate limit por IP com um bloqueio
/// PERSISTENTE por conta: N falhas seguidas travam a conta por M minutos, de qualquer IP.</summary>
public static class PoliticaLogin
{
    public const int MaxFalhasConsecutivas = 10;
    public static readonly TimeSpan Bloqueio = TimeSpan.FromMinutes(15);

    public const int TamanhoMinimoSenha = 10;

    /// <summary>Hash descartável para gastar o MESMO tempo de PBKDF2 quando o e-mail não existe —
    /// senão a resposta mais rápida denunciaria quais contas existem.</summary>
    public static readonly string HashDummy = HashSenha.Gerar("equalizador-de-tempo-nao-e-senha-de-ninguem");

    /// <summary>joao@dominio.com -> j***@dominio.com. Nunca logar o e-mail inteiro, jamais a senha.</summary>
    public static string MascararEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return "(vazio)";
        var at = email.IndexOf('@');
        if (at <= 0) return "***";
        return $"{email[..1]}***{email[at..]}";
    }
}
