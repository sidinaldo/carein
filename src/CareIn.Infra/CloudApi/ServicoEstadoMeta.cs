using CareIn.Core.Entidades;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CareIn.Infra.CloudApi;

/// <summary>A configuração da Meta no servidor, SEM VALOR NENHUM de credencial: só o que está e o que
/// não está preenchido.</summary>
public sealed record ConfiguracaoMeta(
    bool BotaoConfigurado, bool ConfiguracaoPelaMetade, bool VerifyTokenPreenchido,
    bool AppIsLive, bool CoexistenciaLigada, bool DonoConfigurado, int ClinicasLiberadas);

/// <summary>A fotografia para o operador: a configuração, quantas conexões oficiais estão no ar (pelo
/// botão e pelo modo avançado) e as frases do que está incoerente.</summary>
public sealed record EstadoMeta(
    ConfiguracaoMeta Configuracao, int ConectadasPeloBotao, int ConectadasModoAvancado,
    IReadOnlyList<string> Avisos);

/// <summary>===================== O ESTADO DA META, NUM LUGAR SÓ =====================
///
/// O operador vê o app da Meta no painel dela e o `.env` no servidor, nunca os dois juntos. Aqui vão
/// a configuração (sem valor de credencial), o que está no ar e o que está incoerente. Copiado do
/// Nexora sem a parte de anúncios e leads, que é CRM.
///
/// SEM TENANT: é visão de operador, de todas as clínicas. Por isso a leitura usa
/// `IgnoreQueryFilters`, e só sai contagem — nunca id de clínica.
/// ==========================================================================================</summary>
public sealed class ServicoEstadoMeta(
    CareInDbContext db, OpcoesMeta meta, IOptions<MetaWhatsAppSettings> liberacao)
{
    /// <summary>Estática: a linha de log da subida usa a mesma, antes de haver requisição.</summary>
    public static ConfiguracaoMeta Configuracao(OpcoesMeta meta, MetaWhatsAppSettings liberacao) => new(
        BotaoConfigurado: meta.Disponivel,
        ConfiguracaoPelaMetade: meta.PelaMetade,
        VerifyTokenPreenchido: !string.IsNullOrWhiteSpace(meta.VerifyToken),
        AppIsLive: liberacao.AppIsLive,
        CoexistenciaLigada: liberacao.CoexistenceEnabled,
        DonoConfigurado: !string.IsNullOrWhiteSpace(liberacao.OwnerBusinessId),
        ClinicasLiberadas: WhatsAppConnectionPolicy.Liberadas(liberacao.AllowedTenantIds).Count);

    /// <summary>As frases do que está incoerente na configuração.</summary>
    public static IReadOnlyList<string> Avisos(ConfiguracaoMeta c)
    {
        var avisos = new List<string>();
        if (c.ConfiguracaoPelaMetade)
            avisos.Add("A configuração da Meta está pela metade: o botão \"Conectar com a Meta\" não aparece. "
                     + "Preencha Meta:AppId, Meta:AppSecret e Meta:ConfigId, ou deixe os três vazios.");
        if (c.BotaoConfigurado && !c.VerifyTokenPreenchido)
            avisos.Add("O botão da Meta está configurado sem Meta:VerifyToken: o webhook do app não é verificado.");
        if (c.BotaoConfigurado && !c.AppIsLive && c.ClinicasLiberadas == 0)
            avisos.Add("O app da Meta está em desenvolvimento e nenhuma clínica foi liberada: ninguém conclui o botão.");
        if (c.BotaoConfigurado && !c.AppIsLive && !c.DonoConfigurado)
            avisos.Add("O app da Meta está em desenvolvimento sem MetaWhatsApp:OwnerBusinessId: o botão recusa toda conta.");
        if (c.CoexistenciaLigada && !c.BotaoConfigurado)
            avisos.Add("A coexistência está ligada, mas o botão da Meta não está configurado: ela não aparece.");
        return avisos;
    }

    public async Task<EstadoMeta> LerAsync(CancellationToken ct)
    {
        var config = Configuracao(meta, liberacao.Value);

        var oficiais = await db.Conexoes.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Canal == CanalWhatsapp.CloudApi && c.Status == StatusConexao.Conectado)
            .GroupBy(c => c.ViaMeta)
            .Select(g => new { ViaMeta = g.Key, Quantas = g.Count() })
            .ToListAsync(ct);

        return new EstadoMeta(
            config,
            oficiais.Where(o => o.ViaMeta).Sum(o => o.Quantas),
            oficiais.Where(o => !o.ViaMeta).Sum(o => o.Quantas),
            Avisos(config));
    }
}
