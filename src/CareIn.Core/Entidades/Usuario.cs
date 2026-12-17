namespace CareIn.Core.Entidades;

/// <summary>Pessoa que usa o sistema. Pertence a uma clínica.</summary>
public class Usuario : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }

    public string Nome { get; set; } = null!;

    /// <summary>Único no sistema todo (índice em lower(email)): o login acontece antes de se saber
    /// a clínica, então o e-mail é o que a identifica.</summary>
    public string Email { get; set; } = null!;

    /// <summary>pbkdf2$iteracoes$salt$hash (ver `HashSenha`).</summary>
    public string SenhaHash { get; set; } = null!;

    public PapelUsuario Papel { get; set; }
    public bool Ativo { get; set; } = true;

    /// <summary>Bloqueio persistente por conta, cross-IP (ver `PoliticaLogin`).</summary>
    public short FalhasLogin { get; set; }
    public DateTime? BloqueadoAte { get; set; }

    /// <summary>Versão da sessão. Vai no token (claim `sv`) e cada requisição confere; sobe quando
    /// o acesso muda (papel, desativação, senha) e derruba os logins abertos da pessoa.</summary>
    public int VersaoSessao { get; set; }

    public DateTime? UltimoAcessoEm { get; set; }
    public DateTime CriadoEm { get; set; }

    public Clinica Clinica { get; set; } = null!;
}
