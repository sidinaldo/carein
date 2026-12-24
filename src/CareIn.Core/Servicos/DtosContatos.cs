namespace CareIn.Core.Servicos;

// ===================== IMPORTAR CONTATOS (IMPLANTAÇÃO, ETAPA 3) =====================

/// <summary>Uma linha como a pessoa escreveu. `Lembrete`: sim, nao ou vazio. `Incluir` falso = está na tela,
/// mas não entra nesta importação (o contato pessoal no meio da agenda).</summary>
public sealed record LinhaContato(string? Nome, string? Telefone = null, string? DataNascimento = null, string? Cpf = null,
    string? Email = null, string? Lembrete = null, bool Incluir = true);

/// <summary>A lista e o que a clínica declara sobre ela. Para conferir, só as linhas são obrigatórias.</summary>
public sealed record PedidoDeContatos(IReadOnlyList<LinhaContato>? Linhas, string? DddPadrao = null, string? Origem = null,
    string? OrigemDetalhe = null, string? Regra = null, bool Confirmo = false, string? Fonte = null);

/// <summary>`Situacao`: novo, ja_cadastrado (fica como está), repetido (igual a uma linha de cima) ou com_erro.
/// `Telefone` é o que vai para o cadastro, formatado. `RecebeLembrete` nulo = falta escolher a regra; falso vem
/// com o motivo.</summary>
public sealed record ContatoConferido(int Numero, LinhaContato Linha, string Situacao, string? Telefone,
    IReadOnlyDictionary<string, string> Erros, IReadOnlyList<string> Avisos, bool? RecebeLembrete, string? SemLembretePorque);

/// <summary>As contagens são só das linhas incluídas.</summary>
public sealed record ConferenciaDeContatos(IReadOnlyList<ContatoConferido> Linhas, int Novos, int JaCadastrados, int Repetidos, int ComErro,
    int Recebem, int NaoRecebem, IReadOnlyList<string> ColunasIgnoradas);

public sealed record ContatosImportados(long? ImportacaoId, int Criados, int JaCadastrados, int Repetidos, int Recebem);

// ----- a tela
public sealed record OpcaoDeOrigem(string Codigo, string Nome, bool AceitaTodos);
public sealed record ImportacaoFeita(long Id, string Quando, string Por, string Origem, string Fonte, string Regra, int Criados,
    string? DesfeitaEm, string? DesfeitaPor, int? Apagados);
/// <summary>`DddSugerido` vem do telefone da clínica ou, sem ele, dos pacientes: a pessoa vê e pode trocar.</summary>
public sealed record TelaDeContatos(string? DddSugerido, int MaxContatos, IReadOnlyList<OpcaoDeOrigem> Origens, IReadOnlyList<ImportacaoFeita> Importacoes);

/// <summary>O que acontece ao desfazer: quantos saem, quantos ficam e por quê.</summary>
public sealed record EfeitoDeDesfazer(int Apagar, int Manter, IReadOnlyList<string> Motivos);

public interface IServicoContatos
{
    Task<TelaDeContatos> TelaAsync(CancellationToken ct);
    Task<ConferenciaDeContatos> LerAsync(string? texto, byte[]? arquivo, string? nomeDoArquivo, string? dddPadrao, CancellationToken ct);
    Task<ConferenciaDeContatos> ConferirAsync(PedidoDeContatos pedido, CancellationToken ct);
    Task<ContatosImportados> ImportarAsync(PedidoDeContatos pedido, CancellationToken ct);
    Task<EfeitoDeDesfazer> EfeitoAsync(long id, CancellationToken ct);
    Task<EfeitoDeDesfazer> DesfazerAsync(long id, CancellationToken ct);
}
