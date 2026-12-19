using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;

namespace CareIn.Tests.Unidade.Whatsapp;

/// <summary>AS VARIÁVEIS DE UM TEMPLATE, copiado do Nexora com as variáveis da clínica.
///
/// Quem escreve usa nomes (`{{nome}}`); a Meta só entende números (`{{1}}`). Errar a ponte manda
/// "Olá Clínica Centro" para a Maria — e a Meta não reclama, porque para ela é só texto.</summary>
public class PreenchedorModeloTests
{
    private static readonly DateTime Consulta = new(2026, 3, 18, 14, 30, 0);
    private static readonly DadosDoModelo Dados = new("Maria da Silva", "Clínica Centro", "Dra. Ana Souza", Consulta);

    [Fact]
    public void AS_VARIAVEIS_SAEM_NA_ORDEM_DA_PRIMEIRA_APARICAO_E_SEM_REPETIR()
    {
        var variaveis = PreenchedorModelo.VariaveisDe(
            "Aqui é da {{clinica}}! {{ nome }}, sua consulta com {{profissional}} é {{data}} às {{hora}}, na {{clinica}}.");

        Assert.Equal(["clinica", "nome", "profissional", "data", "hora"], variaveis);
    }

    [Fact]
    public void PARA_A_META_CADA_NOME_VIRA_O_NUMERO_DA_SUA_POSICAO()
    {
        const string corpo = "Olá {{nome}}, aqui é da {{clinica}}. Até {{data}}, {{nome}}!";
        var variaveis = PreenchedorModelo.VariaveisDe(corpo);

        Assert.Equal("Olá {{1}}, aqui é da {{2}}. Até {{3}}, {{1}}!", PreenchedorModelo.ParaMeta(corpo, variaveis));
        Assert.Equal(["Maria", "Clínica Centro", "qua 18/03 às 14:30"], PreenchedorModelo.Valores(variaveis, Dados));
    }

    /// <summary>O texto que fica na conversa é o que o paciente lê: o PRIMEIRO nome dele, o nome do
    /// profissional como está no cadastro, e a data e a hora do relógio da clínica.</summary>
    [Fact]
    public void O_TEXTO_PREENCHIDO_USA_O_PRIMEIRO_NOME_E_O_HORARIO_DA_CLINICA()
    {
        Assert.Equal("Olá Maria, sua consulta com Dra. Ana Souza na Clínica Centro é qua 18/03 às 14:30. Até lá!",
            PreenchedorModelo.Preencher(
                "Olá {{nome}}, sua consulta com {{profissional}} na {{clinica}} é {{data}} às {{hora}}. Até lá!", Dados));
    }

    /// <summary>A Meta recusa parâmetro vazio (132000). Paciente sem nome de verdade vira "paciente";
    /// envio sem profissional fala em nome da clínica.</summary>
    [Fact]
    public void SEM_NOME_OU_SEM_PROFISSIONAL_O_VALOR_NUNCA_FICA_VAZIO()
    {
        var semNome = new DadosDoModelo("(84) 98888-7777", "Clínica Centro", null, Consulta);

        Assert.Equal(["paciente", "Clínica Centro"],
            PreenchedorModelo.Valores(["nome", "profissional"], semNome));
    }

    /// <summary>Sem consulta, data e hora FALHAM ALTO: um lembrete com a data errada ou vazia é pior que
    /// nenhum.</summary>
    [Fact]
    public void SEM_CONSULTA_DATA_E_HORA_FALHAM_ALTO()
    {
        var semConsulta = new DadosDoModelo("Maria", "Clínica Centro", null, null);

        Assert.Throws<RegraDeNegocioException>(() => PreenchedorModelo.Valores(["data"], semConsulta));
        Assert.Throws<RegraDeNegocioException>(() => PreenchedorModelo.Preencher("Até {{hora}}!", semConsulta));
        Assert.Equal(["Maria"], PreenchedorModelo.Valores(["nome"], semConsulta));
    }

    /// <summary>⚠️ NADA DE DADO CLÍNICO EM TEMPLATE: diagnóstico, motivo, exame, especialidade e as
    /// variáveis do CRM do Nexora não existem aqui.</summary>
    [Theory]
    [InlineData("Olá {{cpf}}, tudo bem?", "{{cpf}} não existe")]
    [InlineData("Olá {{nome}}, seu {{diagnostico}} saiu.", "{{diagnostico}} não existe")]
    [InlineData("Olá {{nome}}, sobre {{motivo}}.", "{{motivo}} não existe")]
    [InlineData("Olá {{nome}}, o {{exame}} chegou.", "{{exame}} não existe")]
    [InlineData("Olá {{nome}}, o {{vendedor}} te espera.", "{{vendedor}} não existe")]
    [InlineData("Olá {{nome}}, aqui é da {{empresa}}.", "{{empresa}} não existe")]
    [InlineData("{{nome}}, tudo bem?", "começa ou termina")]
    [InlineData("Tudo bem, {{nome}}", "começa ou termina")]
    [InlineData("   ", "Escreva o texto")]
    public void CORPO_FORA_DA_REGRA_E_RECUSADO_COM_O_QUE_CORRIGIR(string corpo, string trecho)
    {
        var erro = Assert.Throws<RegraDeNegocioException>(() => PreenchedorModelo.VariaveisDe(corpo));

        Assert.Contains(trecho, erro.Message);
    }

    [Fact]
    public void A_LISTA_FECHADA_E_EXATAMENTE_A_DA_CLINICA()
    {
        Assert.Equal(["nome", "clinica", "profissional", "data", "hora"], PreenchedorModelo.Permitidas);
    }

    [Fact]
    public void TEXTO_LIVRE_APONTA_SO_AS_DESCONHECIDAS()
    {
        Assert.Equal(["diagnostico"], PreenchedorModelo.Desconhecidas("{{nome}}, seu {{diagnostico}} e {{hora}}"));
        Assert.Empty(PreenchedorModelo.Desconhecidas("{{nome}}, tudo certo para {{data}}?"));
    }

    [Fact]
    public void CORPO_ACIMA_DO_TETO_DA_META_E_RECUSADO()
    {
        var corpo = "Oi " + new string('a', PreenchedorModelo.TetoCorpo);

        Assert.Throws<RegraDeNegocioException>(() => PreenchedorModelo.VariaveisDe(corpo));
    }

    [Fact]
    public void OS_EXEMPLOS_PARA_A_REVISAO_DA_META_NUNCA_SAO_VAZIOS()
    {
        var exemplos = PreenchedorModelo.Exemplos(PreenchedorModelo.Permitidas);

        Assert.Equal(5, exemplos.Count);
        Assert.All(exemplos, e => Assert.False(string.IsNullOrWhiteSpace(e)));
    }

    [Theory]
    [InlineData("Lembrete da consulta", "lembrete_da_consulta")]
    [InlineData("  Confirmação  de   Horário!! ", "confirmacao_de_horario")]
    [InlineData("Retorno_2026", "retorno_2026")]
    public void O_NOME_VIRA_O_DA_META(string informado, string esperado)
    {
        Assert.Equal(esperado, PreenchedorModelo.NomeParaMeta(informado));
    }

    [Fact]
    public void NOME_SEM_LETRA_NEM_NUMERO_E_RECUSADO()
    {
        Assert.Throws<RegraDeNegocioException>(() => PreenchedorModelo.NomeParaMeta("!!! ---"));
    }

    [Fact]
    public void A_PREVIA_MOSTRA_O_QUE_O_PACIENTE_LE_POR_NOME_OU_NUMERADO_SEM_CHAVES_CRUAS()
    {
        var porNome = PreenchedorModelo.Previa("Olá {{nome}}, sua consulta na {{clinica}} é em {{data}} às {{hora}}.", [], "Clínica Sol");
        Assert.DoesNotContain("{{", porNome);
        Assert.StartsWith("Olá Maria, sua consulta na Clínica Sol é em ", porNome);
        Assert.EndsWith(" às 15:30.", porNome);

        var numerado = PreenchedorModelo.Previa("Olá {{1}}, até {{2}}. {{9}}", ["nome", "hora"], "Clínica Sol");
        Assert.Equal("Olá Maria, até 15:30. …", numerado);
    }

    /// <summary>Prévia com data passada parece erro (Muse): o exemplo é o próximo dia útil a partir de
    /// depois de amanhã, às 15:30, escrito como o paciente lê ("seg 21/12").</summary>
    [Fact]
    public void O_EXEMPLO_DA_PREVIA_E_FUTURO_E_LEGIVEL()
    {
        var sabado = new DateTime(2026, 12, 19, 21, 0, 0, DateTimeKind.Utc);
        var dados = PreenchedorModelo.DadosDeExemplo("Clínica Sol", sabado);
        Assert.Equal(new DateTime(2026, 12, 21, 15, 30, 0), dados.Horario);
        Assert.Equal("Sua consulta é seg 21/12 às 15:30.",
            PreenchedorModelo.Preencher("Sua consulta é {{data}} às {{hora}}.", dados));
        Assert.True(PreenchedorModelo.DadosDeExemplo("x").Horario > DateTime.UtcNow);
        // Texto sem {{hora}}: a data leva a hora junto, para "sua consulta das ..." não ficar sem hora.
        Assert.Equal("Sua consulta das seg 21/12 às 15:30 vai atrasar.",
            PreenchedorModelo.Preencher("Sua consulta das {{data}} vai atrasar.", dados));
        Assert.Equal(["seg 21/12 às 15:30"], PreenchedorModelo.Valores(["data"], dados));
    }

    [Theory]
    [InlineData("lembrete_da_consulta", "Lembrete da consulta")]
    [InlineData("retorno__agendado_", "Retorno agendado")]
    public void O_NOME_DA_META_VIRA_NOME_LEGIVEL(string meta, string esperado)
    {
        Assert.Equal(esperado, PreenchedorModelo.NomeLegivel(meta));
    }
}
