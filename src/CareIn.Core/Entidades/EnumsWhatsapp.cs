namespace CareIn.Core.Entidades;

// Os enums do canal WhatsApp, copiados do Nexora. No banco vão como TEXTO MINÚSCULO com CHECK
// (padrão do CareIn), e não como enum do Postgres: o texto de cada valor mora em `TextosWhatsapp`,
// num lugar só, e é o mesmo que sai na API.

/// <summary>Por onde a conexão fala com o WhatsApp.
///
/// `Evolution` = pareado por QR, sem janela de atendimento. `CloudApi` = a API oficial da Meta;
/// texto livre só nas 24h depois da última mensagem do paciente.
///
/// ⚠️ NUNCA MUDA DEPOIS DE CRIADA. O número sai do aplicativo ao entrar na Cloud API, e o histórico do
/// aparelho não migra: trocar de canal é criar outra conexão e apagar a antiga.</summary>
public enum CanalWhatsapp
{
    Evolution,
    CloudApi
}

/// <summary>O estado de um número. `Offline` = a Evolution não respondeu (problema NOSSO, a clínica
/// não tem o que fazer); `Desconectado` = a instância existe mas o número caiu (a clínica precisa
/// parear de novo). Colapsar os dois faria a tela mandar escanear QR quando a culpa é da infraestrutura.</summary>
public enum StatusConexao
{
    NaoCriada,
    Conectando,
    Conectado,
    Desconectado,
    Offline
}

/// <summary>A categoria de um template na Meta. `utility` é sobre algo que o paciente já pediu
/// (lembrete, confirmação); `marketing` é oferta. `authentication` existe no vocabulário da Meta, mas
/// o corpo dele é fixo e não é escrito por aqui.</summary>
public enum CategoriaModelo
{
    Utility,
    Marketing,
    Authentication
}

/// <summary>Onde um template está na revisão da Meta. Só `aprovado` pode ser enviado. `rejeitado`
/// também cobre o template PAUSADO, DESATIVADO ou apagado depois de aprovado: para quem envia, é o
/// mesmo fato — não sai —, e o motivo diz qual foi.</summary>
public enum StatusModelo
{
    Rascunho,
    Enviado,
    Aprovado,
    Rejeitado
}

/// <summary>A qualidade de um número ou template, como a Meta mede (GREEN, YELLOW, RED).
/// `Desconhecida` é o UNKNOWN dela: pouca conversa para medir.</summary>
public enum QualidadeMeta
{
    Verde,
    Amarelo,
    Vermelho,
    Desconhecida
}

/// <summary>A situação da conta do WhatsApp Business (WABA) na Meta. `Banida` cobre a conta
/// desativada e a apagada: para quem envia, é o mesmo fato — nada sai.</summary>
public enum StatusWaba
{
    Ativa,
    Restrita,
    Banida,
    EmRevisao
}

/// <summary>Do que trata um evento da conexão (ver `EventoConexao`).</summary>
public enum TipoEventoConexao
{
    Qualidade,
    Restricao,
    Revisao,
    Limite,
    /// <summary>A importação da agenda e do histórico do app WhatsApp Business (coexistência).</summary>
    Coexistencia
}

/// <summary>O peso de um evento da conexão. Só o `Critico` acende a faixa vermelha na tela.</summary>
public enum SeveridadeEvento
{
    Info,
    Atencao,
    Critico
}

/// <summary>O texto de um enum, nos dois sentidos, e a lista para o CHECK do banco.</summary>
public sealed class MapaDeTexto<T> where T : struct, Enum
{
    private readonly Dictionary<T, string> _texto;
    private readonly Dictionary<string, T> _valor;

    public MapaDeTexto(params (T Valor, string Texto)[] pares)
    {
        _texto = pares.ToDictionary(p => p.Valor, p => p.Texto);
        _valor = pares.ToDictionary(p => p.Texto, p => p.Valor, StringComparer.Ordinal);
        if (_texto.Count != Enum.GetValues<T>().Length)
            throw new InvalidOperationException($"{typeof(T).Name}: todo valor precisa de texto.");
    }

    public string Texto(T valor) => _texto[valor];

    public T? DoTexto(string? texto) => texto != null && _valor.TryGetValue(texto, out var v) ? v : null;

    /// <summary>`coluna IN ('a', 'b')`, para o CHECK.</summary>
    public string Check(string coluna) =>
        $"{coluna} IN ({string.Join(", ", _texto.Values.Select(t => $"'{t}'"))})";
}

/// <summary>Os textos dos enums do canal: o banco, a API e a tela leem daqui.</summary>
public static class TextosWhatsapp
{
    public static readonly MapaDeTexto<CanalWhatsapp> Canal = new(
        (CanalWhatsapp.Evolution, "evolution"), (CanalWhatsapp.CloudApi, "cloud_api"));

    public static readonly MapaDeTexto<StatusConexao> Status = new(
        (StatusConexao.NaoCriada, "nao_criada"), (StatusConexao.Conectando, "conectando"),
        (StatusConexao.Conectado, "conectado"), (StatusConexao.Desconectado, "desconectado"),
        (StatusConexao.Offline, "offline"));

    public static readonly MapaDeTexto<CategoriaModelo> Categoria = new(
        (CategoriaModelo.Utility, "utility"), (CategoriaModelo.Marketing, "marketing"),
        (CategoriaModelo.Authentication, "authentication"));

    public static readonly MapaDeTexto<StatusModelo> StatusModelo = new(
        (Entidades.StatusModelo.Rascunho, "rascunho"), (Entidades.StatusModelo.Enviado, "enviado"),
        (Entidades.StatusModelo.Aprovado, "aprovado"), (Entidades.StatusModelo.Rejeitado, "rejeitado"));

    public static readonly MapaDeTexto<QualidadeMeta> Qualidade = new(
        (QualidadeMeta.Verde, "verde"), (QualidadeMeta.Amarelo, "amarelo"),
        (QualidadeMeta.Vermelho, "vermelho"), (QualidadeMeta.Desconhecida, "desconhecida"));

    public static readonly MapaDeTexto<StatusWaba> StatusWaba = new(
        (Entidades.StatusWaba.Ativa, "ativa"), (Entidades.StatusWaba.Restrita, "restrita"),
        (Entidades.StatusWaba.Banida, "banida"), (Entidades.StatusWaba.EmRevisao, "em_revisao"));

    public static readonly MapaDeTexto<TipoEventoConexao> TipoEvento = new(
        (TipoEventoConexao.Qualidade, "qualidade"), (TipoEventoConexao.Restricao, "restricao"),
        (TipoEventoConexao.Revisao, "revisao"), (TipoEventoConexao.Limite, "limite"),
        (TipoEventoConexao.Coexistencia, "coexistencia"));

    public static readonly MapaDeTexto<SeveridadeEvento> Severidade = new(
        (SeveridadeEvento.Info, "info"), (SeveridadeEvento.Atencao, "atencao"),
        (SeveridadeEvento.Critico, "critico"));

    public static readonly MapaDeTexto<DirecaoMensagem> Direcao = new(
        (DirecaoMensagem.Entrada, "entrada"), (DirecaoMensagem.Saida, "saida"));

    public static readonly MapaDeTexto<TipoMidia> TipoMidia = new(
        (Entidades.TipoMidia.Nenhum, "nenhum"), (Entidades.TipoMidia.Imagem, "imagem"),
        (Entidades.TipoMidia.Audio, "audio"), (Entidades.TipoMidia.Video, "video"),
        (Entidades.TipoMidia.Documento, "documento"));

    public static readonly MapaDeTexto<OrigemMensagem> Origem = new(
        (OrigemMensagem.Manual, "manual"), (OrigemMensagem.Automatica, "automatica"));

    public static readonly MapaDeTexto<EstadoMidia> EstadoMidia = new(
        (Entidades.EstadoMidia.Pendente, "pendente"), (Entidades.EstadoMidia.Baixada, "baixada"),
        (Entidades.EstadoMidia.Recusada, "recusada"), (Entidades.EstadoMidia.Falhou, "falhou"),
        (Entidades.EstadoMidia.Apagada, "apagada"));

    /// <summary>O rótulo que sai na API: `evolution` | `cloud_api`.</summary>
    public static string ParaApi(this CanalWhatsapp canal) => Canal.Texto(canal);

    /// <summary>O rótulo que sai na API: `nao_criada`, `conectado`… (não `ToString().ToLower()`,
    /// que daria "naocriada").</summary>
    public static string ParaApi(this StatusConexao status) => Status.Texto(status);
}

public enum DirecaoMensagem
{
    Entrada,
    Saida
}

/// <summary>Quem fez a mensagem de SAÍDA nascer no CareIn: a recepção (manual) ou uma automática
/// (lembrete, confirmação — Fase 3). Nulo = veio do webhook: do paciente, ou o eco de algo enviado
/// pelo próprio celular da clínica.</summary>
public enum OrigemMensagem
{
    Manual,
    Automatica
}

/// <summary>Onde o anexo recebido está. `Pendente` espera o baixador; `Baixada` está no armazenamento
/// privado da clínica até `expira_em`; `Recusada` não entra (tipo ou tamanho fora da lista);
/// `Falhou` esgotou as tentativas; `Apagada` passou da retenção e o arquivo saiu do disco.</summary>
public enum EstadoMidia
{
    Pendente,
    Baixada,
    Recusada,
    Falhou,
    Apagada
}

public enum TipoMidia
{
    Nenhum,
    Imagem,
    Audio,
    Video,
    Documento
}
