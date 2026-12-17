using System.Security.Cryptography;
using CareIn.Core.Seguranca;
using CareIn.Core.Tempo;

namespace CareIn.Tests.Unidade;

public sealed class SegurancaTests
{
    [Fact]
    public void HASH_DE_SENHA_CONFERE_SO_A_SENHA_CERTA()
    {
        var hash = HashSenha.Gerar("uma-senha-qualquer");
        Assert.True(HashSenha.Confere("uma-senha-qualquer", hash));
        Assert.False(HashSenha.Confere("outra-senha", hash));
        Assert.False(HashSenha.Confere("uma-senha-qualquer", "lixo"));
        Assert.NotEqual(hash, HashSenha.Gerar("uma-senha-qualquer")); // salt
    }

    [Fact]
    public void CIFRA_VOLTA_O_TEXTO_E_RECUSA_CHAVE_OU_FINALIDADE_ERRADA()
    {
        var chave = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var cifra = new CifraSegredos(new OpcoesCifra { ChaveCifra = chave });
        var valor = cifra.Cifrar("segredo", FinalidadeSegredo.Teste);

        Assert.StartsWith("v1.", valor);
        Assert.Equal("segredo", cifra.Decifrar(valor, FinalidadeSegredo.Teste));
        Assert.ThrowsAny<CryptographicException>(() => cifra.Decifrar(valor, "outra"));

        var outra = new CifraSegredos(new OpcoesCifra { ChaveCifra = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) });
        Assert.ThrowsAny<CryptographicException>(() => outra.Decifrar(valor, FinalidadeSegredo.Teste));
        Assert.Throws<InvalidOperationException>(() => new CifraSegredos(new OpcoesCifra { ChaveCifra = "curta" }));
    }

    [Fact]
    public void HORARIO_DA_CLINICA_EM_NATAL_E_UTC_MENOS_3()
    {
        var utc = new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);
        var local = HorarioDaClinica.ParaLocal(utc, "America/Fortaleza");
        Assert.Equal(new DateTime(2026, 12, 17, 9, 0, 0), local);
        Assert.Equal(utc, HorarioDaClinica.ParaUtc(local, "America/Fortaleza"));
        Assert.False(HorarioDaClinica.FusoValido("Marte/Olympus"));
    }

    [Fact]
    public void EMAIL_MASCARADO_NO_LOG()
    {
        Assert.Equal("j***@dominio.com", PoliticaLogin.MascararEmail("joao@dominio.com"));
    }
}
