using CareIn.Core.Servicos;

namespace CareIn.Tests.Unidade.Prontuario;

/// <summary>O topo do prontuário: alergias e destaques vêm da anamnese ASSINADA mais recente que
/// respondeu o campo, reconhecido pelo rótulo ou pela chave; rascunho não conta.</summary>
public sealed class ResumoDoProntuarioTests
{
    private static RegistroClinicoDto Reg(long id, string tipo, string estado, string? assinado, string prof,
        params RespostaAnamnese[] respostas) =>
        new(id, tipo, estado, null, null, prof, prof, "2026-12-01 08:00", assinado, tipo == "evolucao" ? "texto" : null, null,
            tipo == "anamnese" ? respostas : null, true, false, false, false, []);

    [Fact]
    public void ALERGIA_E_MEDICAMENTOS_DA_ANAMNESE_ASSINADA_MAIS_RECENTE_E_RASCUNHO_NAO_CONTA()
    {
        var resumo = ResumoDoProntuario.Montar([
            Reg(1, "anamnese", "assinado", "2026-11-02 09:00", "Dra. Carla",
                new RespostaAnamnese("alergias", "Alergias", "texto", "Penicilina"), new RespostaAnamnese("remedios", "Remédios em uso", "texto", "Losartana")),
            Reg(2, "anamnese", "assinado", "2026-12-10 10:00", "Dr. Bruno",
                new RespostaAnamnese("alergia_med", "Tem alergia a medicamento?", "texto", "Dipirona"), new RespostaAnamnese("doencas", "Doenças crônicas", "texto", "")),
            Reg(3, "anamnese", "rascunho", null, "Dr. Bruno", new RespostaAnamnese("alergias", "Alergias", "texto", "Látex")),
            Reg(4, "evolucao", "assinado", "2026-12-18 11:00", "Dra. Carla")
        ]);

        Assert.Equal("Dipirona", resumo.Alergias!.Valor);
        Assert.Equal("Anamnese de 10/12/2026 · Dr. Bruno", resumo.Alergias.Origem);
        var med = Assert.Single(resumo.Destaques);
        Assert.Equal(("Medicamentos em uso", "Losartana"), (med.Rotulo, med.Valor));
        Assert.Equal("Evolução de 18/12/2026 · Dra. Carla", resumo.UltimoRegistro);
        Assert.Equal((1, 3), (resumo.Evolucoes, resumo.Anamneses));
    }

    [Fact]
    public void SEM_ANAMNESE_ASSINADA_ALERGIA_FICA_NAO_INFORMADA_E_NAO_RESPONDIDA_COM_NAO_VIRA_NEGA()
    {
        Assert.Null(ResumoDoProntuario.Montar([Reg(1, "evolucao", "assinado", "2026-12-18 11:00", "Dra. Carla")]).Alergias);
        var nega = ResumoDoProntuario.Montar([Reg(1, "anamnese", "assinado", "2026-12-18 11:00", "Dra. Carla",
            new RespostaAnamnese("tem_alergia", "Tem alergias?", "sim_nao", "nao"))]);
        Assert.Equal("Nega alergias", nega.Alergias!.Valor);
    }
}
