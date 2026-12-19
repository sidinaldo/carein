using System.Text.RegularExpressions;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;
using CareIn.Infra.CloudApi;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>===================== OS TEMPLATES DA API OFICIAL =====================
///
/// Adaptado do `ServicoModelos` do Nexora. Roda DENTRO de requisição autenticada (só o dono): o
/// filtro global vale, e template ou conexão de outra clínica não é achado.
///
/// O que mudou da cópia:
///   • SÓ UTILIDADE (lembrete, confirmação, aviso). Marketing e autenticação não são criados aqui.
///   • Sem a escolha por automação (follow-up, NPS): quem escolhe o template de cada automação
///     clínica é a Fase 3.
///   • A decisão da Meta chega pelo webhook (`EventosDaConta`) e, de reforço, pela consulta
///     (`SincronizadorModelos` a cada rodada, e o "Atualizar" daqui, um template por vez).
///
/// ⚠️ O TEMPLATE É DA CONTA (WABA), E NÃO DO NÚMERO. A Meta o aprova para a conta inteira; a conexão
/// dona (a de menor id da conta) é a do token que o leva à revisão.
///
/// ⚠️ SEM O OFICIAL LIBERADO PELO OPERADOR, NENHUMA OPERAÇÃO (403). Nada é apagado: os templates
/// ficam no banco e voltam quando a chave for ligada.
///
/// Só o RASCUNHO é editável: depois de enviado, o texto é o que a Meta revisou.
/// ==================================================================================</summary>
public class ServicoModelos(
    CareInDbContext db,
    IContextoClinica contexto,
    TimeProvider relogio,
    IClienteCloudApi cloud,
    CifraSegredos cifra,
    IDireitoWhatsappOficial direitos) : IServicoModelos
{
    private static readonly Regex FormatoIdioma = new("^[a-z]{2,3}(_[A-Z]{2})?$", RegexOptions.Compiled);

    public const string SemNumeroOficial =
        "Template é da API oficial. Conecte um número oficial em WhatsApp antes de criar — pelo número "
      + "do QR Code, texto livre sai a qualquer hora.";

    // ==================================================================== listar
    public async Task<ModelosDaClinicaDto> ListarAsync(CancellationToken ct)
    {
        await ExigirOficialLiberadoAsync(ct);

        var numeros = await NumerosOficiaisAsync(null, ct);
        var modelos = await db.ModelosMensagem.AsNoTracking()
            .OrderBy(m => m.Nome).ThenBy(m => m.Idioma)
            .ToListAsync(ct);
        var usados = await db.Mensagens.AsNoTracking()
            .Where(m => m.ModeloId != null)
            .Select(m => m.ModeloId!.Value).Distinct()
            .ToListAsync(ct);

        var comNumero = numeros.GroupBy(n => n.WabaId).ToList();
        var semNumero = modelos.Select(m => m.WabaId)
            .Except(comNumero.Select(g => g.Key))
            .Order(StringComparer.Ordinal)
            .ToList();

        var clinica = await db.Clinicas.AsNoTracking().Where(c => c.Id == contexto.ClinicaId)
            .Select(c => c.Nome).FirstOrDefaultAsync(ct) ?? "a clínica";
        var contas = comNumero
            .Select(g => Conta(g.Key, g.ToList(), modelos, usados, clinica))
            .Concat(semNumero.Select(waba => Conta(waba, [], modelos, usados, clinica)))
            .ToList();

        return new ModelosDaClinicaDto(comNumero.Count > 1, PreenchedorModelo.Permitidas, contas,
            PreenchedorModelo.ValoresDeExemplo(clinica));
    }

    // ==================================================================== criar e editar
    public async Task<long> CriarAsync(NovoModelo novo, CancellationToken ct)
    {
        await ExigirOficialLiberadoAsync(ct);

        var numeros = await NumerosOficiaisAsync(null, ct);
        if (numeros.Count == 0) throw new RegraDeNegocioException(SemNumeroOficial, conflito: true);

        var contas = numeros.Select(n => n.WabaId).Distinct().ToList();
        var escolhida = (novo.WabaId ?? "").Trim();
        if (escolhida.Length == 0)
        {
            if (contas.Count > 1) throw new RegraDeNegocioException("Escolha em qual conta da Meta criar o template.");
            escolhida = contas[0];
        }
        else if (!contas.Contains(escolhida))
        {
            // O id da conta vem do navegador: é esta conferência que impede criar em conta alheia.
            throw new NaoEncontradoException("Conta da Meta não encontrada nesta clínica.");
        }

        var dona = numeros.First(n => n.WabaId == escolhida);
        var agora = relogio.GetUtcNow().UtcDateTime;
        var modelo = new ModeloMensagem
        {
            ClinicaId = contexto.ClinicaId,
            ConexaoId = dona.ConexaoId,
            WabaId = escolhida,
            Categoria = CategoriaModelo.Utility,
            Status = StatusModelo.Rascunho,
            CriadoEm = agora,
            AtualizadoEm = agora
        };
        Preencher(modelo, novo);
        await ExigirNomeLivreAsync(modelo, ct);

        db.ModelosMensagem.Add(modelo);
        await db.SaveChangesAsync(ct);
        return modelo.Id;
    }

    public async Task EditarAsync(long id, NovoModelo novo, CancellationToken ct)
    {
        await ExigirOficialLiberadoAsync(ct);

        var modelo = await ModeloAsync(id, ct);
        if (modelo.Status != StatusModelo.Rascunho)
            throw new RegraDeNegocioException(
                "Só o rascunho pode ser editado: depois de enviado, o texto é o que a Meta revisou. "
              + "Crie outro template.", conflito: true);
        ExigirNumeroNaConta(await NumerosOficiaisAsync(modelo.WabaId, ct));

        Preencher(modelo, novo);
        modelo.AtualizadoEm = relogio.GetUtcNow().UtcDateTime;
        await ExigirNomeLivreAsync(modelo, ct);
        await db.SaveChangesAsync(ct);
    }

    // ==================================================================== a Meta
    public async Task<ModeloDto> SubmeterAsync(long id, CancellationToken ct)
    {
        await ExigirOficialLiberadoAsync(ct);

        var modelo = await ModeloAsync(id, ct);
        if (modelo.Status != StatusModelo.Rascunho)
            throw new RegraDeNegocioException("Este template já foi enviado à Meta.", conflito: true);
        var numeros = await NumerosOficiaisAsync(modelo.WabaId, ct);
        ExigirNumeroNaConta(numeros);

        var resposta = await cloud.CriarModeloAsync(
            modelo.WabaId, Token(modelo.Conexao), modelo.Nome, TextosWhatsapp.Categoria.Texto(modelo.Categoria),
            modelo.Idioma, PreenchedorModelo.ParaMeta(modelo.Corpo, modelo.Variaveis),
            PreenchedorModelo.Exemplos(modelo.Variaveis), ct);

        modelo.IdMeta = resposta.Id;
        modelo.Status = StatusModelo.Enviado;
        // `utility` às vezes sai aprovado na hora.
        RevisaoModelo.Aplicar(modelo, resposta.Status, resposta.MotivoRejeicao);
        modelo.AtualizadoEm = relogio.GetUtcNow().UtcDateTime;

        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId,
            AcoesTrilha.ModeloSubmetido, $"modelo:{modelo.Id}");
        await db.SaveChangesAsync(ct);
        return Dto(modelo, numeros.Count > 0, false);
    }

    /// <summary>A consulta de reforço, um template: o webhook da decisão pode não ter chegado.</summary>
    public async Task<ModeloDto> AtualizarAsync(long id, CancellationToken ct)
    {
        await ExigirOficialLiberadoAsync(ct);

        var modelo = await ModeloAsync(id, ct);
        var numeros = await NumerosOficiaisAsync(modelo.WabaId, ct);
        var usado = await db.Mensagens.AnyAsync(m => m.ModeloId == id, ct);

        if (modelo.IdMeta == null) return Dto(modelo, numeros.Count > 0, usado);

        var lido = await cloud.LerModeloAsync(modelo.IdMeta, Token(modelo.Conexao), ct);
        if (RevisaoModelo.Aplicar(modelo, lido.Status, lido.MotivoRejeicao))
        {
            modelo.AtualizadoEm = relogio.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }

        return Dto(modelo, numeros.Count > 0, usado);
    }

    /// <summary>Aprovado ou recusado, sai da Meta PRIMEIRO: apagar só daqui deixaria um template que
    /// continua lá. Em revisão não (quem decide é a Meta), e o que já foi enviado a pacientes
    /// também não: está no histórico das conversas.</summary>
    public async Task ExcluirAsync(long id, CancellationToken ct)
    {
        await ExigirOficialLiberadoAsync(ct);

        var modelo = await ModeloAsync(id, ct);
        if (modelo.Status == StatusModelo.Enviado)
            throw new RegraDeNegocioException(
                "Este template está em revisão na Meta. Espere a decisão dela para apagar.", conflito: true);
        if (await db.Mensagens.AnyAsync(m => m.ModeloId == id, ct))
            throw new RegraDeNegocioException(
                "Este template já foi enviado a pacientes e fica no histórico das conversas.", conflito: true);
        if (await db.ConfiguracoesLembretes.AnyAsync(c => c.ModeloVesperaId == id || c.ModeloDuasHorasId == id, ct))
            throw new RegraDeNegocioException(
                "Este template é usado pelos lembretes. Troque-o na configuração dos lembretes antes de apagar.", conflito: true);

        if (modelo.IdMeta != null)
            await cloud.ApagarModeloAsync(modelo.WabaId, Token(modelo.Conexao), modelo.Nome, modelo.IdMeta, ct);

        db.ModelosMensagem.Remove(modelo);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId,
            AcoesTrilha.ModeloExcluido, $"modelo:{modelo.Id}:{modelo.Nome}");
        await db.SaveChangesAsync(ct);
    }

    // ==================================================================== testar
    /// <summary>Manda o template APROVADO, com os dados de exemplo (paciente "Maria", horário de
    /// exemplo, nome real da clínica), ao número que a pessoa digitou — o celular dela ou da clínica.
    /// Não vira conversa nem mensagem de paciente; fica só na trilha (sem o número).</summary>
    public async Task<TesteDeModeloDto> TestarAsync(long id, TesteDeModelo teste, CancellationToken ct)
    {
        await ExigirOficialLiberadoAsync(ct);
        var modelo = await ModeloAsync(id, ct);
        if (modelo.Status != StatusModelo.Aprovado)
            throw new RegraDeNegocioException("Só dá para testar template aprovado pela Meta.", conflito: true);
        if (!CanonicalizadorTelefone.EhValido(teste.Telefone))
            throw new RegraDeNegocioException("Digite um celular com DDD, ex.: (84) 98888-7777.");
        var numeros = await NumerosOficiaisAsync(modelo.WabaId, ct);
        ExigirNumeroNaConta(numeros);
        var saida = await db.Conexoes.AsNoTracking().Where(c => c.Id == numeros[0].ConexaoId).FirstAsync(ct);
        if (saida.PhoneNumberId is null || saida.AccessTokenCifrado is null)
            throw new RegraDeNegocioException("O número oficial desta conta ainda não tem as credenciais da Meta. Abra Conexão › Detalhes.", conflito: true);

        var clinica = await db.Clinicas.AsNoTracking().Where(c => c.Id == contexto.ClinicaId).Select(c => c.Nome).FirstAsync(ct);
        var dados = PreenchedorModelo.DadosDeExemplo(clinica);
        var para = CanonicalizadorTelefone.Canonicalizar(teste.Telefone!);
        try
        {
            await cloud.EnviarModeloAsync(saida.PhoneNumberId, Token(saida), para, modelo.Nome, modelo.Idioma,
                PreenchedorModelo.Valores(modelo.Variaveis, dados), ct);
        }
        catch (IntegracaoWhatsAppException e)
        {
            throw new RegraDeNegocioException($"A Meta não enviou o teste: {e.Message}", conflito: true);
        }
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.ModeloTestado, $"modelo:{modelo.Id}");
        await db.SaveChangesAsync(ct);
        return new TesteDeModeloDto(CanonicalizadorTelefone.Formatar(para), PreenchedorModelo.Previa(modelo.Corpo, modelo.Variaveis, clinica));
    }

    // ==================================================================== apoio
    /// <summary>403: não é o estado do template que impede, é a clínica que não tem o recurso.</summary>
    private async Task ExigirOficialLiberadoAsync(CancellationToken ct)
    {
        if (!await direitos.LiberadoAsync(contexto.ClinicaId, ct))
            throw new RecursoNaoLiberadoException(OficialForaDoPlano.Motivo);
    }

    private sealed record NumeroOficial(long ConexaoId, string WabaId, string Nome, string? Numero);

    /// <summary>Os números oficiais da clínica — todos, ou só os de uma conta —, do mais antigo ao
    /// mais novo. O primeiro de cada conta é o dono do template que nasce nela.</summary>
    private async Task<List<NumeroOficial>> NumerosOficiaisAsync(string? daConta, CancellationToken ct)
    {
        var consulta = db.Conexoes.AsNoTracking()
            .Where(c => c.Canal == CanalWhatsapp.CloudApi && c.WabaId != null);
        if (daConta != null) consulta = consulta.Where(c => c.WabaId == daConta);

        return await consulta
            .OrderBy(c => c.Id)
            .Select(c => new NumeroOficial(c.Id, c.WabaId!, c.Nome, c.Numero))
            .ToListAsync(ct);
    }

    /// <summary>Sem número na conta, o template não se edita nem vai à revisão: não haveria por onde
    /// enviá-lo, e a revisão sairia pelo token de um número que já está em outra conta.</summary>
    private static void ExigirNumeroNaConta(List<NumeroOficial> numeros)
    {
        if (numeros.Count > 0) return;
        throw new RegraDeNegocioException(
            "Nenhum número desta clínica está nesta conta da Meta: o template fica só para consulta.",
            conflito: true);
    }

    private static ContaDosModelosDto Conta(
        string wabaId, List<NumeroOficial> numeros, List<ModeloMensagem> modelos, List<long> usados, string clinica)
    {
        var semNumero = numeros.Count == 0;
        return new ContaDosModelosDto(
            wabaId,
            $"Conta da Meta …{(wabaId.Length > 4 ? wabaId[^4..] : wabaId)}",
            numeros.Select(n => new NumeroDaContaDto(n.ConexaoId, n.Nome, n.Numero)).ToList(),
            semNumero,
            semNumero
                ? "Sem número nesta conta: nenhum número da clínica envia estes templates. Eles ficam para "
                + "consulta e para apagar."
                : null,
            modelos.Where(m => m.WabaId == wabaId).Select(m => Dto(m, !semNumero, usados.Contains(m.Id), clinica)).ToList());
    }

    private async Task<ModeloMensagem> ModeloAsync(long id, CancellationToken ct) =>
        await db.ModelosMensagem.Include(m => m.Conexao).FirstOrDefaultAsync(m => m.Id == id, ct)
        ?? throw new NaoEncontradoException("Template não encontrado.");

    private string Token(Conexao conexao) =>
        cifra.Decifrar(conexao.AccessTokenCifrado!, FinalidadeSegredo.AccessToken);

    private static void Preencher(ModeloMensagem modelo, NovoModelo novo)
    {
        var corpo = (novo.Corpo ?? "").Trim();
        modelo.Nome = PreenchedorModelo.NomeParaMeta(novo.Nome);
        modelo.Idioma = IdiomaDe(novo.Idioma);
        modelo.Variaveis = PreenchedorModelo.VariaveisDe(corpo).ToArray();
        modelo.Corpo = corpo;
    }

    private async Task ExigirNomeLivreAsync(ModeloMensagem modelo, CancellationToken ct)
    {
        var repetido = await db.ModelosMensagem.AnyAsync(m =>
            m.Id != modelo.Id && m.WabaId == modelo.WabaId && m.Nome == modelo.Nome && m.Idioma == modelo.Idioma, ct);
        if (repetido)
            throw new RegraDeNegocioException(
                $"Já existe um template \"{modelo.Nome}\" em {modelo.Idioma} nesta conta da Meta.", conflito: true);
    }

    private static string IdiomaDe(string? idioma)
    {
        var i = (idioma ?? "").Trim();
        if (i.Length == 0) return "pt_BR";
        if (!FormatoIdioma.IsMatch(i))
            throw new RegraDeNegocioException("Idioma inválido. Use o código da Meta, como pt_BR.");
        return i;
    }

    private static ModeloDto Dto(ModeloMensagem m, bool temNumero, bool usado, string clinica = "a clínica")
    {
        var (status, tom) = RevisaoModelo.Rotulo(m.Status);
        var qualidade = SituacaoNaMeta.QualidadeDoModelo(m.Qualidade);

        return new ModeloDto(
            m.Id, m.Nome, TextosWhatsapp.Categoria.Texto(m.Categoria), m.Idioma, m.Corpo, m.Variaveis,
            TextosWhatsapp.StatusModelo.Texto(m.Status), status, tom, m.MotivoRejeicao,
            qualidade?.Rotulo, qualidade?.Tom, m.AtualizadoEm,
            PodeEditar: temNumero && m.Status == StatusModelo.Rascunho,
            PodeSubmeter: temNumero && m.Status == StatusModelo.Rascunho,
            PodeAtualizar: temNumero && m.Status == StatusModelo.Enviado,
            PodeExcluir: m.Status != StatusModelo.Enviado && !usado,
            UsadoPor: usado ? "Já enviado a pacientes: fica no histórico das conversas." : null,
            Titulo: PreenchedorModelo.NomeLegivel(m.Nome),
            Previa: PreenchedorModelo.Previa(m.Corpo, m.Variaveis, clinica));
    }
}
