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

    /// <summary>pbkdf2$iteracoes$salt$hash (ver `HashSenha`). NULO enquanto o convite não foi
    /// aceito: a pessoa ainda não escolheu a senha, e o login a trata como conta inexistente.</summary>
    public string? SenhaHash { get; set; }

    /// <summary>SHA-256 (hex) do token do convite. O token em claro só existe na resposta de quem
    /// convidou — o banco nunca o guarda, então um dump não abre convite nenhum.</summary>
    public string? ConviteHash { get; set; }
    public DateTime? ConviteExpiraEm { get; set; }

    /// <summary>Convidado que ainda não aceitou.</summary>
    public bool ConvitePendente => SenhaHash is null;

    public PapelUsuario Papel { get; set; }
    public bool Ativo { get; set; } = true;

    /// <summary>Bloqueio persistente por conta, cross-IP (ver `PoliticaLogin`).</summary>
    public short FalhasLogin { get; set; }
    public DateTime? BloqueadoAte { get; set; }

    /// <summary>Versão da sessão. Vai no token (claim `sv`) e cada requisição confere; sobe a
    /// cada login, saída, troca de senha ou mudança de acesso, e derruba o login aberto antes. Só muda
    /// por `Sessoes.SubirVersaoAsync`.</summary>
    public int VersaoSessao { get; set; }

    public DateTime? UltimoAcessoEm { get; set; }
    public DateTime CriadoEm { get; set; }

    public Clinica Clinica { get; set; } = null!;
}
