using System.Security.Cryptography;
using System.Text;

namespace CareIn.Core.Seguranca;

/// <summary>A chave MESTRA do prontuário, separada da `Segredos:ChaveCifra` de propósito (decisão do
/// bloco 3): vazar a chave dos tokens do WhatsApp não abre prontuário, e vice-versa.
///
/// `ChaveMestra`: 32 bytes em base64 (`openssl rand -base64 32`), no gerenciador de senhas, SEPARADA
/// do backup do banco. `ChaveMestraAnterior`: só durante a troca da mestra — a chave de clínica
/// embrulhada pela anterior é aberta por ela e reembrulhada pela atual no primeiro uso.</summary>
public sealed class OpcoesProntuario
{
    public string ChaveMestra { get; set; } = "";
    public string? ChaveMestraAnterior { get; set; }

    /// <summary>A pasta PRIVADA dos documentos do prontuário (cifrados). Entra INTEIRA no backup: a
    /// retenção é de 20 anos, sem a rotação curta das mídias do WhatsApp.</summary>
    public string Pasta { get; set; } = "dados/prontuario";
    public int MaxBytesDocumento { get; set; } = 16 * 1024 * 1024;
}

/// <summary>===================== A CIFRA DO PRONTUÁRIO =====================
///
/// Envelope: cada clínica tem uma CHAVE DE DADOS (32 bytes sorteados pelo servidor, com versão) e ela
/// fica no banco EMBRULHADA pela chave mestra. O conteúdo clínico é AES-GCM com a chave da clínica e
/// um dado associado que amarra clínica e paciente: o texto cifrado copiado para outro paciente (ou
/// outra clínica) não abre.
///
///   • trocar a MESTRA = reembrulhar as chaves das clínicas (barato, nada do conteúdo muda);
///   • trocar a chave da CLÍNICA = versão nova para o que for escrito daí em diante; o antigo
///     continua aberto pela versão dele.
///
/// ⚠️ SEM A MESTRA, O BACKUP NÃO DEVOLVE PRONTUÁRIO NENHUM.
/// ==========================================================================</summary>
public sealed class CifraProntuario
{
    private const int TamanhoNonce = 12;
    private const int TamanhoTag = 16;

    private readonly (string Id, byte[] Chave) mestra;
    private readonly (string Id, byte[] Chave)? anterior;

    public CifraProntuario(OpcoesProntuario opcoes)
    {
        mestra = Mestra(opcoes.ChaveMestra, "Prontuario:ChaveMestra");
        anterior = string.IsNullOrWhiteSpace(opcoes.ChaveMestraAnterior)
            ? null : Mestra(opcoes.ChaveMestraAnterior, "Prontuario:ChaveMestraAnterior");
    }

    private static (string, byte[]) Mestra(string? base64, string nome)
    {
        byte[]? bytes = null;
        if (!string.IsNullOrWhiteSpace(base64))
        {
            try { bytes = Convert.FromBase64String(base64.Trim()); }
            catch (FormatException) { bytes = null; }
        }
        if (bytes is not { Length: 32 })
            throw new InvalidOperationException(
                $"{nome} precisa de 32 bytes em base64. Gere com `openssl rand -base64 32` e guarde no "
              + "gerenciador de senhas, SEPARADA do backup do banco.");
        // O id da mestra (8 hex do SHA-256) vai junto da chave embrulhada: diz qual mestra a abre.
        return (Convert.ToHexStringLower(SHA256.HashData(bytes))[..8], bytes);
    }

    public static byte[] NovaChaveDeClinica() => RandomNumberGenerator.GetBytes(32);

    private static string Aad(long clinicaId, int versao) => $"prontuario.chave:{clinicaId}:{versao}";

    /// <summary>`m{id-da-mestra}.` + base64(nonce + cifrado + tag).</summary>
    public string Embrulhar(byte[] chaveDaClinica, long clinicaId, int versao) =>
        $"m{mestra.Id}." + Convert.ToBase64String(Selar(mestra.Chave, chaveDaClinica, Aad(clinicaId, versao)));

    /// <summary>Abre a chave da clínica. `PrecisaReembrulhar` = estava pela mestra anterior.</summary>
    public (byte[] Chave, bool PrecisaReembrulhar) Desembrulhar(string embrulhada, long clinicaId, int versao)
    {
        var ponto = embrulhada.IndexOf('.');
        if (!embrulhada.StartsWith('m') || ponto < 2) throw new CryptographicException("Chave de clínica em formato desconhecido.");
        var id = embrulhada[1..ponto];
        var dados = Convert.FromBase64String(embrulhada[(ponto + 1)..]);
        if (id == mestra.Id) return (Abrir(mestra.Chave, dados, Aad(clinicaId, versao)), false);
        if (anterior is { } a && id == a.Id) return (Abrir(a.Chave, dados, Aad(clinicaId, versao)), true);
        throw new CryptographicException("A chave do prontuário desta clínica foi embrulhada por outra chave mestra.");
    }

    // ==================================================================== conteúdo
    /// <summary>Amarra clínica, paciente e o PRÓPRIO registro: o texto copiado para outro registro não abre.</summary>
    public static string AadRegistro(long clinicaId, long pacienteId, long registroId) =>
        $"prontuario.registro:{clinicaId}:{pacienteId}:{registroId}";
    /// <summary>O documento é amarrado pela chave do arquivo (sorteada, única).</summary>
    public static string AadDocumento(long clinicaId, long pacienteId, string arquivoChave) =>
        $"prontuario.documento:{clinicaId}:{pacienteId}:{arquivoChave}";

    /// <summary>Texto clínico → `p{versao}.` + base64. A versão diz qual chave da clínica o abre.</summary>
    public static string CifrarTexto(byte[] chave, int versao, string texto, string aad) =>
        $"p{versao}." + Convert.ToBase64String(Selar(chave, Encoding.UTF8.GetBytes(texto), aad));

    public static int VersaoDoTexto(string cifrado)
    {
        var ponto = cifrado.IndexOf('.');
        if (!cifrado.StartsWith('p') || ponto < 2 || !int.TryParse(cifrado.AsSpan(1, ponto - 1), out var v))
            throw new CryptographicException("Conteúdo do prontuário em formato desconhecido.");
        return v;
    }

    public static string DecifrarTexto(byte[] chave, string cifrado, string aad)
    {
        var ponto = cifrado.IndexOf('.');
        return Encoding.UTF8.GetString(Abrir(chave, Convert.FromBase64String(cifrado[(ponto + 1)..]), aad));
    }

    public static byte[] Selar(byte[] chave, byte[] claro, string aad)
    {
        var nonce = RandomNumberGenerator.GetBytes(TamanhoNonce);
        var tudo = new byte[TamanhoNonce + claro.Length + TamanhoTag];
        nonce.CopyTo(tudo, 0);
        using var gcm = new AesGcm(chave, TamanhoTag);
        gcm.Encrypt(nonce, claro, tudo.AsSpan(TamanhoNonce, claro.Length), tudo.AsSpan(TamanhoNonce + claro.Length, TamanhoTag),
            Encoding.UTF8.GetBytes(aad));
        return tudo;
    }

    /// <summary>LANÇA `CryptographicException` se foi alterado, se a chave é outra ou se o dado
    /// associado (clínica, paciente) não bate.</summary>
    public static byte[] Abrir(byte[] chave, byte[] tudo, string aad)
    {
        if (tudo.Length < TamanhoNonce + TamanhoTag) throw new CryptographicException("Conteúdo truncado.");
        var n = tudo.Length - TamanhoNonce - TamanhoTag;
        var claro = new byte[n];
        using var gcm = new AesGcm(chave, TamanhoTag);
        gcm.Decrypt(tudo.AsSpan(0, TamanhoNonce), tudo.AsSpan(TamanhoNonce, n), tudo.AsSpan(TamanhoNonce + n, TamanhoTag), claro,
            Encoding.UTF8.GetBytes(aad));
        return claro;
    }
}
