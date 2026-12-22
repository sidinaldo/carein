using System.Security.Cryptography;
using System.Text;

namespace CareIn.Core.Seguranca;

/// <summary>A chave da `CifraSegredos`: 32 bytes em base64, em `Segredos:ChaveCifra`.
/// ⚠️ CHAVE DO CAREIN, gerada para ele. Nunca a do Nexora.</summary>
public sealed class OpcoesCifra
{
    public string ChaveCifra { get; set; } = "";
}

/// <summary>O motivo de cada segredo cifrado. Entra como dado associado do AES-GCM: um valor
/// copiado da coluna de um campo para a de outro não abre, porque o motivo não bate. Os tokens do
/// WhatsApp (Fase 1) e a anamnese (Fase 4) ganham as suas aqui.</summary>
public static class FinalidadeSegredo
{
    public const string Teste = "teste";

    /// <summary>O token de acesso da Graph API de uma conexão oficial (`conexoes.access_token_cifrado`).</summary>
    public const string AccessToken = "whatsapp.access_token";

    /// <summary>O app secret da Meta de uma conexão do modo avançado (`conexoes.app_secret_cifrado`).</summary>
    public const string AppSecret = "whatsapp.app_secret";

    /// <summary>O token de um painel de TV (`paineis_tv.token_cifrado`), para mostrar o endereço de novo.</summary>
    public const string TokenTv = "tv.token";
}

/// <summary>===================== SEGREDO CIFRADO EM REPOUSO (do Nexora) =====================
///
/// AES-GCM com uma chave da configuração, conferida na subida. Formato: `v1.` + base64(nonce de 12
/// bytes + texto cifrado + tag de 16 bytes). O prefixo de versão permite trocar de chave um dia.
///
/// ⚠️ SEM A CHAVE, O BACKUP NÃO DEVOLVE O QUE ESTIVER CIFRADO. Ela vai para o gerenciador de
/// senhas junto com a `BACKUP_SENHA`.
/// ==========================================================================================</summary>
public sealed class CifraSegredos
{
    private const string Versao = "v1.";
    private const int TamanhoNonce = 12;
    private const int TamanhoTag = 16;

    private readonly byte[] chave;

    public CifraSegredos(OpcoesCifra opcoes)
    {
        chave = ChaveValida(opcoes.ChaveCifra);
    }

    /// <summary>A chave em bytes, ou erro com o comando que a gera. Público para a API falhar alto
    /// na subida, antes de qualquer requisição.</summary>
    public static byte[] ChaveValida(string? base64)
    {
        byte[]? bytes = null;
        if (!string.IsNullOrWhiteSpace(base64))
        {
            try { bytes = Convert.FromBase64String(base64.Trim()); }
            catch (FormatException) { bytes = null; }
        }

        if (bytes == null || bytes.Length != 32)
            throw new InvalidOperationException(
                "Segredos:ChaveCifra precisa de 32 bytes em base64. Gere com "
              + "`openssl rand -base64 32` e guarde no gerenciador de senhas.");

        return bytes;
    }

    public string Cifrar(string texto, string finalidade)
    {
        var nonce = RandomNumberGenerator.GetBytes(TamanhoNonce);
        var claro = Encoding.UTF8.GetBytes(texto);
        var cifrado = new byte[claro.Length];
        var tag = new byte[TamanhoTag];

        using (var gcm = new AesGcm(chave, TamanhoTag))
            gcm.Encrypt(nonce, claro, cifrado, tag, Encoding.UTF8.GetBytes(finalidade));

        var tudo = new byte[TamanhoNonce + cifrado.Length + TamanhoTag];
        nonce.CopyTo(tudo, 0);
        cifrado.CopyTo(tudo, TamanhoNonce);
        tag.CopyTo(tudo, TamanhoNonce + cifrado.Length);

        return Versao + Convert.ToBase64String(tudo);
    }

    /// <summary>O texto de volta. LANÇA `CryptographicException` se o valor foi alterado, se a chave
    /// é outra ou se a finalidade não bate — devolver lixo seria pior.</summary>
    public string Decifrar(string valor, string finalidade)
    {
        if (!valor.StartsWith(Versao, StringComparison.Ordinal))
            throw new CryptographicException("Segredo em formato desconhecido.");

        byte[] tudo;
        try { tudo = Convert.FromBase64String(valor[Versao.Length..]); }
        catch (FormatException) { throw new CryptographicException("Segredo em formato desconhecido."); }

        if (tudo.Length < TamanhoNonce + TamanhoTag)
            throw new CryptographicException("Segredo truncado.");

        var tamanhoCifrado = tudo.Length - TamanhoNonce - TamanhoTag;
        var claro = new byte[tamanhoCifrado];

        using (var gcm = new AesGcm(chave, TamanhoTag))
            gcm.Decrypt(
                tudo.AsSpan(0, TamanhoNonce),
                tudo.AsSpan(TamanhoNonce, tamanhoCifrado),
                tudo.AsSpan(TamanhoNonce + tamanhoCifrado, TamanhoTag),
                claro,
                Encoding.UTF8.GetBytes(finalidade));

        return Encoding.UTF8.GetString(claro);
    }
}
