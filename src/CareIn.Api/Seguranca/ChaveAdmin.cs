using System.Security.Cryptography;
using System.Text;

namespace CareIn.Api.Seguranca;

/// <summary>A chave que autoriza CRIAR CLÍNICA. Vazia = cadastro desligado (404) — e esse é o
/// padrão: um clone que alguém suba sem configurar nada não fica com criação de conta aberta.</summary>
public sealed class OpcoesCadastro
{
    public string ChaveAdministracao { get; set; } = "";
}

public static class ChaveAdmin
{
    public const string Cabecalho = "X-Chave-Admin";

    /// <summary>Compara em tempo constante (pelos hashes, que têm o mesmo tamanho).</summary>
    public static bool Confere(string? recebida, string esperada) =>
        !string.IsNullOrEmpty(esperada) && !string.IsNullOrEmpty(recebida)
        && CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(recebida)),
            SHA256.HashData(Encoding.UTF8.GetBytes(esperada)));
}
