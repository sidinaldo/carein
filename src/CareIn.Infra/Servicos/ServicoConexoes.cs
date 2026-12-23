using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Whatsapp;
using CareIn.Infra.CloudApi;
using CareIn.Infra.Evolution;
using CareIn.Infra.Persistencia;

namespace CareIn.Infra.Servicos;

/// <summary>===================== AS CONEXÕES DE WHATSAPP DA CLÍNICA (bloco 4) =====================
///
/// Extraído do `ServicoConexoes` do Nexora (~66 KB) só o fluxo do número: criar, mostrar o QR,
/// acompanhar o status, reconectar, remover; conectar com a Meta (cadastro incorporado/coexistência)
/// e o modo avançado com credenciais próprias. Saiu o que era CRM: atendente do número, menu de
/// triagem, campanha, limite por plano e canal padrão.
///
/// Roda DENTRO de requisição autenticada: o filtro global recorta a clínica do token, e id de outra
/// clínica simplesmente não existe daqui ("Conexão não encontrada", o mesmo 404 do inexistente).
///
/// ⚠️ O CANAL É ESCOLHIDO NA CRIAÇÃO E NUNCA TROCA. Não há rota de troca: trocar é criar outra e
/// remover a antiga. E o OFICIAL só nasce com a chave do operador ligada (decisão do Muse): a clínica
/// não se libera sozinha um recurso pago — o pedido é recusado com 403 ANTES de tocar na Meta.
/// ==========================================================================================</summary>
public class ServicoConexoes(
    CareInDbContext db,
    IClienteWhatsApp cliente,
    IContextoClinica contexto,
    TimeProvider relogio,
    IClienteCloudApi cloud,
    CifraSegredos cifra,
    IDireitoWhatsappOficial direitos,
    ImportacaoDoApp importacao,
    ILogger<ServicoConexoes> log,
    OpcoesMeta? meta = null,
    IWhatsAppConnectionPolicy? politicaMeta = null,
    OpcoesEvolution? evolution = null) : IServicoConexoes
{
    private const int TamanhoMinimoNome = 2;
    private const int TamanhoMaximoNome = 40;

    public const string OficialNaoLiberado =
        "O WhatsApp oficial é liberado pela equipe do CareIn. Fale com o suporte para ativá-lo na sua clínica.";

    // ==================================================================== listar
    public async Task<ConexoesDto> ListarAsync(CancellationToken ct)
    {
        var liberado = await direitos.LiberadoAsync(contexto.ClinicaId, ct);

        var linhas = await db.Conexoes.AsNoTracking()
            .OrderBy(c => c.Id)
            .Select(c => new
            {
                // Só o que a situação lê: nem cifrado o segredo sai do banco por esta consulta.
                Linha = new Conexao
                {
                    Canal = c.Canal, Status = c.Status, StatusWaba = c.StatusWaba, ParceiroRemovidoEm = c.ParceiroRemovidoEm,
                    ProblemaConferencia = c.ProblemaConferencia, ConferidoEm = c.ConferidoEm, SinalizadoEm = c.SinalizadoEm,
                    Qualidade = c.Qualidade, MotivoRestricao = c.MotivoRestricao
                },
                c.Id, c.Nome, c.Canal, c.Status, c.Numero, c.NumeroAnterior, c.PerfilNome, c.PerfilFotoUrl,
                c.ConectadoEm, c.DesconectadoEm, c.PhoneNumberId, c.WabaId, c.VerifyToken, c.WebhookVerificadoEm,
                c.ViaMeta, c.Coexistencia, c.ImportacaoPedidaEm, c.HistoricoProgresso,
                // Só SE há segredo — o valor nunca sai do banco por esta consulta.
                TokenConfigurado = c.AccessTokenCifrado != null,
                AppSecretConfigurado = c.AppSecretCifrado != null,
                // A contagem CRUA: é o que trava a remoção.
                Conversas = db.Conversas.Count(v => v.ConexaoId == c.Id),
                TemMensagem = db.Mensagens.Any(m => m.ConexaoId == c.Id),
                c.Qualidade, c.SinalizadoEm, c.LimiteEnvio, c.StatusWaba, c.MotivoRestricao, c.QualidadeAtualizadaEm,
                // O aviso crítico da Meta ainda não lido: a faixa vermelha da linha (decisão do Muse).
                Alerta = db.EventosConexao
                    .Where(e => e.ConexaoId == c.Id && e.Severidade == SeveridadeEvento.Critico && e.LidoEm == null)
                    .OrderByDescending(e => e.CriadoEm).ThenByDescending(e => e.Id)
                    .Select(e => e.Titulo)
                    .FirstOrDefault()
            })
            .ToListAsync(ct);

        var itens = linhas.Select(c =>
        {
            var motivo = MotivoParaNaoRemover(c.Conversas, c.TemMensagem);
            return new ConexaoDto(
                c.Id, c.Nome, c.Canal.ParaApi(), c.Status.ParaApi(),
                c.Numero, c.NumeroAnterior, c.PerfilNome, c.PerfilFotoUrl, c.ConectadoEm, c.DesconectadoEm,
                c.Conversas, motivo is null, motivo,
                c.PhoneNumberId, c.WabaId, c.TokenConfigurado, c.AppSecretConfigurado,
                c.VerifyToken, c.WebhookVerificadoEm, c.ViaMeta,
                OficialForaDoPlano.Bloqueia(c.Canal, liberado),
                SituacaoNaMeta.ParaTela(c.Canal, c.Qualidade, c.SinalizadoEm, c.LimiteEnvio, c.StatusWaba,
                    c.MotivoRestricao, c.QualidadeAtualizadaEm, c.Alerta),
                c.Coexistencia,
                Coexistencia.RotuloDaImportacao(c.Coexistencia, c.ImportacaoPedidaEm, c.HistoricoProgresso),
                c.Linha.ProblemaConferencia, SituacaoDoNumero.ParaTela(c.Linha, liberado));
        }).ToList();

        // A tela de templates só existe com o oficial liberado E um número oficial para usá-la.
        var templates = liberado && itens.Any(i => i.Canal == CanalWhatsapp.CloudApi.ParaApi());
        var aviso = !liberado && itens.Any(i => i.SoRecebe) ? OficialForaDoPlano.Motivo : null;

        var limite = await LimiteAsync(ct);
        return new ConexoesDto(itens, liberado, templates, liberado ? CadastroMetaDe() : null, aviso,
            limite, itens.Count, itens.Count < limite, evolution?.Configurada ?? true);
    }

    /// <summary>O botão "Conectar com a Meta" aparece quando o servidor tem o app da Meta DO CAREIN.</summary>
    private CadastroMetaDto? CadastroMetaDe() =>
        meta is { Disponivel: true } app
            ? new CadastroMetaDto(app.AppId, app.ConfigId, ClienteCloudApi.Versao,
                politicaMeta?.CanConnect(contexto.ClinicaId) ?? true,
                politicaMeta?.CanUseCoexistence(contexto.ClinicaId) ?? true)
            : null;

    // ==================================================================== criar
    public async Task<long> CriarAsync(NovaConexao nova, CancellationToken ct)
    {
        var nome = ValidarNome(nova.Nome);
        var canal = CanalDe(nova.Canal) ?? CanalWhatsapp.Evolution;

        // O oficial pedido sem a chave do operador: recusado antes de qualquer coisa.
        if (canal == CanalWhatsapp.CloudApi) await ExigirOficialLiberadoAsync(ct);

        await ExigirVagaAsync(ct);
        await ExigirNomeLivreAsync(nome, ignorarId: null, ct);

        long id;
        if (canal == CanalWhatsapp.CloudApi)
        {
            id = await CriarCloudAsync(nome, nova, ct);
        }
        else
        {
            var conexao = new Conexao
            {
                Nome = nome,
                // Provisório, trocado logo abaixo (ver SalvarComInstanciaDerivadaAsync).
                InstanceName = $"pendente-{Guid.NewGuid():N}",
                Status = StatusConexao.NaoCriada
            };
            db.Conexoes.Add(conexao);
            await SalvarComInstanciaDerivadaAsync(conexao, "carein", ct);
            id = conexao.Id;
        }

        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.ConexaoCriada,
            $"conexao:{id}:{canal.ParaApi()}");
        await db.SaveChangesAsync(ct);
        return id;
    }

    /// <summary>===================== A CONEXÃO OFICIAL NASCE CONFERIDA =====================
    /// Nada é gravado antes de a Meta confirmar: o token lê o número, o número é desta WABA, e o app
    /// ficou inscrito nos webhooks dela. Os segredos são cifrados antes do INSERT, e o `verify_token` é
    /// sorteado: é ele que a clínica cola no app da Meta.
    /// ==============================================================================</summary>
    private async Task<long> CriarCloudAsync(string nome, NovaConexao nova, CancellationToken ct)
    {
        var phoneNumberId = SoDigitos(nova.PhoneNumberId, "a identificação do número");
        var wabaId = SoDigitos(nova.WabaId, "a conta do WhatsApp Business");
        var token = Exigir(nova.AccessToken, "a chave de acesso");
        var appSecret = Exigir(nova.AppSecret, "a chave secreta do app");

        await ExigirNumeroLivreAsync(phoneNumberId, ct);

        var numero = await cloud.LerNumeroAsync(phoneNumberId, token, ct);
        if (!await cloud.NumeroEstaNaWabaAsync(wabaId, phoneNumberId, token, ct))
            throw new RegraDeNegocioException("Este número não pertence a esta conta do WhatsApp Business. Confira a conta (WABA ID).");
        await cloud.AssinarWebhooksAsync(wabaId, token, ct);

        var agora = relogio.GetUtcNow().UtcDateTime;
        var conexao = new Conexao
        {
            Nome = nome,
            Canal = CanalWhatsapp.CloudApi,
            InstanceName = $"pendente-{Guid.NewGuid():N}",
            PhoneNumberId = phoneNumberId,
            WabaId = wabaId,
            AccessTokenCifrado = cifra.Cifrar(token, FinalidadeSegredo.AccessToken),
            AppSecretCifrado = cifra.Cifrar(appSecret, FinalidadeSegredo.AppSecret),
            VerifyToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
            // SEM `Canonicalizar`: a Meta manda o número completo, com o código do país.
            Numero = numero.Numero,
            PerfilNome = numero.NomeVerificado,
            Status = StatusConexao.Conectado,
            StatusEm = agora,
            ConferidoEm = agora,
            ConectadoEm = agora
        };
        GuardarQualidade(conexao, numero);

        db.Conexoes.Add(conexao);
        await SalvarComInstanciaDerivadaAsync(conexao, "cloud", ct);
        return conexao.Id;
    }

    // ==================================================================== cadastro incorporado
    /// <summary>"Conectar com a Meta": o código que a janela da Meta devolveu vale 30 SEGUNDOS e só pode
    /// ser gasto uma vez — então tudo que dá para recusar sem a Meta vem ANTES da troca (chave do
    /// operador, nome, número em uso). A conexão nasce sem app secret e sem verify token próprios: o
    /// webhook é o do app do CareIn.</summary>
    public async Task<long> ConectarPelaMetaAsync(ConexaoPelaMeta dados, CancellationToken ct)
    {
        var app = AppDaMeta();
        await ExigirOficialLiberadoAsync(ct);
        ExigirLiberacaoDoApp(dados.Coexistencia);
        await ExigirVagaAsync(ct);
        var nome = ValidarNome(dados.Nome);
        var codigo = AutorizacaoDaMeta(dados.Codigo);
        var wabaId = IdDaMeta(dados.WabaId);

        // Só a janela do app WhatsApp Business (coexistência) pode terminar sem o id do número.
        string? phoneNumberId = null;
        if (dados.PhoneNumberId != null || !dados.Coexistencia)
            phoneNumberId = IdDaMeta(dados.PhoneNumberId);

        await ExigirNomeLivreAsync(nome, ignorarId: null, ct);
        if (phoneNumberId != null) await ExigirNumeroLivreAsync(phoneNumberId, ct);

        var token = await cloud.TrocarCodigoAsync(app.AppId, app.AppSecret, codigo, ct);
        await ExigirDonoLiberadoAsync(wabaId, token, ct);
        if (phoneNumberId == null)
        {
            phoneNumberId = await NumeroDoAppAsync(wabaId, token, ct);
            await ExigirNumeroLivreAsync(phoneNumberId, ct);
        }
        var numero = await PrepararNumeroNaMetaAsync(wabaId, phoneNumberId, token, !dados.Coexistencia, ct);

        var agora = relogio.GetUtcNow().UtcDateTime;
        var conexao = new Conexao
        {
            Nome = nome,
            Canal = CanalWhatsapp.CloudApi,
            ViaMeta = true,
            InstanceName = $"pendente-{Guid.NewGuid():N}",
            PhoneNumberId = phoneNumberId,
            WabaId = wabaId,
            AccessTokenCifrado = cifra.Cifrar(token, FinalidadeSegredo.AccessToken),
            Numero = numero.Numero,
            PerfilNome = numero.NomeVerificado,
            Status = StatusConexao.Conectado,
            StatusEm = agora,
            ConferidoEm = agora,
            ConectadoEm = agora,
            Coexistencia = dados.Coexistencia
        };
        GuardarQualidade(conexao, numero);

        db.Conexoes.Add(conexao);
        await SalvarComInstanciaDerivadaAsync(conexao, "cloud", ct);

        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.ConexaoCriada,
            $"conexao:{conexao.Id}:cloud_api:meta");
        await db.SaveChangesAsync(ct);

        // A agenda e o histórico do app, só DEPOIS de gravar: o que chegar pelo webhook já acha a conexão.
        if (dados.Coexistencia)
            await importacao.PedirAsync(conexao.Id, phoneNumberId, token, CancellationToken.None);

        return conexao.Id;
    }

    /// <summary>O número que veio do app, quando a janela da Meta não devolveu o id dele: o único da
    /// conta que ainda não está no CareIn. Nenhum ou mais de um, recusa sem gravar.</summary>
    private async Task<string> NumeroDoAppAsync(string wabaId, string token, CancellationToken ct)
    {
        IReadOnlyList<NumeroDaWaba> numeros;
        try
        {
            numeros = await cloud.NumerosDaWabaAsync(wabaId, token, ct);
        }
        catch (IntegracaoWhatsAppException ex) when (ex.InnerException == null)
        {
            throw new IntegracaoWhatsAppException(
                "A Meta não liberou o número escolhido para o CareIn. Clique em Conectar com a Meta de novo; "
              + "se repetir, fale com o suporte.", ex);
        }

        var ids = numeros.Select(n => n.Id).ToList();
        var usados = await db.Conexoes.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.PhoneNumberId != null && ids.Contains(c.PhoneNumberId))
            .Select(c => c.PhoneNumberId!)
            .ToListAsync(ct);
        var livres = numeros.Where(n => !usados.Contains(n.Id)).ToList();

        if (livres.Count == 1) return livres[0].Id;
        if (livres.Count == 0)
            throw new RegraDeNegocioException("A Meta não devolveu o número do app. Clique em Conectar com a Meta de novo.");
        throw new RegraDeNegocioException(
            "Esta conta da Meta tem mais de um número livre. Clique em Conectar com a Meta de novo e escolha o número na janela.");
    }

    /// <summary>"Reconectar com a Meta": renova o acesso de uma conexão feita pelo botão. Exige o MESMO
    /// número. Não pergunta pela chave do operador: a conexão já existe, e desligada ela só recebe.</summary>
    public async Task ReconectarPelaMetaAsync(long conexaoId, ReconexaoPelaMeta dados, CancellationToken ct)
    {
        var app = AppDaMeta();
        var conexao = await MinhaConexaoAsync(conexaoId, ct);
        if (!conexao.ViaMeta)
            throw new RegraDeNegocioException(
                "Esta conexão foi ligada pelo modo avançado: para trocar a chave de acesso, abra Configuração avançada.", conflito: true);

        ExigirLiberacaoDoApp(conexao.Coexistencia);
        var codigo = AutorizacaoDaMeta(dados.Codigo);
        var phoneNumberId = dados.PhoneNumberId == null && conexao.Coexistencia && conexao.PhoneNumberId != null
            ? conexao.PhoneNumberId
            : IdDaMeta(dados.PhoneNumberId);
        var wabaId = IdDaMeta(dados.WabaId);
        if (phoneNumberId != conexao.PhoneNumberId)
            throw new RegraDeNegocioException(
                $"Na janela da Meta, escolha o mesmo número desta conexão ({conexao.Numero ?? conexao.Nome}).", conflito: true);

        var token = await cloud.TrocarCodigoAsync(app.AppId, app.AppSecret, codigo, ct);
        await ExigirDonoLiberadoAsync(wabaId, token, ct);
        var numero = await PrepararNumeroNaMetaAsync(wabaId, phoneNumberId, token, !conexao.Coexistencia, ct);

        conexao.WabaId = wabaId;
        conexao.AccessTokenCifrado = cifra.Cifrar(token, FinalidadeSegredo.AccessToken);
        conexao.Numero = numero.Numero;
        conexao.PerfilNome = numero.NomeVerificado;
        GuardarQualidade(conexao, numero);

        // Reconectar tira a trava do parceiro removido; na coexistência, a Meta abre nova janela de 24h.
        conexao.ParceiroRemovidoEm = null;
        if (conexao.Coexistencia)
        {
            conexao.ImportacaoPedidaEm = null;
            conexao.ConectadoEm = relogio.GetUtcNow().UtcDateTime;
        }
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.ConexaoCredenciais,
            $"conexao:{conexao.Id}:meta");
        await db.SaveChangesAsync(ct);

        await AtualizarStatusAsync(conexao, ct);

        if (conexao.Coexistencia)
            await importacao.PedirAsync(conexao.Id, phoneNumberId, token, CancellationToken.None);
    }

    // ===================== O APP DO CAREIN AINDA NÃO PUBLICADO =====================
    public const string AppNaoPublicado =
        "A conexão com o WhatsApp oficial estará disponível em breve. Estamos finalizando a aprovação junto à Meta.";
    public const string CoexistenciaDesligada =
        "Conectar o WhatsApp Business do celular estará disponível em breve. Por enquanto, use um número novo.";
    public const string PortfolioNaoLiberado =
        "Esta conta da Meta ainda não pode ser conectada ao CareIn. Estamos finalizando a aprovação junto à Meta.";

    private void ExigirLiberacaoDoApp(bool coexistencia)
    {
        if (politicaMeta == null) return;
        if (!politicaMeta.CanConnect(contexto.ClinicaId)) throw new RecursoNaoLiberadoException(AppNaoPublicado);
        if (coexistencia && !politicaMeta.CanUseCoexistence(contexto.ClinicaId))
            throw new RecursoNaoLiberadoException(CoexistenciaDesligada);
    }

    /// <summary>O portfólio dono da conta escolhida. Fora do liberado, nada é gravado — e o log diz de
    /// quem era a conta, nunca o token.</summary>
    private async Task ExigirDonoLiberadoAsync(string wabaId, string token, CancellationToken ct)
    {
        if (politicaMeta == null || !politicaMeta.MustCheckOwner) return;

        string? dono;
        try
        {
            dono = await cloud.DonoDaWabaAsync(wabaId, token, ct);
        }
        catch (IntegracaoWhatsAppException ex) when (ex.InnerException == null)
        {
            throw new IntegracaoWhatsAppException(
                "A Meta não confirmou de quem é esta conta. Clique em Conectar com a Meta de novo; se repetir, fale com o suporte.", ex);
        }

        if (politicaMeta.IsOwnerAllowed(dono)) return;

        log.LogWarning("Conexão pela Meta recusada: a conta {Waba} é de um portfólio fora do liberado (clínica {Clinica}).",
            wabaId, contexto.ClinicaId);
        throw new RecursoNaoLiberadoException(PortfolioNaoLiberado);
    }

    /// <summary>O número conferido com o token novo e registrado na API oficial por ÚLTIMO, só se ainda
    /// não estiver nela. ⚠️ O PIN não é guardado (ver Nexora): só se registra o que ainda não está na API.</summary>
    private async Task<NumeroCloud> PrepararNumeroNaMetaAsync(
        string wabaId, string phoneNumberId, string token, bool registrar, CancellationToken ct)
    {
        NumeroCloud numero;
        try
        {
            numero = await cloud.LerNumeroAsync(phoneNumberId, token, ct);
            if (!await cloud.NumeroEstaNaWabaAsync(wabaId, phoneNumberId, token, ct))
                throw new RegraDeNegocioException(
                    "A Meta não confirmou que o número escolhido é desta conta do WhatsApp. Clique em Conectar com a Meta de novo.");
            await cloud.AssinarWebhooksAsync(wabaId, token, ct);
        }
        catch (IntegracaoWhatsAppException ex) when (ex.InnerException is null)
        {
            throw new IntegracaoWhatsAppException(
                "A Meta não liberou o número escolhido para o CareIn. Clique em Conectar com a Meta de novo; "
              + "se repetir, fale com o suporte.", ex);
        }

        // Na coexistência o número já está registrado pelo app: registrar de novo o tiraria do celular.
        if (registrar && !numero.JaNaApiOficial)
            await cloud.RegistrarNumeroAsync(phoneNumberId, PinNovo(), token, ct);

        return numero;
    }

    private static string PinNovo() =>
        RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);

    /// <summary>O número já está numa conexão? A frase diz onde — menos quando é de outra clínica, que
    /// continua sem revelar de quem.</summary>
    private async Task ExigirNumeroLivreAsync(string phoneNumberId, CancellationToken ct)
    {
        var dono = await db.Conexoes.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.PhoneNumberId == phoneNumberId)
            .Select(c => new { c.ClinicaId, c.Nome, c.ViaMeta })
            .FirstOrDefaultAsync(ct);
        if (dono == null) return;

        if (dono.ClinicaId != contexto.ClinicaId)
            throw new RegraDeNegocioException("Este número da Meta já está cadastrado em uma conexão.", conflito: true);
        if (dono.ViaMeta)
            throw new RegraDeNegocioException(
                $"Este número já está na conexão \"{dono.Nome}\". Para renovar o acesso, abra ela e clique em Reconectar com a Meta.",
                conflito: true);
        throw new RegraDeNegocioException(
            $"Este número já está na conexão \"{dono.Nome}\", ligada pelo modo avançado.", conflito: true);
    }

    private OpcoesMeta AppDaMeta() =>
        meta is { Disponivel: true } app
            ? app
            : throw new RegraDeNegocioException(
                "A conexão pelo botão da Meta ainda não está disponível. Use o modo avançado.", conflito: true);

    private static string AutorizacaoDaMeta(string? codigo)
    {
        var limpo = (codigo ?? "").Trim();
        if (limpo.Length == 0 || limpo.Length > 2048)
            throw new RegraDeNegocioException("A Meta não devolveu a autorização. Clique em Conectar com a Meta de novo.");
        return limpo;
    }

    /// <summary>Só dígitos: um `/` mudaria o recurso pedido à Graph API.</summary>
    private static string IdDaMeta(string? valor)
    {
        var limpo = (valor ?? "").Trim();
        if (limpo.Length < 5 || limpo.Length > 30 || !limpo.All(char.IsAsciiDigit))
            throw new RegraDeNegocioException("A Meta não devolveu o número escolhido. Clique em Conectar com a Meta de novo.");
        return limpo;
    }

    /// <summary>Grava e só então carimba o `instance_name` definitivo, derivado do id (`carein-{clínica}-{id}`):
    /// único, nunca reaproveitado depois de uma remoção e legível no suporte. Duas passadas na mesma
    /// transação — o id só existe depois do INSERT.</summary>
    private async Task SalvarComInstanciaDerivadaAsync(Conexao conexao, string prefixo, CancellationToken ct)
    {
        var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            await db.SaveChangesAsync(ct);
            conexao.InstanceName = $"{prefixo}-{conexao.ClinicaId}-{conexao.Id}";
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
        }
        finally
        {
            if (tx is not null) await tx.DisposeAsync();
        }
    }

    // ==================================================================== renomear
    /// <summary>Só o NOME: `instance_name` é a identidade no provedor e não muda nunca.</summary>
    public async Task RenomearAsync(long conexaoId, string nome, CancellationToken ct)
    {
        var conexao = await MinhaConexaoAsync(conexaoId, ct);
        var limpo = ValidarNome(nome);
        await ExigirNomeLivreAsync(limpo, ignorarId: conexaoId, ct);
        conexao.Nome = limpo;
        await db.SaveChangesAsync(ct);
    }

    // ==================================================================== remover
    public async Task RemoverAsync(long conexaoId, CancellationToken ct)
    {
        var conexao = await MinhaConexaoAsync(conexaoId, ct);

        var conversas = await db.Conversas.CountAsync(c => c.ConexaoId == conexaoId, ct);
        var temMensagem = await db.Mensagens.AnyAsync(m => m.ConexaoId == conexaoId, ct);
        // As FKs de conversas e mensagens são RESTRICT: o banco recusaria. A pergunta vem ANTES, com a
        // MESMA frase que a lista mostra no botão.
        if (MotivoParaNaoRemover(conversas, temMensagem) is { } motivo)
            throw new RegraDeNegocioException(motivo, conflito: true);
        if (await db.ConfiguracoesLembretes.AnyAsync(c => c.ConexaoId == conexaoId, ct))
            throw new RegraDeNegocioException(
                "Os lembretes saem por este número. Escolha outro na configuração dos lembretes antes de removê-lo.", conflito: true);

        // O PROVEDOR PRIMEIRO: apagar a linha antes deixaria a instância viva do outro lado, sem o nome
        // guardado em lugar nenhum. Na ordem contrária, o pior caso é a linha sobreviver, visível e
        // recuperável com outro clique.
        await cliente.RemoverInstanciaAsync(conexao.InstanceName, ct);

        var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            await PassarModelosParaIrmaAsync(conexao, ct);
            db.Conexoes.Remove(conexao);
            ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.ConexaoRemovida,
                $"conexao:{conexaoId}");
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
        }
        finally
        {
            if (tx is not null) await tx.DisposeAsync();
        }
    }

    /// <summary>O template é da CONTA (WABA), não do número: a irmã — outra conexão oficial desta clínica
    /// na mesma conta — fica com ele antes da remoção (o CASCADE o levaria junto).</summary>
    private async Task PassarModelosParaIrmaAsync(Conexao conexao, CancellationToken ct)
    {
        var modelos = await db.ModelosMensagem.Where(m => m.ConexaoId == conexao.Id).ToListAsync(ct);
        if (modelos.Count == 0) return;

        var contas = modelos.Select(m => m.WabaId).Distinct().ToList();
        var irmas = await db.Conexoes.AsNoTracking()
            .Where(c => c.Id != conexao.Id && c.Canal == CanalWhatsapp.CloudApi && c.WabaId != null && contas.Contains(c.WabaId))
            .OrderBy(c => c.Id)
            .Select(c => new { c.Id, c.WabaId })
            .ToListAsync(ct);
        if (irmas.Count == 0) return;

        foreach (var modelo in modelos)
            if (irmas.FirstOrDefault(c => c.WabaId == modelo.WabaId) is { } irma)
                modelo.ConexaoId = irma.Id;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Por que esta conexão NÃO pode ser removida, ou nulo. Num lugar só: a lista desabilita o
    /// botão com este texto, e a remoção recusa com ele.</summary>
    private static string? MotivoParaNaoRemover(int conversas, bool temMensagem)
    {
        if (conversas > 0)
            return $"Este número não pode ser apagado porque tem {conversas} {(conversas == 1 ? "conversa" : "conversas")}. "
                 + "Você pode desconectá-lo.";
        if (temMensagem)
            return "Este número não pode ser apagado porque tem mensagens no histórico. Você pode desconectá-lo.";
        return null;
    }

    // ==================================================================== pareamento (QR)
    public async Task<StatusConexaoDto> StatusAsync(long conexaoId, CancellationToken ct)
    {
        var conexao = await MinhaConexaoAsync(conexaoId, ct);
        var estado = await ConferirUmAsync(conexao, ct);
        return new StatusConexaoDto(estado, estado == "open");
    }

    /// <summary>Confere TODOS os números no provedor e devolve a lista corrigida. A tela chama UMA vez ao
    /// abrir — não é polling.</summary>
    ///
    /// CADA NÚMERO À PARTE: a recusa esperada de um (token da Meta que não abre, Meta recusando) não
    /// interrompe a conferência dos outros. O número recusado guarda o `ProblemaConferencia`, que a lista
    /// e os resumos leem, em vez de um 502 que esconde tudo.
    public async Task<ConexoesDto> ConferirAsync(CancellationToken ct)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;
        var mudou = false;
        foreach (var conexao in await db.Conexoes.OrderBy(c => c.Id).ToListAsync(ct))
        {
            try
            {
                mudou |= (await ConferenciaConexao.ConferirAsync(conexao, cliente, agora, ct)).Mudou;
            }
            catch (IntegracaoWhatsAppException ex)
            {
                log.LogWarning(ex, "Conferência do número {ConexaoId} recusada pelo provedor.", conexao.Id);
                ConferenciaConexao.GuardarProblema(conexao, agora);
                mudou = true;
            }
        }
        if (mudou) await db.SaveChangesAsync(ct);
        return await ListarAsync(ct);
    }

    private async Task<string> ConferirUmAsync(Conexao conexao, CancellationToken ct)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;
        try
        {
            var (estado, mudou) = await ConferenciaConexao.ConferirAsync(conexao, cliente, agora, ct);
            if (mudou) await db.SaveChangesAsync(ct);
            return estado;
        }
        catch (IntegracaoWhatsAppException)
        {
            ConferenciaConexao.GuardarProblema(conexao, agora);
            await db.SaveChangesAsync(ct);
            throw;
        }
    }

    /// <summary>Cria a instância (se preciso) e devolve o QR para escanear.</summary>
    public async Task<QrCodeDto> ConectarAsync(long conexaoId, CancellationToken ct)
    {
        var conexao = await MinhaConexaoAsync(conexaoId, ct);
        RecusarSeOficial(conexao);
        var qr = await cliente.ConectarInstanciaAsync(conexao.InstanceName, null, ct);
        return new QrCodeDto(qr.Base64, qr.Codigo, qr.PairingCode, qr.Estado, qr.Estado == "open");
    }

    /// <summary>Pareamento por CÓDIGO: alternativa ao QR para quem está no próprio celular.</summary>
    public async Task<QrCodeDto> ParearAsync(long conexaoId, string numero, CancellationToken ct)
    {
        var conexao = await MinhaConexaoAsync(conexaoId, ct);
        RecusarSeOficial(conexao);

        var canon = CanonicalizadorTelefone.Canonicalizar(numero ?? "");
        if (!CanonicalizadorTelefone.EhValido(canon))
            throw new RegraDeNegocioException("Informe o número com DDD para gerar o código de pareamento.");

        var qr = await cliente.ConectarInstanciaAsync(conexao.InstanceName, canon, ct);
        return new QrCodeDto(qr.Base64, qr.Codigo, qr.PairingCode, qr.Estado, qr.Estado == "open");
    }

    public async Task DesconectarAsync(long conexaoId, CancellationToken ct)
    {
        var conexao = await MinhaConexaoAsync(conexaoId, ct);
        RecusarSeOficial(conexao);
        await cliente.DesconectarInstanciaAsync(conexao.InstanceName, ct);

        // Reflete na hora: o webhook confirma depois, mas não dependemos dele.
        if (conexao.Status != StatusConexao.Desconectado)
        {
            var agora = relogio.GetUtcNow().UtcDateTime;
            conexao.Status = StatusConexao.Desconectado;
            conexao.StatusEm = agora;
            conexao.ConferidoEm = agora;
            conexao.DesconectadoEm = agora;
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>A clínica viu o aviso de que conectou um número diferente — limpa o alerta.</summary>
    public async Task ReconhecerTrocaAsync(long conexaoId, CancellationToken ct)
    {
        var conexao = await MinhaConexaoAsync(conexaoId, ct);
        if (conexao.NumeroAnterior is null) return;
        conexao.NumeroAnterior = null;
        await db.SaveChangesAsync(ct);
    }

    // ==================================================================== Cloud API: modo avançado
    /// <summary>Troca o token e/ou o app secret. Vazio mantém o guardado: a tela nunca os recebe. O token
    /// novo passa pela mesma conferência da criação ANTES de substituir o antigo.</summary>
    public async Task AtualizarCredenciaisAsync(long conexaoId, CredenciaisCloud credenciais, CancellationToken ct)
    {
        var conexao = await MinhaConexaoAsync(conexaoId, ct);
        if (conexao.Canal != CanalWhatsapp.CloudApi)
            throw new RegraDeNegocioException("Só números do WhatsApp oficial têm chaves de acesso.", conflito: true);
        if (conexao.ViaMeta)
            throw new RegraDeNegocioException(
                "Esta conexão foi ligada pelo botão da Meta: para renovar o acesso, clique em Reconectar com a Meta.", conflito: true);

        var token = (credenciais.AccessToken ?? "").Trim();
        var appSecret = (credenciais.AppSecret ?? "").Trim();
        if (token.Length > 2048 || appSecret.Length > 2048)
            throw new RegraDeNegocioException("O valor informado é longo demais.");
        if (token.Length == 0 && appSecret.Length == 0) return;

        if (token.Length > 0)
        {
            var numero = await cloud.LerNumeroAsync(conexao.PhoneNumberId!, token, ct);
            if (!await cloud.NumeroEstaNaWabaAsync(conexao.WabaId!, conexao.PhoneNumberId!, token, ct))
                throw new RegraDeNegocioException("Esta chave de acesso não enxerga o número na conta do WhatsApp Business desta conexão.");

            conexao.AccessTokenCifrado = cifra.Cifrar(token, FinalidadeSegredo.AccessToken);
            GuardarQualidade(conexao, numero);
        }

        if (appSecret.Length > 0)
            conexao.AppSecretCifrado = cifra.Cifrar(appSecret, FinalidadeSegredo.AppSecret);

        // A trilha diz O QUE mudou, nunca o valor.
        var oQue = token.Length > 0 && appSecret.Length > 0 ? "token+app_secret" : token.Length > 0 ? "token" : "app_secret";
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.ConexaoCredenciais,
            $"conexao:{conexao.Id}:{oQue}");
        await db.SaveChangesAsync(ct);

        await AtualizarStatusAsync(conexao, ct);
    }

    /// <summary>Falha da conferência não derruba o teste nem a troca de token: o status fica como estava.</summary>
    private async Task AtualizarStatusAsync(Conexao conexao, CancellationToken ct)
    {
        try
        {
            await ConferirUmAsync(conexao, ct);
        }
        catch (IntegracaoWhatsAppException)
        {
        }
    }

    /// <summary>"Testar conexão". Na Evolution, o estado da instância. Na Cloud API, cada condição para
    /// funcionar vira uma linha em português quando falta.</summary>
    public async Task<TesteConexaoDto> TestarAsync(long conexaoId, CancellationToken ct)
    {
        var conexao = await MinhaConexaoAsync(conexaoId, ct);

        if (conexao.Canal != CanalWhatsapp.CloudApi)
        {
            var estado = await ConferirUmAsync(conexao, ct);
            var problemas = new List<string>();
            if (estado != "open") problemas.Add("O número não está conectado. Conecte pelo QR Code.");
            return new TesteConexaoDto(problemas.Count == 0, conexao.Numero, conexao.PerfilNome, null, true, problemas);
        }

        var faltas = new List<string>();
        NumeroCloud? numero = null;

        try
        {
            string token;
            try
            {
                token = cifra.Decifrar(conexao.AccessTokenCifrado!, FinalidadeSegredo.AccessToken);
            }
            catch (CryptographicException ex)
            {
                throw new IntegracaoWhatsAppException(ConferenciaConexao.PrecisaReconectar, ex);
            }
            numero = await cloud.LerNumeroAsync(conexao.PhoneNumberId!, token, ct);
            if (!await cloud.NumeroEstaNaWabaAsync(conexao.WabaId!, conexao.PhoneNumberId!, token, ct))
                faltas.Add("O número não aparece mais nesta conta do WhatsApp Business.");
        }
        catch (IntegracaoWhatsAppException ex)
        {
            faltas.Add(ex.Message);
        }

        var webhookVerificado = conexao.ViaMeta || conexao.WebhookVerificadoEm != null;
        if (!webhookVerificado)
            faltas.Add("A Meta ainda não confirmou a configuração: as mensagens dos pacientes não chegam. "
                     + "Cadastre o endereço de retorno e o código de verificação no app da Meta.");

        if (numero != null)
        {
            GuardarQualidade(conexao, numero);
            await db.SaveChangesAsync(ct);
        }

        await AtualizarStatusAsync(conexao, ct);

        return new TesteConexaoDto(faltas.Count == 0, numero?.Numero ?? conexao.Numero,
            numero?.NomeVerificado ?? conexao.PerfilNome, numero?.Qualidade, webhookVerificado, faltas);
    }

    // ==================================================================== avisos da Meta
    public const int UltimosEventos = 20;

    public async Task<IReadOnlyList<EventoConexaoDto>> EventosAsync(long conexaoId, CancellationToken ct)
    {
        _ = await MinhaConexaoAsync(conexaoId, ct);

        var linhas = await db.EventosConexao.AsNoTracking()
            .Where(e => e.ConexaoId == conexaoId)
            .OrderByDescending(e => e.CriadoEm).ThenByDescending(e => e.Id)
            .Take(UltimosEventos)
            .Select(e => new { e.Id, e.CriadoEm, e.Titulo, e.Detalhe, e.Severidade, e.LidoEm })
            .ToListAsync(ct);

        return linhas.Select(e =>
        {
            var (rotulo, tom) = SituacaoNaMeta.Severidade(e.Severidade);
            return new EventoConexaoDto(e.Id, e.CriadoEm, e.Titulo, e.Detalhe, rotulo, tom, e.LidoEm != null);
        }).ToList();
    }

    /// <summary>"Entendi": os avisos deste número ficam lidos, e a faixa vermelha some.</summary>
    public async Task MarcarEventosLidosAsync(long conexaoId, CancellationToken ct)
    {
        _ = await MinhaConexaoAsync(conexaoId, ct);
        var agora = relogio.GetUtcNow().UtcDateTime;
        await db.EventosConexao
            .Where(e => e.ConexaoId == conexaoId && e.LidoEm == null)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.LidoEm, agora), ct);
    }

    private void GuardarQualidade(Conexao conexao, NumeroCloud numero)
    {
        if (SituacaoNaMeta.QualidadeDe(numero.Qualidade) is not { } cor) return;
        conexao.Qualidade = cor;
        conexao.QualidadeAtualizadaEm = relogio.GetUtcNow().UtcDateTime;
    }

    // ==================================================================== apoio
    // ==================================================================== teto de números
    public const string SemVaga =
        "A clínica já usa todos os números de WhatsApp que tem direito. Fale com o suporte do CareIn para aumentar.";

    /// <summary>O teto: o ajuste do operador (`clinicas.limite_conexoes`), ou o do plano.</summary>
    private Task<int> LimiteAsync(CancellationToken ct) => LeituraDoPlano.LimiteConexoesAsync(db, contexto.ClinicaId, ct);

    /// <summary>O teto da clínica (decisão do Muse: 5 por padrão, só o operador aumenta). Conferido
    /// ANTES de qualquer chamada ao provedor — no oficial, antes de gastar o código da Meta.</summary>
    private async Task ExigirVagaAsync(CancellationToken ct)
    {
        var limite = await LimiteAsync(ct);
        if (await db.Conexoes.CountAsync(ct) >= limite) throw new RegraDeNegocioException(SemVaga, conflito: true);
    }

    private async Task ExigirOficialLiberadoAsync(CancellationToken ct)
    {
        if (!await direitos.LiberadoAsync(contexto.ClinicaId, ct))
            throw new RecursoNaoLiberadoException(OficialNaoLiberado);
    }

    /// <summary>O filtro global já recorta a clínica: id de outra clínica é "não encontrada".</summary>
    private async Task<Conexao> MinhaConexaoAsync(long conexaoId, CancellationToken ct) =>
        await db.Conexoes.FirstOrDefaultAsync(c => c.Id == conexaoId, ct)
            ?? throw new NaoEncontradoException("Conexão não encontrada.");

    private static string ValidarNome(string? nome)
    {
        var limpo = (nome ?? "").Trim();
        if (limpo.Length < TamanhoMinimoNome)
            throw new RegraDeNegocioException($"Dê um nome à conexão (mínimo {TamanhoMinimoNome} caracteres).");
        return limpo.Length <= TamanhoMaximoNome ? limpo : limpo[..TamanhoMaximoNome];
    }

    /// <summary>`uq_conexoes_clinica_nome` cobre o caso exato; aqui pega também a diferença só de caixa.</summary>
    private async Task ExigirNomeLivreAsync(string nome, long? ignorarId, CancellationToken ct)
    {
        var nomes = await db.Conexoes.AsNoTracking().Where(c => c.Id != ignorarId).Select(c => c.Nome).ToListAsync(ct);
        if (nomes.Any(n => string.Equals(n, nome, StringComparison.OrdinalIgnoreCase)))
            throw new RegraDeNegocioException($"Já existe uma conexão chamada \"{nome}\".", conflito: true);
    }

    /// <summary>QR, pareamento e desconectar são da Evolution. Na Cloud API o número é conectado na conta
    /// da Meta.</summary>
    private static void RecusarSeOficial(Conexao conexao)
    {
        if (conexao.Canal == CanalWhatsapp.CloudApi)
            throw new RegraDeNegocioException(
                "O WhatsApp oficial não usa QR Code: o número é conectado na conta da Meta.", conflito: true);
    }

    /// <summary>Nulo = não informado; desconhecido = erro, para um erro de digitação não virar QR em silêncio.</summary>
    private static CanalWhatsapp? CanalDe(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        return TextosWhatsapp.Canal.DoTexto(texto)
            ?? throw new RegraDeNegocioException("Canal desconhecido. Use evolution ou cloud_api.");
    }

    private static string SoDigitos(string? valor, string oQue)
    {
        var limpo = (valor ?? "").Trim();
        if (limpo.Length < 5 || limpo.Length > 30 || !limpo.All(char.IsAsciiDigit))
            throw new RegraDeNegocioException($"Informe {oQue}: só números, como aparece no painel da Meta.");
        return limpo;
    }

    private static string Exigir(string? valor, string oQue)
    {
        var limpo = (valor ?? "").Trim();
        if (limpo.Length == 0) throw new RegraDeNegocioException($"Informe {oQue}.");
        if (limpo.Length > 2048) throw new RegraDeNegocioException($"O valor informado para {oQue} é longo demais.");
        return limpo;
    }
}
