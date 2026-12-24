using CareIn.Core.Whatsapp;

namespace CareIn.Core.Servicos;

// ===================== IMPLANTAÇÃO GUIADA (ETAPA 2) =====================

/// <summary>A tela guiada: os passos, na ordem, e o que cada um precisa mostrar. Tudo derivado do estado
/// real da clínica; nada aqui é marcado à mão.</summary>
public sealed record GuiaDaImplantacao(
    IReadOnlyList<PassoOnboarding> Passos, bool Concluido, string? Telefone,
    LimiteDeQuemAtende Limite, IReadOnlyList<ProfissionalNoGuia> Profissionais,
    WhatsappNoGuia Whatsapp, ConsultaDeTesteDto? Teste, string? TipoNome = null);

/// <summary>`Limite` nulo = o plano não limita. Só a conta de vagas: valor de mensalidade não aparece aqui.</summary>
public sealed record LimiteDeQuemAtende(string? Plano, int? Limite, int Ativos);
public sealed record ProfissionalNoGuia(long Id, string Nome, bool TemHorario);
public sealed record WhatsappNoGuia(bool Conectado, string? Numero, SituacaoEnvioDto Lembretes);

// ==================================================================== quem atende, em lote
/// <summary>Uma linha como a pessoa escreveu. `Acesso`: sem, convite ou meu (o login de quem está
/// importando). `Especialidades` separadas por vírgula ou ponto e vírgula.</summary>
public sealed record LinhaQuemAtende(string? Nome, string? Especialidades = null, string? Registro = null, string? Duracao = null,
    string? Email = null, string? Acesso = null, string? Papel = null);

/// <summary>`Situacao`: novo, ja_cadastrado (fica como está) ou com_erro. `Erros` por campo, para a tela
/// mostrar no lugar certo.</summary>
public sealed record LinhaConferida(int Numero, LinhaQuemAtende Linha, string Situacao,
    IReadOnlyDictionary<string, string> Erros, IReadOnlyList<string> Avisos);

/// <summary>`Impedimento` = o que barra a lista inteira (as vagas do plano).</summary>
public sealed record ConferenciaQuemAtende(IReadOnlyList<LinhaConferida> Linhas, int Novos, int JaCadastrados, int ComErro,
    LimiteDeQuemAtende Limite, string? Impedimento, IReadOnlyList<string> EspecialidadesNovas, IReadOnlyList<string> ColunasIgnoradas);

public sealed record ListaQuemAtende(IReadOnlyList<LinhaQuemAtende>? Linhas);

/// <summary>O token sai só aqui, uma vez: o dono entrega o link.</summary>
public sealed record ConviteDeQuemAtende(long UsuarioId, string Nome, string Email, string Token, DateTime ExpiraEm);
public sealed record QuemAtendeGravado(int Criados, int JaCadastrados, IReadOnlyList<string> EspecialidadesCriadas,
    IReadOnlyList<ConviteDeQuemAtende> Convites);

// ==================================================================== semana sugerida
/// <summary>`Turnos` nulo = a semana da clínica; preenchido = a exceção deste profissional.</summary>
public sealed record HorarioDoProfissional(long ProfissionalId, IReadOnlyList<TurnoSemanal>? Turnos = null);
/// <summary>Feriado da cidade, que cai todo ano no mesmo dia.</summary>
public sealed record FeriadoMunicipal(int Dia, int Mes, string? Nome);
public sealed record AplicacaoDaSemana(IReadOnlyList<TurnoSemanal>? Turnos, IReadOnlyList<HorarioDoProfissional>? Profissionais,
    bool FeriadosNacionais = false, IReadOnlyList<FeriadoMunicipal>? FeriadosMunicipais = null);

public sealed record ProfissionalNaSemana(long Id, string Nome, IReadOnlyList<TurnoSemanal> Turnos);
/// <summary>`Turnos` é a sugestão de segunda a sexta; `Sabado`, a do sábado, que a clínica liga se atende.
/// `Feriados`: os que já estão na agenda daqui para a frente.</summary>
public sealed record SemanaSugerida(IReadOnlyList<TurnoSemanal> Turnos, IReadOnlyList<TurnoSemanal> Sabado,
    IReadOnlyList<ProfissionalNaSemana> Profissionais, IReadOnlyList<FeriadoDto> Feriados, bool TemNacionais);
public sealed record SemanaAplicada(int Profissionais, int FeriadosCriados, IReadOnlyList<ConsultaAfetada> ConsultasAfetadas);

// ==================================================================== consulta de teste
/// <summary>`EnviarLembrete`: manda agora o lembrete da véspera para o telefone informado.</summary>
public sealed record NovaConsultaDeTeste(string? Telefone, long? ProfissionalId = null, bool EnviarLembrete = false);
public sealed record ConsultaDeTesteDto(long ConsultaId, string Inicio, string ProfissionalNome, string? Telefone, string Estado,
    LembreteDto? Lembrete);

public interface IServicoGuiaImplantacao
{
    Task<GuiaDaImplantacao> GuiaAsync(CancellationToken ct);
    Task<ConsultaDeTesteDto> MarcarTesteAsync(NovaConsultaDeTeste nova, CancellationToken ct);
    Task ApagarTesteAsync(CancellationToken ct);
}

public interface IServicoQuemAtende
{
    Task<ConferenciaQuemAtende> LerAsync(string? texto, byte[]? arquivo, string? nomeDoArquivo, CancellationToken ct);
    Task<ConferenciaQuemAtende> ConferirAsync(ListaQuemAtende lista, CancellationToken ct);
    Task<QuemAtendeGravado> GravarAsync(ListaQuemAtende lista, CancellationToken ct);
}
