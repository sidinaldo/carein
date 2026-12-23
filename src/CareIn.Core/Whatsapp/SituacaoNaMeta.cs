using System.Globalization;
using System.Text.RegularExpressions;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;

namespace CareIn.Core.Whatsapp;

// ---------------------------------------------------------------- o que os avisos trazem
// Ja lidos do JSON por `LeitorEventoCloudApi`. Tudo pode vir nulo: os nomes dos campos sairam da
// documentacao da Meta, e o aviso torto nao pode derrubar a fila.

/// <summary>`phone_number_quality_update`: o numero (como a Meta o mostra), o que aconteceu
/// (`FLAGGED`, `UNFLAGGED`, `DOWNGRADE`, `UPGRADE`) e o limite de envio de agora.</summary>
public sealed record AvisoQualidadeNumero(string? Numero, string? Evento, string? Limite);

/// <summary>`message_template_quality_update`: o template e a qualidade nova e a anterior.</summary>
public sealed record AvisoQualidadeModelo(
    string? IdMeta, string? Nome, string? Idioma, string? Nova, string? Anterior);

/// <summary>`account_update`: o evento da conta, o estado do banimento e as restricoes. `Numero` e
/// `AppParceiro` (COEX-XX) vem no `PARTNER_REMOVED`: o numero afetado e o app que foi desligado.</summary>
public sealed record AvisoConta(
    string? Evento, string? EstadoBanimento, string? DataBanimento,
    IReadOnlyList<RestricaoConta> Restricoes, string? Violacao,
    string? Numero = null, string? AppParceiro = null);

public sealed record RestricaoConta(string Tipo, string? Expira);

/// <summary>`account_review_update`: a decisao da revisao da conta.</summary>
public sealed record AvisoRevisao(string? Decisao);

// ---------------------------------------------------------------- o que fazer com eles

/// <summary>O evento a gravar no historico da conexao.</summary>
public sealed record DesfechoMeta(
    TipoEventoConexao Tipo, SeveridadeEvento Severidade, string Titulo, string? Detalhe);

/// <summary>O que um aviso de CONTA muda nas conexoes dela. `Status` nulo = nao muda.
/// `Desconectar` (COEX-XX): a clínica tirou o CareIn do numero na Meta — desconecta sem banir.</summary>
public sealed record MudancaDeConta(
    StatusWaba? Status, string? Motivo, bool LimparMotivo, bool Banir, bool Reativar, DesfechoMeta Evento,
    bool Desconectar = false);

/// <summary>===================== A SITUACAO DO NUMERO OFICIAL NA META (INT-XX) =====================
///
/// Quando a qualidade de um numero ou de um template cai, a Meta reduz o limite de envio e depois
/// bloqueia. Aqui o que ela avisa vira o estado da conexao, um evento com severidade e a frase que o
/// dono entende — e o que a tela mostra, pronto.
///
/// ⚠️ UM LUGAR SO, como o `RevisaoModelo`: o webhook grava, a lista de conexoes mostra e o e-mail
/// avisa, e os tres nao podem traduzir diferente.
///
/// A severidade segue a cor: verde e informativo, amarelo e atencao, vermelho (ou o numero
/// sinalizado) e critico. Queda de limite e atencao, no minimo.
/// ==========================================================================================</summary>
public static class SituacaoNaMeta
{
    // Os tons que a tela conhece: o selo e a bolinha saem deles.
    public const string TomOk = "ok";
    public const string TomAtencao = "atencao";
    public const string TomPerigo = "perigo";
    public const string TomNeutro = "neutro";

    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    // ==================================================================== qualidade
    /// <summary>A cor da Meta (`GREEN`, `YELLOW`, `RED`, `UNKNOWN`). Nulo quando nao veio nada; o
    /// valor que nao se reconhece e "desconhecida", e nao uma cor inventada.</summary>
    public static QualidadeMeta? QualidadeDe(string? meta)
    {
        var s = Maiusculo(meta);
        if (s.Length == 0) return null;
        return s switch
        {
            "GREEN" or "HIGH" => QualidadeMeta.Verde,
            "YELLOW" or "MEDIUM" => QualidadeMeta.Amarelo,
            "RED" or "LOW" => QualidadeMeta.Vermelho,
            _ => QualidadeMeta.Desconhecida
        };
    }

    public static SeveridadeEvento SeveridadeDa(QualidadeMeta? cor, bool sinalizado = false, bool limiteCaiu = false)
    {
        if (sinalizado || cor == QualidadeMeta.Vermelho) return SeveridadeEvento.Critico;
        if (limiteCaiu || cor == QualidadeMeta.Amarelo) return SeveridadeEvento.Atencao;
        return SeveridadeEvento.Info;
    }

    /// <summary>Como a Meta chama a qualidade no gerenciador dela: alta, média, baixa.</summary>
    public static string NomeDa(QualidadeMeta cor) => cor switch
    {
        QualidadeMeta.Verde => "alta",
        QualidadeMeta.Amarelo => "média",
        QualidadeMeta.Vermelho => "baixa",
        _ => "sem medida"
    };

    // ==================================================================== o numero
    /// <summary>O aviso de qualidade do NUMERO. `lida` e a cor perguntada a Meta na hora, porque o
    /// aviso nao a traz; nula quando a pergunta falhou — ai "sinalizado" vale vermelho, e o resto
    /// mantem a cor que estava.
    ///
    /// `Sinalizado`: verdadeiro marca, falso limpa, nulo nao mexe.</summary>
    public static (QualidadeMeta? Cor, bool? Sinalizado, DesfechoMeta Evento) Numero(
        AvisoQualidadeNumero aviso, QualidadeMeta? lida)
    {
        var evento = Maiusculo(aviso.Evento);
        var sinalizado = evento == "FLAGGED";
        var normalizado = evento == "UNFLAGGED";
        var limiteCaiu = evento == "DOWNGRADE";
        var limiteSubiu = evento == "UPGRADE";

        var cor = lida ?? (sinalizado ? QualidadeMeta.Vermelho : null);
        var limite = RotuloLimite(aviso.Limite);

        var tipo = TipoEventoConexao.Qualidade;
        string titulo;
        string? detalhe = cor is { } c ? $"Qualidade do número agora: {NomeDa(c)}." : null;

        if (sinalizado)
        {
            titulo = "A Meta sinalizou o número por qualidade baixa";
            detalhe = "Se a qualidade não melhorar em 7 dias, a Meta reduz o limite de envio. Mensagens "
                    + "que os pacientes bloqueiam ou denunciam são o que derruba a qualidade.";
        }
        else if (normalizado)
        {
            titulo = "A Meta tirou a sinalização do número";
        }
        else if (limiteCaiu || limiteSubiu)
        {
            tipo = TipoEventoConexao.Limite;
            var verbo = limiteCaiu ? "reduziu" : "aumentou";
            titulo = limite == null
                ? $"A Meta {verbo} o limite de envio do número"
                : $"A Meta {verbo} o limite de envio do número para {limite}";
        }
        else
        {
            titulo = cor is { } atual
                ? $"Qualidade do número na Meta: {NomeDa(atual)}"
                : "A Meta atualizou a qualidade do número";
        }

        bool? marca = sinalizado ? true : normalizado ? false : null;
        return (cor, marca, new DesfechoMeta(tipo, SeveridadeDa(cor, sinalizado, limiteCaiu), titulo, detalhe));
    }

    // ==================================================================== o template
    public static (QualidadeMeta Cor, DesfechoMeta Evento) Modelo(AvisoQualidadeModelo aviso)
    {
        var nova = QualidadeDe(aviso.Nova) ?? QualidadeMeta.Desconhecida;
        var anterior = QualidadeDe(aviso.Anterior);

        var quem = string.IsNullOrWhiteSpace(aviso.Nome)
            ? "de um modelo"
            : string.IsNullOrWhiteSpace(aviso.Idioma)
                ? $"do modelo {aviso.Nome.Trim()}"
                : $"do modelo {aviso.Nome.Trim()} ({aviso.Idioma.Trim()})";

        var titulo = (Posicao(anterior), Posicao(nova)) switch
        {
            var (a, n) when a > 0 && n > 0 && n < a => $"A qualidade {quem} caiu para {NomeDa(nova)}",
            var (a, n) when a > 0 && n > 0 && n > a => $"A qualidade {quem} subiu para {NomeDa(nova)}",
            _ => $"Qualidade {quem} na Meta: {NomeDa(nova)}"
        };

        string? detalhe = nova switch
        {
            QualidadeMeta.Vermelho => "Modelo com qualidade baixa pode ser pausado pela Meta. Reveja o texto "
                                    + "e para quem ele está saindo.",
            QualidadeMeta.Amarelo => "Se piorar, a Meta pode pausar o modelo.",
            _ => null
        };

        return (nova, new DesfechoMeta(TipoEventoConexao.Qualidade, SeveridadeDa(nova), titulo, detalhe));
    }

    /// <summary>Verde 3, amarelo 2, vermelho 1; sem medida 0 — e o 0 nao "cai" nem "sobe".</summary>
    private static int Posicao(QualidadeMeta? q) => q switch
    {
        QualidadeMeta.Verde => 3,
        QualidadeMeta.Amarelo => 2,
        QualidadeMeta.Vermelho => 1,
        _ => 0
    };

    // ==================================================================== a conta
    /// <summary>O aviso de CONTA (`account_update`). Nulo = evento que nao muda nada para quem
    /// envia (parceiro adicionado, conta verificada…): nao vira evento.</summary>
    public static MudancaDeConta? Conta(AvisoConta aviso)
    {
        switch (Maiusculo(aviso.Evento))
        {
            case "ACCOUNT_RESTRICTION":
                if (aviso.Restricoes.Count == 0)
                    return new MudancaDeConta(StatusWaba.Ativa, null, LimparMotivo: true, Banir: false, Reativar: false,
                        new DesfechoMeta(TipoEventoConexao.Restricao, SeveridadeEvento.Info,
                            "A Meta retirou a restrição da conta do WhatsApp", null));

                var restricao = MotivoDasRestricoes(aviso.Restricoes);
                return new MudancaDeConta(StatusWaba.Restrita, restricao, LimparMotivo: false, Banir: false, Reativar: false,
                    new DesfechoMeta(TipoEventoConexao.Restricao, SeveridadeEvento.Critico,
                        "A Meta restringiu a conta do WhatsApp", restricao));

            case "ACCOUNT_VIOLATION":
                var violacao = string.IsNullOrWhiteSpace(aviso.Violacao)
                    ? "A Meta apontou uma violação das políticas do WhatsApp."
                    : $"A Meta apontou uma violação das políticas do WhatsApp ({aviso.Violacao.Trim()}).";
                return new MudancaDeConta(null, violacao, LimparMotivo: false, Banir: false, Reativar: false,
                    new DesfechoMeta(TipoEventoConexao.Restricao, SeveridadeEvento.Critico,
                        "A Meta apontou uma violação de política na conta do WhatsApp",
                        violacao + " Repetir pode levar à restrição da conta."));

            case "DISABLED_UPDATE":
                return Banimento(aviso);

            // COEX-XX: a clínica desligou o CareIn do numero (pelo app WhatsApp Business ou pelo
            // gerenciador da Meta). A conta continua boa: so este parceiro saiu. Desconecta sem banir,
            // e quem religa e o "Reconectar com a Meta".
            case "PARTNER_REMOVED":
                return new MudancaDeConta(null, null, LimparMotivo: false, Banir: false, Reativar: false,
                    new DesfechoMeta(TipoEventoConexao.Restricao, SeveridadeEvento.Critico,
                        "O CareIn foi desligado deste número na Meta",
                        "Nada entra nem sai por aqui até alguém clicar em Reconectar com a Meta. As "
                      + "conversas continuam no CareIn."),
                    Desconectar: true);

            case "ACCOUNT_DELETED":
                return new MudancaDeConta(StatusWaba.Banida, "A conta do WhatsApp foi apagada na Meta.",
                    LimparMotivo: false, Banir: true, Reativar: false,
                    new DesfechoMeta(TipoEventoConexao.Restricao, SeveridadeEvento.Critico,
                        "A conta do WhatsApp foi apagada na Meta",
                        "Nada sai por este número. As conversas continuam no CareIn."));

            default:
                return null;
        }
    }

    private static MudancaDeConta? Banimento(AvisoConta aviso)
    {
        var data = DataLegivel(aviso.DataBanimento);
        switch (Maiusculo(aviso.EstadoBanimento))
        {
            case "DISABLE":
                return new MudancaDeConta(StatusWaba.Banida, "A Meta desativou a conta do WhatsApp.",
                    LimparMotivo: false, Banir: true, Reativar: false,
                    new DesfechoMeta(TipoEventoConexao.Restricao, SeveridadeEvento.Critico,
                        "A Meta desativou a conta do WhatsApp",
                        "Nada sai por este número. Recorra pelo Gerenciador do WhatsApp, na Meta; as "
                      + "conversas continuam no CareIn."));

            case "SCHEDULE_FOR_DISABLE":
                var quando = data == null ? "" : $" para {data}";
                var motivo = $"A Meta programou a desativação da conta{quando}.";
                return new MudancaDeConta(StatusWaba.Restrita, motivo, LimparMotivo: false, Banir: false, Reativar: false,
                    new DesfechoMeta(TipoEventoConexao.Restricao, SeveridadeEvento.Critico,
                        "A Meta vai desativar a conta do WhatsApp",
                        motivo + " Veja o motivo e recorra pelo Gerenciador do WhatsApp, na Meta."));

            case "REINSTATE":
                return new MudancaDeConta(StatusWaba.Ativa, null, LimparMotivo: true, Banir: false, Reativar: true,
                    new DesfechoMeta(TipoEventoConexao.Restricao, SeveridadeEvento.Info,
                        "A Meta reativou a conta do WhatsApp", null));

            default:
                return null;
        }
    }

    /// <summary>O aviso de REVISAO da conta (`account_review_update`).</summary>
    public static MudancaDeConta? Revisao(AvisoRevisao aviso) => Maiusculo(aviso.Decisao) switch
    {
        "APPROVED" => new MudancaDeConta(StatusWaba.Ativa, null, LimparMotivo: true, Banir: false, Reativar: false,
            new DesfechoMeta(TipoEventoConexao.Revisao, SeveridadeEvento.Info,
                "A Meta aprovou a conta do WhatsApp", null)),
        "REJECTED" => new MudancaDeConta(StatusWaba.Restrita, "A revisão da conta foi reprovada pela Meta.",
            LimparMotivo: false, Banir: false, Reativar: false,
            new DesfechoMeta(TipoEventoConexao.Revisao, SeveridadeEvento.Critico,
                "A Meta reprovou a conta do WhatsApp",
                "Veja o motivo no Gerenciador do WhatsApp, na Meta, e peça uma nova revisão.")),
        "PENDING" or "DEFERRED" => new MudancaDeConta(StatusWaba.EmRevisao, null, LimparMotivo: false, Banir: false,
            Reativar: false,
            new DesfechoMeta(TipoEventoConexao.Revisao, SeveridadeEvento.Info,
                "A conta do WhatsApp está em revisão na Meta", null)),
        _ => null
    };

    /// <summary>Aplica a mudanca de conta numa conexao. Devolve se o STATUS da conexao mudou — e o
    /// que o painel precisa saber na hora.
    ///
    /// ⚠️ BANIDA SO SAI PELA REATIVACAO DA META. Uma revisao aprovada ou uma restricao retirada nao
    /// devolvem o numero: quem tirou o banimento tem de ser quem o pos.</summary>
    public static bool AplicarConta(Conexao conexao, MudancaDeConta mudanca, DateTime agora)
    {
        if (conexao.StatusWaba == StatusWaba.Banida && !mudanca.Reativar) return false;

        if (mudanca.Status is { } status) conexao.StatusWaba = status;
        if (mudanca.LimparMotivo) conexao.MotivoRestricao = null;
        else if (mudanca.Motivo != null) conexao.MotivoRestricao = mudanca.Motivo;

        // "Inativa": desconectada, como um numero que caiu. A resposta manual recusa, as automacoes
        // esperam, e o verificador de 5 minutos nao a religa enquanto a conta estiver banida (ver
        // `RoteadorWhatsApp.StatusInstanciaAsync`). A reativacao so tira a trava: quem religa e a
        // proxima conferencia.
        //
        // COEX-XX: o parceiro removido desconecta igual, e a trava e `ParceiroRemovidoEm` — a conta
        // nao foi banida, e o verificador religaria a conexao na rodada seguinte.
        if (mudanca.Desconectar)
            conexao.ParceiroRemovidoEm = agora;

        var desliga = mudanca.Banir || mudanca.Desconectar;
        if (!desliga || conexao.Status == StatusConexao.Desconectado) return false;
        conexao.Status = StatusConexao.Desconectado;
        conexao.StatusEm = agora;
        conexao.ConferidoEm = agora;
        conexao.DesconectadoEm = agora;
        return true;
    }

    private static string MotivoDasRestricoes(IReadOnlyList<RestricaoConta> restricoes)
    {
        var partes = restricoes.Select(r =>
        {
            var o = Maiusculo(r.Tipo) switch
            {
                "RESTRICTED_BIZ_INITIATED_MESSAGING" => "não pode iniciar conversas, só responder",
                "RESTRICTED_CUSTOMER_INITIATED_MESSAGING" => "não pode responder às conversas dos pacientes",
                "RESTRICTED_ADD_PHONE_NUMBER_ACTION" => "não pode adicionar números novos",
                _ => r.Tipo.Trim()
            };
            var ate = DataLegivel(r.Expira);
            return ate == null ? o : $"{o} (até {ate})";
        });
        return "A conta " + string.Join("; ", partes) + ".";
    }

    // ==================================================================== a tela
    /// <summary>O que a tela da conexao mostra, pronto. NULO na Evolution: a secao inteira some.</summary>
    public static SituacaoMetaDto? ParaTela(
        CanalWhatsapp canal, QualidadeMeta? qualidade, DateTime? sinalizadoEm, string? limite,
        StatusWaba? conta, string? motivo, DateTime? atualizadaEm, string? alerta)
    {
        if (canal != CanalWhatsapp.CloudApi) return null;

        var (rotuloQualidade, tomQualidade) = sinalizadoEm != null
            ? ("Baixa · sinalizado pela Meta", TomPerigo)
            : qualidade is { } cor ? RotuloDa(cor) : ("Ainda sem leitura", TomNeutro);

        var (rotuloConta, tomConta) = conta switch
        {
            StatusWaba.Ativa => ("Ativa", TomOk),
            StatusWaba.Restrita => ("Restrita", TomPerigo),
            StatusWaba.Banida => ("Desativada pela Meta", TomPerigo),
            StatusWaba.EmRevisao => ("Em revisão", TomAtencao),
            _ => ("Sem aviso da Meta", TomNeutro)
        };

        return new SituacaoMetaDto(
            rotuloQualidade, tomQualidade, RotuloLimite(limite) ?? "Sem aviso da Meta",
            rotuloConta, tomConta, motivo, atualizadaEm, alerta);
    }

    /// <summary>A qualidade de um TEMPLATE na tela Templates (TPL-XX). Nula ate o primeiro aviso da
    /// Meta: a tela nao mostra nada, em vez de um "sem leitura" em cada linha.</summary>
    public static (string Rotulo, string Tom)? QualidadeDoModelo(QualidadeMeta? qualidade) =>
        qualidade is { } cor ? RotuloDa(cor) : null;

    /// <summary>Uma escrita so para a qualidade do numero e a do template.</summary>
    private static (string Rotulo, string Tom) RotuloDa(QualidadeMeta cor) => cor switch
    {
        QualidadeMeta.Verde => ("Alta", TomOk),
        QualidadeMeta.Amarelo => ("Média", TomAtencao),
        QualidadeMeta.Vermelho => ("Baixa", TomPerigo),
        _ => ("Sem medida ainda", TomNeutro)
    };

    public static (string Rotulo, string Tom) Severidade(SeveridadeEvento severidade) => severidade switch
    {
        SeveridadeEvento.Critico => ("Crítico", TomPerigo),
        SeveridadeEvento.Atencao => ("Atenção", TomAtencao),
        _ => ("Informativo", TomNeutro)
    };

    /// <summary>`TIER_1K` vira "1.000 conversas iniciadas por dia". O que nao se reconhece sai como
    /// veio: a Meta mudou o formato em 2025, e um texto cru e melhor que nenhum.</summary>
    public static string? RotuloLimite(string? limite)
    {
        if (string.IsNullOrWhiteSpace(limite)) return null;
        var bruto = limite.Trim();
        var s = bruto.ToUpperInvariant();

        if (s is "TIER_UNLIMITED" or "UNLIMITED") return "Sem limite de conversas iniciadas por dia";

        var tier = Regex.Match(s, @"^TIER_(\d+)(K?)$");
        if (tier.Success && long.TryParse(tier.Groups[1].Value, out var base_))
        {
            var total = tier.Groups[2].Value == "K" ? base_ * 1000 : base_;
            return $"{total.ToString("N0", Br)} conversas iniciadas por dia";
        }

        if (long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var numero))
            return $"{numero.ToString("N0", Br)} conversas iniciadas por dia";

        return bruto;
    }

    // ==================================================================== apoio
    /// <summary>Os digitos do numero: `+55 84 9123-4567` e `5584912345678` sao o mesmo.</summary>
    public static string Digitos(string? numero) =>
        new((numero ?? "").Where(char.IsAsciiDigit).ToArray());

    private static string Maiusculo(string? s) => (s ?? "").Trim().ToUpperInvariant();

    /// <summary>A data que a Meta manda (ISO ou segundos desde 1970) em dd/MM/aaaa. Nulo quando nao
    /// da para ler.</summary>
    private static string? DataLegivel(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        var v = valor.Trim();

        if (long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var segundos))
            return DateTimeOffset.FromUnixTimeSeconds(segundos).UtcDateTime.ToString("dd/MM/yyyy", Br);

        if (DateTimeOffset.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var data))
            return data.UtcDateTime.ToString("dd/MM/yyyy", Br);

        return null;
    }
}
