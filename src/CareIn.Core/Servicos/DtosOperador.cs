namespace CareIn.Core.Servicos;

// ===================== PAINEL DO OPERADOR SOFTIO (FASE 4, BLOCO 6) =====================
// O operador vê a clínica como CLIENTE: cadastro, equipe, WhatsApp e números agregados do piloto.
// Nada de paciente (nome, telefone, conversa) e nada de prontuário sai por aqui.

/// <summary>Uma linha da lista de clínicas, com o plano (Fase 4, bloco 5). `Plano` nulo = clínica sem
/// assinatura (defeito: toda clínica nasce no piloto).</summary>
public sealed record ClinicaDoOperador(
    long Id, string Nome, string Slug, bool Bloqueada, string? BloqueadaEm, string? MotivoBloqueio, string CriadaEm,
    int Usuarios, int ConvitesPendentes, string? UltimoAcessoEm,
    WhatsappDaClinicaOperador Whatsapp, PlanoDaClinicaResumo? Plano = null,
    AtivacaoDaClinica? Ativacao = null, bool Demonstracao = false, string? TipoNome = null,
    ImplantacaoDaClinica? Implantacao = null);

/// <summary>Em que passo da implantação a clínica parou e há quantos dias, contados do último passo
/// concluído. `Passo` nulo = concluída. Só o andamento: nenhum dado de paciente.</summary>
public sealed record ImplantacaoDaClinica(int Feitos, int Total, string? Passo, int? ParadaHaDias, IReadOnlyList<PassoOnboarding> Passos, string Texto);

/// <summary>Até onde a clínica chegou: `Etapa` é o que FALTA ("convite", "whatsapp", "mensagem") ou "ativa".
/// `ParadaHaDias` conta desde o passo anterior; `DiasAteMensagem`, da criação à primeira mensagem enviada.
/// `Atencao` junta a etapa que falta com o piloto acabando ou encerrado; vazia em clínica bloqueada ou de
/// demonstração, que não são cliente travado.</summary>
public sealed record AtivacaoDaClinica(string Etapa, int? ParadaHaDias, string? PrimeiraMensagemEm, int? DiasAteMensagem,
    IReadOnlyList<string> Atencao);

/// <summary>O WhatsApp da clínica, contado: quantos números, quantos conectados, avisos abertos. `Limite` e
/// `OficialLiberado` são o que vale agora; `LimiteProprio` e `OficialAParte` dizem se vêm de um ajuste do
/// operador nesta clínica, e `LimiteDoPlano`/`OficialDoPlano`, o que o plano dá.</summary>
public sealed record WhatsappDaClinicaOperador(
    int Numeros, int Conectados, int Limite, bool OficialLiberado, int AlertasCriticos,
    int LimiteDoPlano = 0, bool LimiteProprio = false, bool OficialDoPlano = false, bool OficialAParte = false);

public sealed record ConexaoDoOperador(long Id, string Nome, string Canal, string Status, string? StatusEm, string? Qualidade);

/// <summary>Quem tem acesso à clínica (a equipe do cliente; não é dado de paciente).</summary>
public sealed record UsuarioDoOperador(
    long Id, string Nome, string Email, string Papel, bool Ativo, bool ConvitePendente, string? ConviteExpiraEm,
    string? UltimoAcessoEm);

/// <summary>`Detalhe` é a frase pronta para ler (`HistoricoDoOperador`), nunca o código da trilha.</summary>
public sealed record EventoDoOperador(string Quando, string Acao, string? Detalhe);

public sealed record DetalheClinicaOperador(
    ClinicaDoOperador Clinica, string FusoHorario, bool PortalAtivo,
    IReadOnlyList<UsuarioDoOperador> Usuarios, IReadOnlyList<ConexaoDoOperador> Conexoes,
    MetricasDto Metricas, IReadOnlyList<EventoDoOperador> UltimosEventosDoOperador, DescontoDoOperadorDto? Desconto = null);

public sealed record BloqueioDeClinica(string? Motivo);
public sealed record MarcaDeDemonstracao(bool Demonstracao);

/// <summary>O token do convite, ou o do link de nova senha do dono: sai uma vez só, para o operador entregar.</summary>
public sealed record ConviteDoOperador(long UsuarioId, string Token, string ExpiraEm);

public interface IServicoOperador
{
    Task<IReadOnlyList<ClinicaDoOperador>> ListarAsync(CancellationToken ct);
    Task<DetalheClinicaOperador> DetalharAsync(long clinicaId, CancellationToken ct);
    Task<ClinicaDoOperador> BloquearAsync(long clinicaId, string? motivo, string? ip, CancellationToken ct);
    Task<ClinicaDoOperador> DesbloquearAsync(long clinicaId, string? ip, CancellationToken ct);
    Task<ClinicaDoOperador> MarcarDemonstracaoAsync(long clinicaId, bool demonstracao, string? ip, CancellationToken ct);
    Task<ConviteDoOperador> ReenviarConviteAsync(long clinicaId, long usuarioId, string? ip, CancellationToken ct);
}
