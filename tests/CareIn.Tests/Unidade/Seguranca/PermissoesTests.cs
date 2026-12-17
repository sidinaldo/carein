using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;

namespace CareIn.Tests.Unidade.Seguranca;

/// <summary>Fase 2, bloco 1: o catálogo de permissões — papel como base, exceção por pessoa, e
/// NENHUM fallback de admin (bloqueador da auditoria do Salutem).</summary>
public sealed class PermissoesTests
{
    [Fact]
    public void PAPEL_NULO_OU_DESCONHECIDO_NAO_PODE_NADA_NEM_COM_EXCECAO()
    {
        var tudo = Enum.GetValues<Permissao>().ToDictionary(p => p, _ => true);
        foreach (var gesto in Enum.GetValues<Permissao>())
        {
            Assert.False(Permissoes.Pode(null, gesto, tudo));
            Assert.False(Permissoes.Pode((PapelUsuario)99, gesto, tudo));
        }
        Assert.Empty(Permissoes.NaApiPara(null, tudo));
    }

    [Fact]
    public void O_DONO_PODE_TUDO_E_EXCECAO_NAO_TIRA_NADA_DELE()
    {
        var nada = Enum.GetValues<Permissao>().ToDictionary(p => p, _ => false);
        Assert.All(Enum.GetValues<Permissao>(), g => Assert.True(Permissoes.Pode(PapelUsuario.Dono, g, nada)));
    }

    [Fact]
    public void A_BASE_DE_CADA_PAPEL()
    {
        Assert.Equal(["atender_conversas", "gerenciar_grade", "ver_agenda", "agendar", "forcar_encaixe", "ver_pacientes", "gerenciar_pacientes"],
            Permissoes.NaApiPara(PapelUsuario.Recepcionista));
        Assert.Equal(["ver_agenda", "ver_pacientes", "ler_prontuario", "escrever_prontuario"], Permissoes.NaApiPara(PapelUsuario.Medico));
        // A recepção nunca tem prontuário, nem por exceção forjada no banco (não se delega).
        var forjada = new Dictionary<Permissao, bool> { [Permissao.LerProntuario] = true, [Permissao.EscreverProntuario] = true };
        Assert.False(Permissoes.Pode(PapelUsuario.Recepcionista, Permissao.LerProntuario, forjada));
        Assert.False(Permissoes.Pode(PapelUsuario.Recepcionista, Permissao.EscreverProntuario, forjada));
    }

    [Theory]
    [InlineData(Permissao.GerenciarEquipe)]
    [InlineData(Permissao.ConfigurarClinica)]
    public void GESTO_INDELEGAVEL_IGNORA_A_EXCECAO(Permissao gesto)
    {
        Assert.DoesNotContain(gesto, Permissoes.Delegaveis);
        var forjada = new Dictionary<Permissao, bool> { [gesto] = true };
        Assert.False(Permissoes.Pode(PapelUsuario.Recepcionista, gesto, forjada));
        Assert.False(Permissoes.Pode(PapelUsuario.Medico, gesto, forjada));
    }

    [Fact]
    public void EXCECAO_LIGA_E_DESLIGA_GESTO_DELEGAVEL()
    {
        Assert.True(Permissoes.Pode(PapelUsuario.Medico, Permissao.Agendar,
            new Dictionary<Permissao, bool> { [Permissao.Agendar] = true }));
        Assert.False(Permissoes.Pode(PapelUsuario.Recepcionista, Permissao.AtenderConversas,
            new Dictionary<Permissao, bool> { [Permissao.AtenderConversas] = false }));
    }

    [Fact]
    public void NOME_ORFAO_NO_BANCO_E_IGNORADO()
    {
        Assert.Null(Permissoes.DoNomeDaApi("gesto_que_nao_existe_mais"));
        Assert.Equal(Permissao.ForcarEncaixe, Permissoes.DoNomeDaApi("forcar_encaixe"));
    }
}
