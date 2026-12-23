using CareIn.Core.Entidades;
using CareIn.Core.Servicos;

namespace CareIn.Core.Whatsapp;

/// <summary>Quanto sai por um número, agora: tudo, só parte (ex.: conta restrita) ou nada.</summary>
public enum EnvioDoNumero { Normal, Limitado, Nenhum }

/// <summary>===================== A SITUAÇÃO DO NÚMERO, UMA FONTE SÓ =====================
///
/// Conexão, Plano, Lembretes, Lista de espera, Início e o operador perguntam AQUI se um número
/// funciona. Antes cada tela respondia do seu jeito, e o Plano dizia "Ligado" para um número que a
/// Conexão mostrava como caído.
///
/// Sai do que está GRAVADO na linha: o estado, a última conferência e o problema que ela achou. Por
/// isso a resposta não muda entre duas leituras: só muda quando alguém confere de novo.
/// ==================================================================================</summary>
public static class SituacaoDoNumero
{
    /// <summary>`Causa` é o pedaço que entra em "Ligados, mas não enviando: …"; nula quando está tudo certo.</summary>
    public sealed record Leitura(string Codigo, string Tom, string Texto, string? Causa, string? Explicacao, EnvioDoNumero Envio);

    public static Leitura De(Conexao c, bool oficialLiberado)
    {
        var oficial = c.Canal == CanalWhatsapp.CloudApi;

        if (oficial && c.StatusWaba == StatusWaba.Banida)
            return new("desativado", SituacaoNaMeta.TomPerigo, "Conta desativada pela Meta", "conta desativada pela Meta",
                "Nada sai por este número. Recorra pelo Gerenciador do WhatsApp, na Meta.", EnvioDoNumero.Nenhum);
        if (oficial && c.ParceiroRemovidoEm != null)
            return new("desligado_na_meta", SituacaoNaMeta.TomPerigo, "Desligado na Meta", "número desligado na Meta",
                "O CareIn foi desligado deste número na conta da Meta. Reconecte o número para voltar a usar.", EnvioDoNumero.Nenhum);

        // O provedor recusou a conexão na última conferência: vale mais do que o "conectado" de antes.
        if (c.ProblemaConferencia is { } problema)
            return new("reconectar", SituacaoNaMeta.TomPerigo, "Precisa reconectar", "a conexão do número precisa ser refeita",
                problema, EnvioDoNumero.Nenhum);

        switch (c.Status)
        {
            case StatusConexao.Conectado:
                if (OficialForaDoPlano.Bloqueia(c.Canal, oficialLiberado))
                    return new("so_recebe", SituacaoNaMeta.TomAtencao, "Só recebe mensagens", "o número oficial só recebe neste plano",
                        OficialForaDoPlano.Motivo, EnvioDoNumero.Nenhum);
                if (oficial && c.StatusWaba == StatusWaba.Restrita)
                    return new("restrito", SituacaoNaMeta.TomPerigo, "Com restrição da Meta", "conta com restrição da Meta",
                        c.MotivoRestricao ?? "A Meta limitou o que esta conta pode enviar. Veja o motivo no Gerenciador do WhatsApp.",
                        EnvioDoNumero.Limitado);
                if (oficial && (c.SinalizadoEm != null || c.Qualidade is QualidadeMeta.Vermelho or QualidadeMeta.Amarelo))
                {
                    var baixa = c.SinalizadoEm != null || c.Qualidade == QualidadeMeta.Vermelho;
                    return new("qualidade", baixa ? SituacaoNaMeta.TomPerigo : SituacaoNaMeta.TomAtencao,
                        $"Funcionando · qualidade {(baixa ? "baixa" : "média")}", null, null, EnvioDoNumero.Normal);
                }
                return new("funcionando", SituacaoNaMeta.TomOk, "Funcionando", null, null, EnvioDoNumero.Normal);

            case StatusConexao.Conectando:
                return new("conectando", TomInfo, "Conectando", "número ainda conectando", null, EnvioDoNumero.Nenhum);
            case StatusConexao.Offline:
                return new("fora_do_ar", SituacaoNaMeta.TomAtencao, "WhatsApp fora do ar", "serviço de WhatsApp fora do ar",
                    "O serviço de WhatsApp não respondeu na última verificação. Não precisa reconectar: tente de novo em alguns minutos.",
                    EnvioDoNumero.Nenhum);
            case StatusConexao.NaoCriada:
                return new("nao_conectado", SituacaoNaMeta.TomNeutro, "Ainda não conectado", "número ainda não conectado",
                    null, EnvioDoNumero.Nenhum);
            default:
                return new("desconectado", SituacaoNaMeta.TomPerigo, "Desconectado: mensagens não saem", "número desconectado",
                    oficial
                        ? "A Meta não aceita mais a conexão deste número: ela venceu ou foi retirada. Reconecte o número."
                        : "O celular saiu do CareIn. Reconecte o número com o QR Code.",
                    EnvioDoNumero.Nenhum);
        }
    }

    public const string TomInfo = "info";

    public static SituacaoNumeroDto ParaTela(Conexao c, bool oficialLiberado)
    {
        var s = De(c, oficialLiberado);
        return new SituacaoNumeroDto(s.Codigo, s.Tom, s.Texto, s.Explicacao, s.Envio != EnvioDoNumero.Nenhum, c.ConferidoEm);
    }
}

/// <summary>===================== O ESTADO EFETIVO DE UM ENVIO AUTOMÁTICO =====================
///
/// "Ligado" na configuração não quer dizer que sai. Aqui a chave da clínica, o plano, o número e os
/// modelos viram UMA frase, com o lugar onde se corrige. Vale para lembretes e lista de espera, e é a
/// mesma no menu da Clínica, no topo da seção e no cartão do Plano. Não decide envio: quem decide é a
/// `SaidaDaAutomatica`, na hora; isto só descreve com as mesmas condições.
/// ==========================================================================================</summary>
public static class SituacaoDoEnvio
{
    public const string Desligado = "desligado";
    public const string Enviando = "ok";
    public const string Limitado = "limitado";
    public const string NaoEnvia = "nao_envia";

    /// <summary>As palavras de cada recurso ("Ligados"/"Ligada"), a aba onde ele se configura e o texto de quando tudo sai.</summary>
    public sealed record Recurso(string Ligado, string Desligado, string Funcionando, string Aba);

    public static readonly Recurso Lembretes = new("Ligados", "Desligados", "Ligados", "lembretes");
    public static readonly Recurso ListaDeEspera = new("Ligada", "Desligada", "Oferecendo vagas", "lista-espera");

    /// <param name="conexao">O número por onde sai (o escolhido, ou o único conectado); nulo = nenhum.</param>
    /// <param name="precisaEscolher">Há mais de um número conectado e nenhum escolhido.</param>
    /// <param name="modelos">Os modelos em uso no número oficial; nulo na lista = nenhum escolhido;
    /// lista vazia = nenhum envio marcado.</param>
    public static SituacaoEnvioDto De(Recurso r, bool ativo, bool planoEnvia, Conexao? conexao, bool precisaEscolher,
        bool oficialLiberado, IReadOnlyList<ModeloMensagem?> modelos)
    {
        if (!ativo) return new(Desligado, SituacaoNaMeta.TomNeutro, r.Desligado, r.Desligado, null, null, null);

        SituacaoEnvioDto Parado(string causa, string acao, string rota) =>
            new(NaoEnvia, SituacaoNaMeta.TomPerigo, $"{r.Ligado}, mas não enviando: {causa}", $"{r.Ligado}, mas sem enviar", causa, acao, rota);
        SituacaoEnvioDto Parcial(string causa, string acao, string rota) =>
            new(Limitado, SituacaoNaMeta.TomAtencao, $"{r.Ligado}, com envio limitado: {causa}", $"{r.Ligado}, envio limitado", causa, acao, rota);

        if (!planoEnvia) return Parado("bloqueado pelo plano", "Ver o plano", "/plano");
        var aqui = $"/clinica?aba={r.Aba}";
        if (modelos.Count == 0) return Parado("nenhum momento de envio marcado", "Escolher quando enviar", aqui);
        if (conexao is null)
            return precisaEscolher
                ? Parado("falta escolher o número", "Escolher o número", aqui)
                : Parado("nenhum número conectado", "Conectar um número", "/conexoes");

        var numero = SituacaoDoNumero.De(conexao, oficialLiberado);
        if (numero.Envio == EnvioDoNumero.Nenhum)
            return Parado(numero.Causa!, numero.Codigo switch
            {
                "so_recebe" => "Ver o plano",
                "fora_do_ar" or "desativado" => "Ver o número",
                "nao_conectado" or "conectando" => "Conectar o número",
                _ => "Reconectar o número"
            }, numero.Codigo == "so_recebe" ? "/plano" : "/conexoes");
        if (numero.Envio == EnvioDoNumero.Limitado) return Parcial(numero.Causa!, "Ver o número", "/conexoes");

        if (conexao.Canal == CanalWhatsapp.CloudApi)
        {
            // Sem modelo aprovado só sai para quem escreveu nas últimas 24 horas.
            if (modelos.Any(m => m is null)) return Parcial("falta escolher o modelo", "Escolher o modelo", aqui);
            if (modelos.Any(m => m!.WabaId != conexao.WabaId)) return Parcial("o modelo é de outra conta", "Escolher o modelo", aqui);
            if (modelos.FirstOrDefault(m => m!.Status == StatusModelo.Rejeitado) is not null)
                return Parcial("modelo reprovado", "Ver os modelos", "/modelos");
            if (modelos.FirstOrDefault(m => m!.Status == StatusModelo.Enviado) is not null)
                return Parcial("modelo em análise", "Ver os modelos", "/modelos");
            if (modelos.Any(m => m!.Status != StatusModelo.Aprovado)) return Parcial("modelo em rascunho", "Ver os modelos", "/modelos");
        }
        return new(Enviando, SituacaoNaMeta.TomOk, r.Funcionando, r.Funcionando, null, null, null);
    }
}
