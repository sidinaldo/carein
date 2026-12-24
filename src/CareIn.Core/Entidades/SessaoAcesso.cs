namespace CareIn.Core.Entidades;

/// <summary>===================== UM LOGIN, UMA SESSÃO =====================
///
/// Cada entrada no CareIn vira uma linha: quem, quando, de que IP e de que navegador, e como acabou.
/// `Versao` é a `Usuario.VersaoSessao` que aquele login recebeu — é ela que vai no token (claim
/// `sv`), então a linha e o token se acham sem guardar token nenhum no banco.
///
/// Quem decide se o token vale continua sendo a versão no usuário; esta tabela conta a história e
/// diz ao navegador derrubado POR QUE ele caiu.
/// ======================================================================</summary>
public class SessaoAcesso : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }
    public long UsuarioId { get; set; }
    public int Versao { get; set; }

    public DateTime InicioEm { get; set; }
    /// <summary>Quando o token vence sozinho.</summary>
    public DateTime ExpiraEm { get; set; }
    public string? Ip { get; set; }
    /// <summary>"Chrome no Windows". Nulo quando o navegador não se identificou.</summary>
    public string? Navegador { get; set; }

    /// <summary>Nulos os dois enquanto ninguém encerrou.</summary>
    public DateTime? EncerradaEm { get; set; }
    public MotivoFimSessao? Motivo { get; set; }
}

public enum MotivoFimSessao
{
    /// <summary>O mesmo login entrou em outro navegador.</summary>
    OutroLogin,
    /// <summary>A pessoa clicou em Sair.</summary>
    Saiu,
    SenhaTrocada,
    /// <summary>O papel mudou, a pessoa foi desativada ou a clínica foi bloqueada.</summary>
    AcessoAlterado,
    /// <summary>O token venceu sem ninguém sair (visto no login seguinte).</summary>
    Expirou
}

public static class MotivosFimSessao
{
    private static readonly IReadOnlyDictionary<MotivoFimSessao, string> Textos = new Dictionary<MotivoFimSessao, string>
    {
        [MotivoFimSessao.OutroLogin] = "outro_login",
        [MotivoFimSessao.Saiu] = "saiu",
        [MotivoFimSessao.SenhaTrocada] = "senha_trocada",
        [MotivoFimSessao.AcessoAlterado] = "acesso_alterado",
        [MotivoFimSessao.Expirou] = "expirou"
    };

    public static IEnumerable<string> Todos => Textos.Values;
    public static string Texto(MotivoFimSessao m) => Textos[m];
    public static MotivoFimSessao DoTexto(string s) => Textos.Single(t => t.Value == s).Key;
}
