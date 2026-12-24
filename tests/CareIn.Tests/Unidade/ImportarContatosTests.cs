using System.Text;
using CareIn.Core.Implantacao;
using CareIn.Core.Servicos;

namespace CareIn.Tests.Unidade;

/// <summary>O telefone de uma lista importada e a agenda exportada (.vcf).</summary>
public sealed class ImportarContatosTests
{
    [Theory]
    [InlineData("(84) 98888-7777", "5584988887777")]
    [InlineData("+55 84 98888-7777", "5584988887777")]
    [InlineData("5584988887777", "5584988887777")]
    [InlineData("084988887777", "5584988887777")]
    [InlineData("98888-7777", "5584988887777")]          // o DDD padrão completa
    [InlineData("8888-7777", "5584988887777")]           // e o 9 que faltava também
    [InlineData("(11) 8888-7777", "5511988887777")]
    [InlineData("3222-1100 / 98888-7777", "5584988887777")]   // vale o celular
    public void CELULAR_ENTRA_COM_DDD(string texto, string esperado) =>
        Assert.Equal(esperado, TelefoneDeContato.Ler(texto, "84").Celular);

    [Theory]
    [InlineData("98888-7777", null, "Falta o DDD")]
    [InlineData("(20) 98888-7777", "84", "DDD 20")]
    [InlineData("(84) 58888-7777", "84", "começa com 9")]
    [InlineData("+1 415 555 2671", "84", "fora do Brasil")]
    [InlineData("123", "84", "incompleto")]
    [InlineData("99999-9999", "84", "de verdade")]
    [InlineData("não tem", "84", "não é um telefone")]
    public void NUMERO_ERRADO_VIRA_ERRO_E_NUNCA_UM_NUMERO_INVENTADO(string texto, string? ddd, string trecho)
    {
        var t = TelefoneDeContato.Ler(texto, ddd);
        Assert.Null(t.Celular);
        Assert.Contains(trecho, t.Erro);
    }

    [Fact]
    public void FIXO_NAO_VIRA_WHATSAPP_E_VAZIO_NAO_E_ERRO()
    {
        var fixo = TelefoneDeContato.Ler("3222-1100", "84");
        Assert.Equal((null, "(84) 3222-1100", null), (fixo.Celular, fixo.Fixo, fixo.Erro));
        Assert.Null(TelefoneDeContato.Ler(" ", null).Erro);
        Assert.Contains("2 celulares", Assert.Single(TelefoneDeContato.Ler("84988887777; 84977776666", null).Avisos));
    }

    [Fact]
    public void AGENDA_DO_IPHONE_E_DO_ANDROID_ANTIGO_SAO_LIDAS()
    {
        var vcf = "BEGIN:VCARD\r\nVERSION:3.0\r\nN:Lima;Ana;;;\r\nFN:Ana Lima\r\nitem1.TEL;type=pref:+55 84 98888-7777\r\nTEL;type=HOME:3222-1100\r\n" +
                  "PHOTO;ENCODING=b:AAAA\r\n BBBB\r\nBDAY:1980-12-31\r\nEMAIL:ana@email.com\r\nEND:VCARD\r\n" +
                  "BEGIN:VCARD\r\nVERSION:2.1\r\nN;CHARSET=UTF-8;ENCODING=QUOTED-PRINTABLE:=C3=81vila;Jos=C3=A9;;;\r\nTEL;CELL:84977776666\r\nEND:VCARD\r\n" +
                  "BEGIN:VCARD\r\nVERSION:3.0\r\nORG:Sem nada\r\nEND:VCARD\r\n";
        var c = LeitorDeVcard.Ler(Encoding.UTF8.GetBytes(vcf), 10);
        Assert.Equal(2, c.Count);
        Assert.Equal(("Ana Lima", "1980-12-31", "ana@email.com"), (c[0].Nome, c[0].Nascimento, c[0].Email));
        Assert.Equal(["+55 84 98888-7777", "3222-1100"], c[0].Telefones);
        Assert.Equal("José Ávila", c[1].Nome);
        Assert.Throws<RegraDeNegocioException>(() => LeitorDeVcard.Ler(Encoding.UTF8.GetBytes(vcf), 1));
    }
}
