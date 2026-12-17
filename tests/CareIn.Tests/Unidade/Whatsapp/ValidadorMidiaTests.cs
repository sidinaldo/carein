using CareIn.Core.Entidades;
using CareIn.Core.Whatsapp;

namespace CareIn.Tests.Unidade.Whatsapp;

public sealed class ValidadorMidiaTests
{
    private static byte[] B(string ascii, int prefixo = 0) =>
        [.. new byte[prefixo], .. System.Text.Encoding.ASCII.GetBytes(ascii)];

    [Theory]
    [InlineData("%PDF-1.7 ...", "application/pdf")]
    [InlineData("OggS\0\u0002", "audio/ogg")]
    [InlineData("#!AMR\n", "audio/amr")]
    [InlineData("ID3\u0004", "audio/mpeg")]
    public void RECONHECE_PELO_CONTEUDO(string inicio, string esperado) =>
        Assert.Equal(esperado, ValidadorMidia.DetectarTipo(B(inicio), null));

    [Fact]
    public void IMAGENS_E_CONTEINER_MP4()
    {
        Assert.Equal("image/jpeg", ValidadorMidia.DetectarTipo([0xFF, 0xD8, 0xFF, 0xE1], null));
        Assert.Equal("image/png", ValidadorMidia.DetectarTipo([0x89, .. B("PNG\r\n"), 0x1A, 0x0A], null));
        Assert.Equal("image/webp", ValidadorMidia.DetectarTipo(B("RIFF\0\0\0\0WEBPVP8 "), null));
        Assert.Equal("video/mp4", ValidadorMidia.DetectarTipo(B("ftypisom", 4), "video/mp4"));
        Assert.Equal("video/3gpp", ValidadorMidia.DetectarTipo(B("ftyp3gp4", 4), null));
        Assert.Equal("audio/mp4", ValidadorMidia.DetectarTipo(B("ftypM4A ", 4), null));
        // O mesmo contêiner anunciado como áudio (nota de voz do iPhone): áudio.
        Assert.Equal("audio/mp4", ValidadorMidia.DetectarTipo(B("ftypisom", 4), "audio/mp4; codecs=mp4a"));
    }

    [Fact]
    public void O_RESTO_NAO_ENTRA_MESMO_ANUNCIADO_COMO_PERMITIDO()
    {
        Assert.Null(ValidadorMidia.DetectarTipo(B("MZ\u0090\0"), "image/jpeg"));        // executável
        Assert.Null(ValidadorMidia.DetectarTipo(B("PK\u0003\u0004"), "application/pdf")); // docx/zip
        Assert.Null(ValidadorMidia.DetectarTipo(B("<svg onload=alert(1)>"), "image/svg+xml"));
        Assert.Null(ValidadorMidia.DetectarTipo([], "image/jpeg"));
        Assert.All(ValidadorMidia.TiposPermitidos, t => Assert.DoesNotContain("svg", t));
    }

    [Fact]
    public void SITUACAO_DA_MENSAGEM_NUMA_PALAVRA()
    {
        var agora = DateTime.UtcNow;
        Assert.Equal("recebida", SituacaoMensagem.De(DirecaoMensagem.Entrada, null, null, null, null, null));
        Assert.Equal("nao_saiu", SituacaoMensagem.De(DirecaoMensagem.Saida, null, "opt-out", null, null, agora));
        Assert.Equal("enviando", SituacaoMensagem.De(DirecaoMensagem.Saida, 1, null, agora, null, null));
        Assert.Equal("enviada", SituacaoMensagem.De(DirecaoMensagem.Saida, 2, null, agora, agora, null));
        Assert.Equal("entregue", SituacaoMensagem.De(DirecaoMensagem.Saida, 3, null, agora, agora, null));
        Assert.Equal("lida", SituacaoMensagem.De(DirecaoMensagem.Saida, 4, null, agora, agora, null));
        Assert.Equal("falhou", SituacaoMensagem.De(DirecaoMensagem.Saida, 0, "recusou", agora, null, null));
        Assert.Equal("incerta", SituacaoMensagem.De(DirecaoMensagem.Saida, 0, EnviadorMensagem.MotivoIncerto, agora, null, null));
        // O status da Meta chegou depois da incerteza: chegou.
        Assert.Equal("entregue", SituacaoMensagem.De(DirecaoMensagem.Saida, 3, EnviadorMensagem.MotivoIncerto, agora, null, null));
        // Enviada pelo celular (sem origem do CareIn).
        Assert.Equal("enviada", SituacaoMensagem.De(DirecaoMensagem.Saida, null, null, null, null, null));
    }
}
