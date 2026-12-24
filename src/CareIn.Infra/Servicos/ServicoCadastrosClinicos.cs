using System.Text.RegularExpressions;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Microsoft.Extensions.Logging;

namespace CareIn.Infra.Servicos;

/// <summary>===================== CADASTROS DO NÚCLEO CLÍNICO =====================
///
/// Profissional, especialidade e tipo de consulta. Tudo pela clínica do token (filtro global);
/// id de outra clínica = 404, igual a inexistente. Nada se apaga: sai das opções desativado,
/// porque a agenda e as consultas antigas continuam apontando para ele.
///
/// Nome repetido na clínica (sem diferenciar maiúsculas) é recusado com 409. A conferência prévia dá
/// a frase; o índice único `nome_chave` segura a corrida.
/// ======================================================================</summary>
public sealed partial class ServicoCadastrosClinicos(CareInDbContext db, IContextoClinica contexto, TimeProvider relogio,
    IServicoPlanos planos, ILogger<ServicoCadastrosClinicos> log)
    : IServicoCadastrosClinicos
{
    /// <summary>Cores da agenda, distintas entre si e legíveis com texto branco. O profissional novo
    /// sem cor recebe a próxima, em rodízio.</summary>
    public static readonly string[] Paleta =
        ["#2563eb", "#059669", "#d97706", "#7c3aed", "#db2777", "#0891b2", "#65a30d", "#dc2626"];

    // ==================================================================== especialidades
    public async Task<IReadOnlyList<EspecialidadeDto>> EspecialidadesAsync(bool incluirInativas, CancellationToken ct) =>
        await db.Especialidades.AsNoTracking()
            .Where(e => incluirInativas || e.Ativa)
            .OrderBy(e => e.Nome)
            .Select(e => new EspecialidadeDto(e.Id, e.Nome, e.Ativa))
            .ToListAsync(ct);

    public async Task<EspecialidadeDto> CriarEspecialidadeAsync(NovaEspecialidade nova, CancellationToken ct)
    {
        var nome = Texto(nova.Nome, 80, "nome da especialidade");
        await NomeLivreAsync(db.Especialidades, nome, null, "Já existe uma especialidade com esse nome.", ct);

        var e = new Especialidade { Nome = nome, CriadoEm = Agora() };
        db.Especialidades.Add(e);
        await SalvarAsync(AcoesTrilha.EspecialidadeCriada, () => $"especialidade:{e.Id}", "Já existe uma especialidade com esse nome.", ct);
        return new EspecialidadeDto(e.Id, e.Nome, e.Ativa);
    }

    public async Task<EspecialidadeDto> AlterarEspecialidadeAsync(long id, AlteracaoEspecialidade a, CancellationToken ct)
    {
        var e = await db.Especialidades.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        var nome = Texto(a.Nome, 80, "nome da especialidade");
        await NomeLivreAsync(db.Especialidades, nome, id, "Já existe uma especialidade com esse nome.", ct);
        e.Nome = nome;
        e.Ativa = a.Ativa;
        await SalvarAsync(AcoesTrilha.EspecialidadeAlterada, () => $"especialidade:{e.Id}", "Já existe uma especialidade com esse nome.", ct);
        return new EspecialidadeDto(e.Id, e.Nome, e.Ativa);
    }

    // ==================================================================== profissionais
    public async Task<IReadOnlyList<ProfissionalDto>> ProfissionaisAsync(bool incluirInativos, CancellationToken ct)
    {
        var lista = await db.Profissionais.AsNoTracking()
            .Where(p => incluirInativos || p.Ativo)
            .OrderBy(p => p.Nome)
            .ToListAsync(ct);
        return await DtosAsync(lista, ct);
    }

    public async Task<ProfissionalDto> ProfissionalAsync(long id, CancellationToken ct)
    {
        var p = await db.Profissionais.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NaoEncontradoException();
        return (await DtosAsync([p], ct))[0];
    }

    public async Task<ProfissionalDto> CriarProfissionalAsync(NovoProfissional n, CancellationToken ct)
    {
        var nome = Validacao.Nome(n.Nome, "nome do profissional");
        await NomeLivreAsync(db.Profissionais, nome, null, "Já existe um profissional com esse nome.", ct);

        var cor = n.Cor is null ? await ProximaCorAsync(ct) : Cor(n.Cor);
        var p = new Profissional
        {
            Nome = nome,
            Registro = Opcional(n.Registro, 40, "registro"),
            DuracaoPadraoMinutos = Duracao(n.DuracaoPadraoMinutos ?? 30),
            Cor = cor,
            Sala = Opcional(n.Sala, Profissional.SalaMaxima, "nome da sala"),
            UsuarioId = await UsuarioLivreAsync(n.UsuarioId, null, ct),
            CriadoEm = Agora(),
            AtualizadoEm = Agora()
        };
        foreach (var eid in await EspecialidadesValidasAsync(n.EspecialidadeIds, [], ct))
            p.Especialidades.Add(new ProfissionalEspecialidade { EspecialidadeId = eid });

        db.Profissionais.Add(p);
        await SalvarAsync(AcoesTrilha.ProfissionalCriado, () => $"profissional:{p.Id}", "Já existe um profissional com esse nome.", ct,
            c => VagaNoPlanoAsync(null, c));
        await AjustarMensalidadeAsync(ct);
        return await ProfissionalAsync(p.Id, ct);
    }

    public async Task<ProfissionalDto> AlterarProfissionalAsync(long id, AlteracaoProfissional a, CancellationToken ct)
    {
        var p = await db.Profissionais.Include(x => x.Especialidades).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NaoEncontradoException();
        var nome = Validacao.Nome(a.Nome, "nome do profissional");
        await NomeLivreAsync(db.Profissionais, nome, id, "Já existe um profissional com esse nome.", ct);

        p.Nome = nome;
        p.Registro = Opcional(a.Registro, 40, "registro");
        p.DuracaoPadraoMinutos = Duracao(a.DuracaoPadraoMinutos);
        p.Cor = Cor(a.Cor);
        p.Sala = Opcional(a.Sala, Profissional.SalaMaxima, "nome da sala");
        p.UsuarioId = await UsuarioLivreAsync(a.UsuarioId, id, ct);
        var reativando = a.Ativo && !p.Ativo;
        var mudouAtivo = a.Ativo != p.Ativo;
        p.Ativo = a.Ativo;
        p.AtualizadoEm = Agora();

        // Especialidade já ligada continua valendo mesmo se o catálogo a desativou depois.
        var atuais = p.Especialidades.Select(x => x.EspecialidadeId).ToHashSet();
        var novas = (await EspecialidadesValidasAsync(a.EspecialidadeIds, atuais.ToList(), ct)).ToHashSet();
        var saindo = atuais.Where(e => !novas.Contains(e)).ToList();
        if (saindo.Count > 0)
        {
            // A grade pode ter turno ligado a esta especialidade: explica antes de o banco recusar.
            var usadas = await db.GradeTurnos.AsNoTracking()
                .Where(g => g.ProfissionalId == id && g.EspecialidadeId != null && saindo.Contains(g.EspecialidadeId.Value))
                .Join(db.Especialidades, g => g.EspecialidadeId, e => e.Id, (g, e) => e.Nome).Distinct().ToListAsync(ct);
            if (usadas.Count > 0)
                throw new RegraDeNegocioException($"{string.Join(", ", usadas)} {(usadas.Count == 1 ? "está" : "estão")} em turnos da grade deste profissional. " +
                    "Na tela Grade, troque esses turnos para \"Todas\" ou outra especialidade e tire a especialidade depois.");
        }
        p.Especialidades.RemoveAll(x => !novas.Contains(x.EspecialidadeId));
        foreach (var eid in novas.Where(e => !atuais.Contains(e)))
            p.Especialidades.Add(new ProfissionalEspecialidade { EspecialidadeId = eid });

        await SalvarAsync(AcoesTrilha.ProfissionalAlterado, () => $"profissional:{p.Id}", "Já existe um profissional com esse nome.", ct,
            reativando ? c => VagaNoPlanoAsync(p.Id, c) : null);
        if (mudouAtivo) await AjustarMensalidadeAsync(ct);
        return await ProfissionalAsync(p.Id, ct);
    }

    /// <summary>As durações que o formulário oferece em botões (outro valor já gravado continua valendo).</summary>
    public static readonly int[] DuracoesComuns = [15, 20, 30, 40, 60];
    public static readonly string[] MotivosDesativacao = ["saiu", "afastado", "outro"];

    public async Task<OpcoesProfissionalDto> OpcoesProfissionalAsync(CancellationToken ct)
    {
        var salas = await db.Profissionais.AsNoTracking().Where(p => p.Sala != null).Select(p => p.Sala!)
            .Union(db.GradeTurnos.AsNoTracking().Where(g => g.Sala != null).Select(g => g.Sala!))
            .ToListAsync(ct);
        // "sala 2" e "Sala 2" são a mesma sala: fica a grafia com maiúscula (a ordem do banco varia).
        var unicas = salas.GroupBy(x => x.Trim().ToLowerInvariant()).Select(g => g.Select(x => x.Trim()).Min(StringComparer.Ordinal)!)
            .OrderBy(x => x, StringComparer.Create(new System.Globalization.CultureInfo("pt-BR"), System.Globalization.CompareOptions.IgnoreCase))
            .ToList();
        return new OpcoesProfissionalDto(Paleta, DuracoesComuns, unicas);
    }

    public async Task<ProfissionalDesativadoDto> DesativarProfissionalAsync(long id, DesativacaoProfissional pedido, CancellationToken ct)
    {
        var motivo = pedido.Motivo?.Trim().ToLowerInvariant();
        if (motivo is null || !MotivosDesativacao.Contains(motivo))
            throw new RegraDeNegocioException("Escolha o motivo: saiu da clínica, férias ou afastamento, ou outro.");
        var p = await db.Profissionais.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        if (p.Ativo)
        {
            p.Ativo = false;
            p.AtualizadoEm = Agora();
            await SalvarAsync(AcoesTrilha.ProfissionalAlterado, () => $"profissional:{p.Id} desativado:{motivo}", "Já existe um profissional com esse nome.", ct);
            await AjustarMensalidadeAsync(ct);
        }
        var agora = Agora();
        var marcadas = await db.Consultas.AsNoTracking().CountAsync(c => c.ProfissionalId == id && c.Inicio > agora
            && (c.Estado == EstadoConsulta.Agendada || c.Estado == EstadoConsulta.Confirmada || c.Estado == EstadoConsulta.Solicitada), ct);
        return new ProfissionalDesativadoDto(await ProfissionalAsync(id, ct), marcadas);
    }

    /// <summary>Profissional adicional muda o valor da mensalidade. O profissional JÁ foi salvo: se o
    /// gateway falhar agora, fica no log e o valor se ajusta na próxima mudança (a cobrança não trava o cadastro).</summary>
    private async Task AjustarMensalidadeAsync(CancellationToken ct)
    {
        try { await planos.AjustarValorAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Não foi possível ajustar a mensalidade da clínica {ClinicaId} no gateway.", contexto.ClinicaId);
        }
    }

    /// <summary>O plano limita os profissionais ATIVOS (R$ 149 até 2, R$ 249 até 5). Conferido dentro da
    /// transação, com trava por clínica, para dois cadastros simultâneos não passarem do limite.
    /// Desativar sempre pode; quem já estava ativo quando o plano mudou continua ativo.</summary>
    private async Task VagaNoPlanoAsync(long? alem, CancellationToken ct)
    {
        var limite = await LeituraDoPlano.LimiteProfissionaisAsync(db, contexto.ClinicaId, ct);
        if (limite is null) return;
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(7301, {(int)contexto.ClinicaId})", ct);
        var ativos = await db.Profissionais.AsNoTracking().CountAsync(x => x.Ativo && x.Id != (alem ?? 0), ct);
        if (ativos >= limite)
            throw new RegraDeNegocioException(LimiteDeProfissionais(limite.Value), conflito: true);
    }

    public static string LimiteDeProfissionais(int limite) =>
        $"O plano da clínica vai até {limite} profissionais ativos. Desative um profissional ou mude de plano no menu Plano.";

    // ==================================================================== tipos de consulta
    public async Task<IReadOnlyList<TipoConsultaDto>> TiposConsultaAsync(bool incluirInativos, CancellationToken ct) =>
        await db.TiposConsulta.AsNoTracking()
            .Where(t => incluirInativos || t.Ativo)
            .OrderBy(t => t.Nome)
            .Select(t => new TipoConsultaDto(t.Id, t.Nome, t.DuracaoMinutos, t.PrecoReferencia, t.Ativo))
            .ToListAsync(ct);

    public async Task<TipoConsultaDto> CriarTipoConsultaAsync(NovoTipoConsulta n, CancellationToken ct)
    {
        var nome = Texto(n.Nome, 80, "nome do tipo de consulta");
        await NomeLivreAsync(db.TiposConsulta, nome, null, "Já existe um tipo de consulta com esse nome.", ct);
        var t = new TipoConsulta
        {
            Nome = nome, DuracaoMinutos = Duracao(n.DuracaoMinutos), PrecoReferencia = Preco(n.PrecoReferencia),
            CriadoEm = Agora(), AtualizadoEm = Agora()
        };
        db.TiposConsulta.Add(t);
        await SalvarAsync(AcoesTrilha.TipoConsultaCriado, () => $"tipo_consulta:{t.Id}", "Já existe um tipo de consulta com esse nome.", ct);
        return new TipoConsultaDto(t.Id, t.Nome, t.DuracaoMinutos, t.PrecoReferencia, t.Ativo);
    }

    public async Task<TipoConsultaDto> AlterarTipoConsultaAsync(long id, AlteracaoTipoConsulta a, CancellationToken ct)
    {
        var t = await db.TiposConsulta.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        var nome = Texto(a.Nome, 80, "nome do tipo de consulta");
        await NomeLivreAsync(db.TiposConsulta, nome, id, "Já existe um tipo de consulta com esse nome.", ct);
        t.Nome = nome;
        t.DuracaoMinutos = Duracao(a.DuracaoMinutos);
        t.PrecoReferencia = Preco(a.PrecoReferencia);
        t.Ativo = a.Ativo;
        t.AtualizadoEm = Agora();
        await SalvarAsync(AcoesTrilha.TipoConsultaAlterado, () => $"tipo_consulta:{t.Id}", "Já existe um tipo de consulta com esse nome.", ct);
        return new TipoConsultaDto(t.Id, t.Nome, t.DuracaoMinutos, t.PrecoReferencia, t.Ativo);
    }

    // ==================================================================== apoio
    private async Task<IReadOnlyList<ProfissionalDto>> DtosAsync(IReadOnlyList<Profissional> lista, CancellationToken ct)
    {
        var ids = lista.Select(p => p.Id).ToList();
        var especialidades = await db.ProfissionaisEspecialidades.AsNoTracking()
            .Where(pe => ids.Contains(pe.ProfissionalId))
            .Join(db.Especialidades, pe => pe.EspecialidadeId, e => e.Id,
                (pe, e) => new { pe.ProfissionalId, e.Id, e.Nome })
            .ToListAsync(ct);
        var usuarioIds = lista.Where(p => p.UsuarioId != null).Select(p => p.UsuarioId!.Value).ToList();
        var usuarios = await db.Usuarios.AsNoTracking().Where(u => usuarioIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Nome, ct);

        return lista.Select(p => new ProfissionalDto(p.Id, p.Nome, p.Registro, p.DuracaoPadraoMinutos, p.Cor, p.Ativo,
                p.UsuarioId, p.UsuarioId is { } u && usuarios.TryGetValue(u, out var nome) ? nome : null,
                especialidades.Where(e => e.ProfissionalId == p.Id).OrderBy(e => e.Nome)
                    .Select(e => new EspecialidadeDoProfissional(e.Id, e.Nome)).ToList(), p.Sala))
            .ToList();
    }

    /// <summary>A pessoa ligada é da equipe desta clínica (o filtro garante; de outra = 404) e ainda
    /// não é outro profissional.</summary>
    private async Task<long?> UsuarioLivreAsync(long? usuarioId, long? profissionalId, CancellationToken ct)
    {
        if (usuarioId is null) return null;
        if (!await db.Usuarios.AsNoTracking().AnyAsync(u => u.Id == usuarioId, ct))
            throw new NaoEncontradoException("Pessoa da equipe não encontrada.");
        if (await db.Profissionais.AsNoTracking().AnyAsync(p => p.UsuarioId == usuarioId && p.Id != profissionalId, ct))
            throw new RegraDeNegocioException("Essa pessoa da equipe já está ligada a outro profissional.", conflito: true);
        return usuarioId;
    }

    /// <summary>Só especialidades desta clínica e ativas — ou as que o profissional já tinha.</summary>
    private async Task<IReadOnlyList<long>> EspecialidadesValidasAsync(
        IReadOnlyList<long>? pedidas, List<long> jaLigadas, CancellationToken ct)
    {
        var ids = (pedidas ?? []).Distinct().ToList();
        if (ids.Count == 0) return [];
        var validas = await db.Especialidades.AsNoTracking()
            .Where(e => ids.Contains(e.Id) && (e.Ativa || jaLigadas.Contains(e.Id)))
            .Select(e => e.Id).ToListAsync(ct);
        if (validas.Count != ids.Count)
            throw new RegraDeNegocioException("Especialidade desconhecida ou desativada.");
        return validas;
    }

    private async Task<string> ProximaCorAsync(CancellationToken ct)
    {
        var total = await db.Profissionais.AsNoTracking().CountAsync(ct);
        return Paleta[total % Paleta.Length];
    }

    private static async Task NomeLivreAsync<T>(IQueryable<T> conjunto, string nome, long? excetoId, string erro, CancellationToken ct)
        where T : class
    {
        var chave = nome.ToLowerInvariant();
        var existe = await conjunto.AsNoTracking()
            .AnyAsync(x => EF.Property<string>(x, "NomeChave") == chave && EF.Property<long>(x, "Id") != (excetoId ?? 0), ct);
        if (existe) throw new RegraDeNegocioException(erro, conflito: true);
    }

    private async Task SalvarAsync(string acao, Func<string> alvo, string erroNomeRepetido, CancellationToken ct,
        Func<CancellationToken, Task>? conferir = null)
    {
        try
        {
            // Primeiro grava para ter o id; a trilha vai na mesma transação do segundo SaveChanges.
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (conferir is not null) await conferir(ct);
            await db.SaveChangesAsync(ct);
            ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, acao, alvo());
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
                                          && pg.ConstraintName?.EndsWith("_nome") == true)
        {
            throw new RegraDeNegocioException(erroNomeRepetido, conflito: true);
        }
    }

    private DateTime Agora() => relogio.GetUtcNow().UtcDateTime;

    private static string Texto(string? valor, int max, string campo)
    {
        var limpo = valor?.Trim();
        if (string.IsNullOrEmpty(limpo)) throw new RegraDeNegocioException($"Informe o {campo}.");
        if (limpo.Length > max) throw new RegraDeNegocioException($"O {campo} passa de {max} caracteres.");
        return limpo;
    }

    private static string? Opcional(string? valor, int max, string campo)
    {
        var limpo = valor?.Trim();
        if (string.IsNullOrEmpty(limpo)) return null;
        if (limpo.Length > max) throw new RegraDeNegocioException($"O {campo} passa de {max} caracteres.");
        return limpo;
    }

    internal static int Duracao(int minutos)
    {
        if (minutos < Profissional.DuracaoMinima || minutos > Profissional.DuracaoMaxima || minutos % 5 != 0)
            throw new RegraDeNegocioException(
                $"A duração vai de {Profissional.DuracaoMinima} a {Profissional.DuracaoMaxima} minutos, de 5 em 5.");
        return minutos;
    }

    private static decimal? Preco(decimal? preco)
    {
        if (preco is null) return null;
        if (preco < 0 || preco > 99_999_999.99m) throw new RegraDeNegocioException("Preço de referência inválido.");
        if (decimal.Round(preco.Value, 2) != preco) throw new RegraDeNegocioException("O preço tem no máximo dois decimais.");
        return preco;
    }

    private static string Cor(string? cor)
    {
        var limpa = cor?.Trim().ToLowerInvariant() ?? "";
        if (!RegexCor().IsMatch(limpa)) throw new RegraDeNegocioException("Cor inválida. Use o formato #rrggbb.");
        return limpa;
    }

    [GeneratedRegex("^#[0-9a-f]{6}$")]
    private static partial Regex RegexCor();
}
