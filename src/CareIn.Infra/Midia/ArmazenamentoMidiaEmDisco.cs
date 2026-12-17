using System.Security.Cryptography;
using System.Text.RegularExpressions;
using CareIn.Core.Whatsapp;

namespace CareIn.Infra.Midia;

/// <summary>Seção `Midia` da configuração.</summary>
public sealed class OpcoesMidia
{
    /// <summary>A pasta PRIVADA das mídias. Fora de qualquer pasta servida (wwwroot), no volume de
    /// dados do servidor. Relativa = a partir da pasta de trabalho do processo.</summary>
    public string Pasta { get; set; } = "dados/midias";

    /// <summary>A retenção curta (decisão do Muse): passou, o arquivo sai do disco e a linha fica
    /// registrada como apagada.</summary>
    public int RetencaoDias { get; set; } = 30;

    /// <summary>O baixador em segundo plano. Os testes desligam e chamam a rodada à mão.</summary>
    public bool BaixadorLigado { get; set; } = true;
    public int IntervaloSegundos { get; set; } = 10;
    public int MaxTentativas { get; set; } = 3;
}

/// <summary>===================== O ARMAZENAMENTO PRIVADO =====================
///
/// Um arquivo por mídia em `{pasta}/{clinica}/{aaaa}/{mm}/{sorteado}`: o nome é aleatório (128 bits),
/// SEM o nome original e SEM extensão — nada no disco diz o que é nem de quem é, e nenhum servidor
/// web o serviria com tipo. O único caminho de leitura é o download autenticado da API.
///
/// ⚠️ A CHAVE É CONFERIDA NA FORMA E NA CLÍNICA antes de virar caminho: chave de banco adulterada
/// (`../`) ou de outra clínica não abre nada.
/// =================================================================</summary>
public sealed class ArmazenamentoMidiaEmDisco(OpcoesMidia opcoes) : IArmazenamentoMidia
{
    private static readonly Regex Forma = new(@"^(\d{1,19})/\d{4}/\d{2}/[0-9a-f]{32}$", RegexOptions.Compiled);

    private string Raiz => Path.GetFullPath(opcoes.Pasta);

    public async Task<string> GravarAsync(long clinicaId, DateTime quando, byte[] conteudo, CancellationToken ct)
    {
        var chave = $"{clinicaId}/{quando:yyyy}/{quando:MM}/{Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()}";
        var caminho = Caminho(clinicaId, chave)!;
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);

        // Escreve num temporário e renomeia: arquivo pela metade nunca fica com o nome final.
        var temporario = caminho + ".parcial";
        await File.WriteAllBytesAsync(temporario, conteudo, ct);
        File.Move(temporario, caminho);
        return chave;
    }

    public Stream? Abrir(long clinicaId, string chave)
    {
        var caminho = Caminho(clinicaId, chave);
        if (caminho == null || !File.Exists(caminho)) return null;
        return new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
    }

    public void Apagar(long clinicaId, string chave)
    {
        var caminho = Caminho(clinicaId, chave);
        if (caminho != null && File.Exists(caminho)) File.Delete(caminho);
    }

    private string? Caminho(long clinicaId, string chave)
    {
        var m = Forma.Match(chave);
        if (!m.Success || m.Groups[1].Value != clinicaId.ToString(System.Globalization.CultureInfo.InvariantCulture))
            return null;

        var raiz = Raiz;
        var caminho = Path.GetFullPath(Path.Combine(raiz, chave));
        return caminho.StartsWith(raiz + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? caminho : null;
    }
}
