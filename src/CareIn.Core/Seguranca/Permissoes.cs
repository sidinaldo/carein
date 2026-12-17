using System.Text.Json;
using CareIn.Core.Entidades;

namespace CareIn.Core.Seguranca;

/// <summary>===================== O QUE ALGUÉM PODE FAZER NO CAREIN =====================
///
/// Nomeado pelo GESTO, e não pelo papel (padrão do Nexora). Sai da API em snake_case
/// (`atender_conversas`), e é por esses nomes que o painel decide o que oferecer: ele pergunta
/// "posso agendar?", nunca "sou recepcionista?".
///
/// ⚠️ A ORDEM DO ENUM É A ORDEM DA LISTA que o `/api/auth/eu` devolve: gesto novo entra no fim.
/// ==============================================================================</summary>
public enum Permissao
{
    /// <summary>Dados da clínica: nome, fuso, contato. ⚠️ NÃO SE DELEGA: o fuso muda a hora que
    /// toda a agenda mostra.</summary>
    ConfigurarClinica,

    /// <summary>Convidar, mudar papel, desativar e dar exceção de permissão. ⚠️ NÃO SE DELEGA, nem
    /// por exceção: quem gerencia equipe promove um colega a dono e pede o favor de volta.</summary>
    GerenciarEquipe,

    /// <summary>A trilha de auditoria da clínica.</summary>
    VerTrilha,

    /// <summary>Os números de WhatsApp da clínica (QR e oficial).</summary>
    GerenciarConexoes,

    /// <summary>Os templates do número oficial.</summary>
    GerenciarModelos,

    /// <summary>A caixa de conversas com o paciente, e os anexos dela.</summary>
    AtenderConversas,

    /// <summary>Profissionais, especialidades e tipos de consulta.</summary>
    GerenciarCadastros,

    /// <summary>Grade semanal, exceções de dia e bloqueios.</summary>
    GerenciarGrade,

    /// <summary>Ver a agenda da clínica.</summary>
    VerAgenda,

    /// <summary>Marcar, remarcar e cancelar consulta.</summary>
    Agendar,

    /// <summary>Encaixe: marcar por cima de um conflito. Decisão explícita, e quem forçou fica na
    /// trilha.</summary>
    ForcarEncaixe,

    /// <summary>Ver e buscar pacientes (dados de cadastro; nada clínico nesta fase).</summary>
    VerPacientes,

    /// <summary>Cadastrar e editar pacientes.</summary>
    GerenciarPacientes,

    /// <summary>Ler o prontuário (Fase 4). ⚠️ NÃO SE DELEGA, e a RECEPÇÃO NUNCA TEM: além do papel, o
    /// serviço exige que a pessoa seja um PROFISSIONAL ativo da clínica. Toda leitura vai à trilha.</summary>
    LerProntuario,

    /// <summary>Escrever anamnese e evolução, assinar, adendar, anexar documento. Mesmas travas.</summary>
    EscreverProntuario
}

/// <summary>===================== QUEM PODE O QUÊ, NUM LUGAR SÓ =====================
///
/// As rotas (política por gesto), os serviços e o painel leem desta tabela. Mudar quem pode um gesto
/// é mudar UMA linha aqui.
///
/// ⚠️ SEM FALLBACK DE ADMIN (bloqueador da auditoria do Salutem): papel desconhecido, nulo ou vazio
/// não pode NADA. Não existe "se não sei o papel, trato como dono".
/// ==============================================================================</summary>
public static class Permissoes
{
    private static readonly IReadOnlyDictionary<Permissao, PapelUsuario[]> Tabela =
        new Dictionary<Permissao, PapelUsuario[]>
        {
            [Permissao.ConfigurarClinica] = [PapelUsuario.Dono],
            [Permissao.GerenciarEquipe] = [PapelUsuario.Dono],
            [Permissao.VerTrilha] = [PapelUsuario.Dono],
            [Permissao.GerenciarConexoes] = [PapelUsuario.Dono],
            [Permissao.GerenciarModelos] = [PapelUsuario.Dono],
            // A conversa é da recepção; o médico fica de fora (decisão da Fase 1).
            [Permissao.AtenderConversas] = [PapelUsuario.Dono, PapelUsuario.Recepcionista],
            [Permissao.GerenciarCadastros] = [PapelUsuario.Dono],
            // "A recepcionista monta a semana" (objetivo da Fase 2).
            [Permissao.GerenciarGrade] = [PapelUsuario.Dono, PapelUsuario.Recepcionista],
            [Permissao.VerAgenda] = [PapelUsuario.Dono, PapelUsuario.Recepcionista, PapelUsuario.Medico],
            [Permissao.Agendar] = [PapelUsuario.Dono, PapelUsuario.Recepcionista],
            [Permissao.ForcarEncaixe] = [PapelUsuario.Dono, PapelUsuario.Recepcionista],
            [Permissao.VerPacientes] = [PapelUsuario.Dono, PapelUsuario.Recepcionista, PapelUsuario.Medico],
            [Permissao.GerenciarPacientes] = [PapelUsuario.Dono, PapelUsuario.Recepcionista],
            // O dono que atende é profissional (o serviço confere o vínculo); a recepção, nunca.
            [Permissao.LerProntuario] = [PapelUsuario.Dono, PapelUsuario.Medico],
            [Permissao.EscreverProntuario] = [PapelUsuario.Dono, PapelUsuario.Medico]
        };

    /// <summary>Os gestos que o dono liga ou desliga POR PESSOA. Os dois que faltam
    /// (`ConfigurarClinica`, `GerenciarEquipe`) faltam de propósito: ver o enum.</summary>
    public static readonly Permissao[] Delegaveis =
    [
        Permissao.VerTrilha, Permissao.GerenciarConexoes, Permissao.GerenciarModelos,
        Permissao.AtenderConversas, Permissao.GerenciarCadastros, Permissao.GerenciarGrade,
        Permissao.VerAgenda, Permissao.Agendar, Permissao.ForcarEncaixe,
        Permissao.VerPacientes, Permissao.GerenciarPacientes
    ];

    public static IReadOnlyList<PapelUsuario> PapeisCom(Permissao permissao) => Tabela[permissao];

    /// <summary>Pode este gesto? O papel é a BASE; as exceções são o que o dono ligou ou desligou
    /// PARA ESTA PESSOA.
    ///
    /// ⚠️ PAPEL NULO NÃO PODE NADA, com ou sem exceção (sem fallback).
    /// ⚠️ A EXCEÇÃO NÃO ALCANÇA O DONO (tirar gesto do dono tranca a clínica para fora da própria
    ///    conta) NEM GESTO INDELEGÁVEL: uma linha forjada no banco pedindo `gerenciar_equipe` para
    ///    a recepção é ignorada AQUI, no lugar que decide.</summary>
    public static bool Pode(PapelUsuario? papel, Permissao permissao,
                            IReadOnlyDictionary<Permissao, bool>? excecoes = null)
    {
        if (papel is not { } p || !Enum.IsDefined(p)) return false;

        var daTabela = Tabela[permissao].Contains(p);
        if (p == PapelUsuario.Dono || !Delegaveis.Contains(permissao)) return daTabela;

        return excecoes is not null && excecoes.TryGetValue(permissao, out var concedida) ? concedida : daTabela;
    }

    /// <summary>O que a pessoa pode, com os nomes da API: vai ao painel, e é o MESMO cálculo da
    /// política de rota.</summary>
    public static IReadOnlyList<string> NaApiPara(PapelUsuario? papel, IReadOnlyDictionary<Permissao, bool>? excecoes = null) =>
        Enum.GetValues<Permissao>().Where(x => Pode(papel, x, excecoes)).Select(NaApi).ToList();

    public static string NaApi(Permissao permissao) => JsonNamingPolicy.SnakeCaseLower.ConvertName(permissao.ToString());

    private static readonly IReadOnlyDictionary<string, Permissao> PorNomeDaApi =
        Enum.GetValues<Permissao>().ToDictionary(NaApi);

    /// <summary>Do nome da API para o gesto, ou nulo. Nome que não existe mais (linha órfã no banco)
    /// é ignorado: não derruba o login de ninguém.</summary>
    public static Permissao? DoNomeDaApi(string? nome) =>
        nome is not null && PorNomeDaApi.TryGetValue(nome, out var p) ? p : null;
}
