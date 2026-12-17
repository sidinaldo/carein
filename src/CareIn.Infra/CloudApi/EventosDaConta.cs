using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;

namespace CareIn.Infra.CloudApi;

/// <summary>===================== OS AVISOS DE CONTA E QUALIDADE DA META =====================
///
/// Quatro campos do webhook:
///   • `phone_number_quality_update` — o número foi sinalizado, ou o limite de envio mudou;
///   • `message_template_quality_update` — a qualidade de um template mudou;
///   • `account_update` — a conta foi restringida, desativada, apagada ou reativada;
///   • `account_review_update` — o resultado da revisão da conta.
///
/// Gravam o estado na conexão (ou no template) e um evento no histórico da conexão. Copiado do
/// Nexora sem o e-mail ao dono: o CareIn ainda não manda e-mail, e o evento crítico fica no
/// histórico da conexão, que a tela de conexão (bloco 4) mostra.
///
/// ⚠️ QUAL CONEXÃO. Nenhum dos quatro traz o id do número: a conta vem da conexão da linha, e as
/// IRMÃS são as conexões oficiais dela NESTA clínica.
///
/// RODA SEM CLÍNICA NO CONTEXTO: `IgnoreQueryFilters` e a clínica da linha em toda consulta.
/// ==========================================================================================</summary>
public class EventosDaConta(
    CareInDbContext db,
    IClienteCloudApi cloud,
    CifraSegredos cifra,
    TimeProvider relogio,
    ILogger<EventosDaConta> log,
    OpcoesMeta? meta = null)
{
    public const string QualidadeDoNumero = "phone_number_quality_update";
    public const string QualidadeDoModelo = "message_template_quality_update";
    public const string ContaAtualizada = "account_update";
    public const string RevisaoDaConta = "account_review_update";

    /// <summary>O MESMO aviso de novo dentro disto (a Meta reentrega, a fila tenta outra vez) não vira
    /// outro evento.</summary>
    public static readonly TimeSpan JanelaDaRepeticao = TimeSpan.FromHours(1);

    public static bool Trata(string campo) =>
        campo is QualidadeDoNumero or QualidadeDoModelo or ContaAtualizada or RevisaoDaConta;

    private sealed record Registro(Conexao Conexao, DesfechoMeta Evento);

    public async Task ProcessarAsync(WebhookMetaRecebido linha, Conexao recebeu, CancellationToken ct)
    {
        var agora = relogio.GetUtcNow().UtcDateTime;

        var irmas = await db.Conexoes.IgnoreQueryFilters()
            .Where(c => c.ClinicaId == linha.ClinicaId
                     && c.Canal == CanalWhatsapp.CloudApi
                     && c.WabaId == recebeu.WabaId)
            .OrderBy(c => c.Id)
            .ToListAsync(ct);

        var repetidas = await JaRegistradasAsync(linha, agora, ct);
        var registros = new List<Registro>();

        switch (linha.Campo)
        {
            case QualidadeDoNumero:
                await NumeroAsync(linha, irmas, repetidas, registros, agora, ct);
                break;
            case QualidadeDoModelo:
                await ModeloAsync(linha, recebeu, irmas, repetidas, registros, agora, ct);
                break;
            case ContaAtualizada:
                var conta = LeitorEventoCloudApi.LerConta(linha.Payload);
                var mudancaDaConta = conta == null ? null : SituacaoNaMeta.Conta(conta);
                Conta(linha, mudancaDaConta, AlvosDaConta(conta, mudancaDaConta, irmas), repetidas, registros, agora);
                break;
            case RevisaoDaConta:
                var revisao = LeitorEventoCloudApi.LerRevisaoDaConta(linha.Payload);
                Conta(linha, revisao == null ? null : SituacaoNaMeta.Revisao(revisao), irmas, repetidas, registros, agora);
                break;
        }

        if (registros.Count == 0) return;

        // O estado e os eventos entram juntos, num SaveChanges só: se falhar, nada fica e a fila
        // tenta de novo do zero.
        foreach (var r in registros)
        {
            db.EventosConexao.Add(new EventoConexao
            {
                ClinicaId = linha.ClinicaId,
                ConexaoId = r.Conexao.Id,
                Tipo = r.Evento.Tipo,
                Severidade = r.Evento.Severidade,
                Titulo = r.Evento.Titulo,
                Detalhe = r.Evento.Detalhe,
                PayloadBruto = linha.Payload,
                CriadoEm = agora
            });
            if (r.Evento.Severidade == SeveridadeEvento.Critico)
                log.LogWarning("Aviso crítico da Meta na conexão {Conexao} da clínica {Clinica}: {Titulo}",
                    r.Conexao.Id, linha.ClinicaId, r.Evento.Titulo);
        }
        await db.SaveChangesAsync(ct);
    }

    // ==================================================================== o número
    private async Task NumeroAsync(
        WebhookMetaRecebido linha, List<Conexao> irmas, HashSet<long> repetidas, List<Registro> registros,
        DateTime agora, CancellationToken ct)
    {
        var aviso = LeitorEventoCloudApi.LerQualidadeDoNumero(linha.Payload);
        if (aviso == null) return;

        // Pelo número como a Meta o mostra. Sem o número no aviso, só dá para saber de quem é quando a
        // conta tem um número só.
        var digitos = SituacaoNaMeta.Digitos(aviso.Numero);
        var alvo = digitos.Length > 0
            ? irmas.FirstOrDefault(c => SituacaoNaMeta.Digitos(c.Numero) == digitos)
            : irmas.Count == 1 ? irmas[0] : null;
        if (alvo == null)
        {
            log.LogInformation("Aviso de qualidade de um número que não é de nenhuma conexão da clínica {Clinica} — ignorado.",
                linha.ClinicaId);
            return;
        }
        if (repetidas.Contains(alvo.Id)) return;

        var (cor, sinalizado, evento) = SituacaoNaMeta.Numero(aviso, await LerQualidadeAsync(alvo, ct));

        if (cor is { } q) alvo.Qualidade = q;
        if (!string.IsNullOrWhiteSpace(aviso.Limite)) alvo.LimiteEnvio = aviso.Limite.Trim();
        if (sinalizado == true) alvo.SinalizadoEm ??= agora;
        else if (sinalizado == false) alvo.SinalizadoEm = null;
        alvo.QualidadeAtualizadaEm = agora;

        registros.Add(new Registro(alvo, evento));
    }

    /// <summary>A cor do número, perguntada à Meta na hora: o aviso não a traz. Falhou? Nulo — vale o
    /// que o aviso diz.</summary>
    private async Task<QualidadeMeta?> LerQualidadeAsync(Conexao conexao, CancellationToken ct)
    {
        try
        {
            var token = cifra.Decifrar(conexao.AccessTokenCifrado!, FinalidadeSegredo.AccessToken);
            var numero = await cloud.LerNumeroAsync(conexao.PhoneNumberId!, token, ct);
            return SituacaoNaMeta.QualidadeDe(numero.Qualidade);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Não deu para ler a qualidade da conexão {Id} na Meta; vale o aviso.", conexao.Id);
            return null;
        }
    }

    // ==================================================================== o template
    private async Task ModeloAsync(
        WebhookMetaRecebido linha, Conexao recebeu, List<Conexao> irmas, HashSet<long> repetidas,
        List<Registro> registros, DateTime agora, CancellationToken ct)
    {
        var aviso = LeitorEventoCloudApi.LerQualidadeDoModelo(linha.Payload);
        if (aviso == null) return;

        var modelo = await AcharModeloAsync(linha.ClinicaId, recebeu.WabaId, aviso, ct);
        var alvo = recebeu;
        if (modelo != null)
        {
            alvo = irmas.FirstOrDefault(c => c.Id == modelo.ConexaoId)
                ?? await db.Conexoes.IgnoreQueryFilters()
                    .FirstAsync(c => c.Id == modelo.ConexaoId && c.ClinicaId == linha.ClinicaId, ct);
        }
        else
        {
            log.LogInformation("Aviso de qualidade de um template que não está no CareIn — registrado na conexão {Id}.", recebeu.Id);
        }
        if (repetidas.Contains(alvo.Id)) return;

        var (cor, evento) = SituacaoNaMeta.Modelo(aviso);
        if (modelo != null)
        {
            modelo.Qualidade = cor;
            modelo.QualidadeAtualizadaEm = agora;
        }

        registros.Add(new Registro(alvo, evento));
    }

    /// <summary>Pelo id da Meta; sem ele, por nome e idioma DENTRO DA CONTA (`pt_BR` e `pt-BR` são o mesmo).</summary>
    private async Task<ModeloMensagem?> AcharModeloAsync(
        long clinicaId, string? wabaId, AvisoQualidadeModelo aviso, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(aviso.IdMeta))
        {
            var porId = await db.ModelosMensagem.IgnoreQueryFilters()
                .FirstOrDefaultAsync(m => m.ClinicaId == clinicaId && m.IdMeta == aviso.IdMeta, ct);
            if (porId != null) return porId;
        }

        if (string.IsNullOrWhiteSpace(aviso.Nome) || wabaId == null) return null;

        var idioma = Idioma(aviso.Idioma);
        var nome = aviso.Nome.Trim();
        var mesmoNome = await db.ModelosMensagem.IgnoreQueryFilters()
            .Where(m => m.ClinicaId == clinicaId && m.WabaId == wabaId && m.Nome == nome)
            .ToListAsync(ct);
        return mesmoNome.FirstOrDefault(m => Idioma(m.Idioma) == idioma);
    }

    private static string Idioma(string? idioma) => (idioma ?? "").Trim().Replace('-', '_').ToLowerInvariant();

    // ==================================================================== a conta
    private void Conta(
        WebhookMetaRecebido linha, MudancaDeConta? mudanca, List<Conexao> irmas, HashSet<long> repetidas,
        List<Registro> registros, DateTime agora)
    {
        if (mudanca == null)
        {
            log.LogInformation("Aviso {Campo} da Meta sem efeito no CareIn — ignorado.", linha.Campo);
            return;
        }

        foreach (var c in irmas)
        {
            if (repetidas.Contains(c.Id)) continue;
            SituacaoNaMeta.AplicarConta(c, mudanca, agora);
            registros.Add(new Registro(c, mudanca.Evento));
        }
    }

    /// <summary>O `PARTNER_REMOVED` desliga UM app da conta. Só vale quando o app é o do CareIn, e só
    /// atinge as conexões feitas pelo botão da Meta — a do modo avançado usa o app da própria clínica.</summary>
    private List<Conexao> AlvosDaConta(AvisoConta? aviso, MudancaDeConta? mudanca, List<Conexao> irmas)
    {
        if (aviso == null || mudanca == null || !mudanca.Desconectar) return irmas;

        if (aviso.AppParceiro != null && meta != null && meta.Disponivel && aviso.AppParceiro != meta.AppId)
        {
            log.LogInformation("Outro app foi desligado da conta na Meta — não é o CareIn.");
            return [];
        }

        var alvos = irmas.Where(c => c.ViaMeta).ToList();
        if (!string.IsNullOrWhiteSpace(aviso.Numero))
        {
            var variantes = CanonicalizadorTelefone.Variantes(aviso.Numero);
            var doNumero = alvos
                .Where(c => c.Numero != null && CanonicalizadorTelefone.Variantes(c.Numero).Any(variantes.Contains))
                .ToList();
            if (doNumero.Count > 0) alvos = doNumero;
        }
        return alvos;
    }

    /// <summary>As conexões que já têm ESTE aviso (o mesmo JSON, comparado como jsonb) na última hora.</summary>
    private async Task<HashSet<long>> JaRegistradasAsync(WebhookMetaRecebido linha, DateTime agora, CancellationToken ct)
    {
        var ids = await db.Database.SqlQueryRaw<long>("""
            SELECT DISTINCT conexao_id AS "Value"
              FROM eventos_conexao
             WHERE clinica_id = {0}
               AND criado_em >= {1}
               AND payload_bruto = CAST({2} AS jsonb)
            """, linha.ClinicaId, agora - JanelaDaRepeticao, linha.Payload).ToListAsync(ct);
        return ids.ToHashSet();
    }
}
