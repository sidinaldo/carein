namespace CareIn.Core.Servicos;

// ===================== IMPORTAR A AGENDA JÁ MARCADA (IMPLANTAÇÃO, ETAPA 4) =====================

/// <summary>Uma consulta como estava na planilha. Os ids são escolhas feitas na tela e vencem o texto. `Aceitar`:
/// marcar mesmo com conflito (vira encaixe). `Incluir` falso = está na tela, mas não entra.</summary>
public sealed record LinhaAgenda(string? Paciente, string? Telefone = null, string? Data = null, string? Hora = null, string? Profissional = null,
    string? Tipo = null, string? Duracao = null, long? PacienteId = null, long? ProfissionalId = null, long? TipoConsultaId = null,
    bool Aceitar = false, bool Incluir = true);

/// <summary>`Regra` (todos ou ninguem) vale para os pacientes que esta importação cria.</summary>
public sealed record PedidoDeAgenda(IReadOnlyList<LinhaAgenda>? Linhas, string? DddPadrao = null, string? Regra = null, bool Confirmo = false,
    string? Fonte = null);

public sealed record PacienteParecido(long Id, string Nome);

/// <summary>`Situacao`: nova, para_decidir (tem conflito e ninguém disse para marcar assim mesmo), ja_na_agenda,
/// repetida, passada ou com_erro. `Inicio` é a hora da clínica.</summary>
public sealed record ConsultaConferida(int Numero, LinhaAgenda Linha, string Situacao, string? Telefone, string? Inicio, int? DuracaoMinutos,
    string? Profissional, string? Tipo, bool PacienteNovo, PacienteParecido? Parecido,
    IReadOnlyDictionary<string, string> Erros, IReadOnlyList<string> Avisos, IReadOnlyList<string> Conflitos);

/// <summary>Um nome da planilha que não casou com o cadastro, e em quantas linhas ele aparece.</summary>
public sealed record NomeSemPar(string Texto, int Linhas);

/// <summary>As contagens são só das linhas incluídas.</summary>
public sealed record ConferenciaDeAgenda(IReadOnlyList<ConsultaConferida> Linhas, int Novas, int ParaDecidir, int JaNaAgenda, int Repetidas,
    int Passadas, int ComErro, int PacientesNovos, string? PrimeiroDia, string? UltimoDia, IReadOnlyList<NomeSemPar> ProfissionaisSemPar,
    IReadOnlyList<NomeSemPar> TiposSemPar, IReadOnlyList<string> ColunasIgnoradas);

public sealed record AgendaImportada(long? ImportacaoId, int Consultas, int Pacientes, int JaNaAgenda, int Passadas);

// ----- a tela
public sealed record OpcaoDaAgenda(long Id, string Nome);
/// <summary>`Situacao`: aguardando (lembretes parados), liberada ou desfeita.</summary>
public sealed record ImportacaoDeAgendaFeita(long Id, string Situacao, string Quando, string Por, string Fonte, int Consultas, int Pacientes,
    string? LiberadaEm, string? LiberadaPor, string? DesfeitaEm, string? DesfeitaPor, int? Apagadas);
public sealed record TelaDeAgenda(string? DddSugerido, int MaxConsultas, IReadOnlyList<OpcaoDaAgenda> Profissionais, IReadOnlyList<OpcaoDaAgenda> Tipos,
    IReadOnlyList<ImportacaoDeAgendaFeita> Importacoes);

// ----- o dono confere e libera
public sealed record ConsultaParaConferir(long Id, string Hora, string Paciente, string Profissional, string? Tipo, bool Encaixe, string? SemLembretePorque);
public sealed record DiaParaConferir(string Data, IReadOnlyList<ConsultaParaConferir> Consultas);
/// <summary>Só as consultas que ainda vão acontecer. `Aviso`: por que, mesmo liberado, nada sairia agora.</summary>
public sealed record AgendaParaConferir(long Id, bool Liberada, int Consultas, int ComLembrete, string? Aviso, IReadOnlyList<DiaParaConferir> Dias);
public sealed record LembretesLiberados(int Consultas, int Lembretes);

public sealed record EfeitoNaAgenda(int Apagar, int Manter, int PacientesQueSaem, IReadOnlyList<string> Motivos);

public interface IServicoAgendaImportada
{
    Task<TelaDeAgenda> TelaAsync(CancellationToken ct);
    Task<ConferenciaDeAgenda> LerAsync(string? texto, byte[]? arquivo, string? nomeDoArquivo, string? dddPadrao, CancellationToken ct);
    Task<ConferenciaDeAgenda> ConferirAsync(PedidoDeAgenda pedido, CancellationToken ct);
    Task<AgendaImportada> ImportarAsync(PedidoDeAgenda pedido, CancellationToken ct);
    Task<AgendaParaConferir> ParaConferirAsync(long id, CancellationToken ct);
    Task<LembretesLiberados> LiberarAsync(long id, CancellationToken ct);
    Task<EfeitoNaAgenda> EfeitoAsync(long id, CancellationToken ct);
    Task<EfeitoNaAgenda> DesfazerAsync(long id, CancellationToken ct);
}
