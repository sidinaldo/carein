namespace CareIn.Core.Servicos;

public interface IServicoAutenticacao
{
    Task<RespostaLogin> EntrarAsync(PedidoLogin pedido, string? ip, CancellationToken ct);
    Task<UsuarioLogado> EuAsync(CancellationToken ct);
}

public interface IServicoEquipe
{
    Task<IReadOnlyList<MembroEquipe>> ListarAsync(CancellationToken ct);
    Task<MembroEquipe> ObterAsync(long id, CancellationToken ct);
    Task<MembroEquipe> CriarAsync(NovoMembro novo, CancellationToken ct);
    Task<MembroEquipe> MudarPapelAsync(long id, NovoPapel novo, CancellationToken ct);
    Task<ConviteGerado> ConvidarAsync(NovoConvite novo, CancellationToken ct);
    Task<ConviteGerado> RenovarConviteAsync(long id, CancellationToken ct);
    Task<MembroEquipe> AlterarAtivoAsync(long id, AlteracaoAtivo alteracao, CancellationToken ct);
    Task<PermissoesDoMembro> PermissoesAsync(long id, CancellationToken ct);
    Task<PermissoesDoMembro> AlterarPermissaoAsync(long id, AlteracaoPermissao alteracao, CancellationToken ct);
}

/// <summary>O lado ANÔNIMO do convite: quem recebeu o link vê de onde veio e escolhe a senha.</summary>
public interface IServicoConvite
{
    Task<ConviteParaAceitar> ObterAsync(string token, CancellationToken ct);
    Task AceitarAsync(string token, AceiteConvite aceite, string? ip, CancellationToken ct);
}

public interface IServicoClinica
{
    Task<DadosClinica> ObterAsync(CancellationToken ct);
    Task<DadosClinica> AlterarAsync(AlteracaoClinica alteracao, CancellationToken ct);
    Task<OnboardingDto> OnboardingAsync(CancellationToken ct);
}

public interface IServicoCadastro
{
    Task<ClinicaCriada> CriarClinicaAsync(NovaClinica nova, string? ip, CancellationToken ct);

    /// <summary>Só o operador do CareIn: liga ou desliga o WhatsApp oficial da clínica. Clínica que
    /// não existe = `NaoEncontradoException`.</summary>
    Task<WhatsappOficialDaClinica> AlterarWhatsappOficialAsync(
        long clinicaId, bool liberado, string? ip, CancellationToken ct);

    /// <summary>Só o operador: muda o teto de números de WhatsApp. Abaixo do que a clínica já usa é
    /// recusado (não some número de ninguém).</summary>
    Task<LimiteConexoesDaClinica> AlterarLimiteConexoesAsync(
        long clinicaId, int limite, string? ip, CancellationToken ct);
}

public interface IServicoTrilha
{
    Task<IReadOnlyList<EventoTrilha>> RecentesAsync(int quantidade, CancellationToken ct);
}

/// <summary>Quem muda o acesso de alguém (papel, desativação) avisa aqui para a guarda de sessão
/// em memória da Api esquecer a pessoa, e a mudança valer na hora.</summary>
public interface IEsquecerSessao
{
    void Esquecer(long usuarioId);
}
