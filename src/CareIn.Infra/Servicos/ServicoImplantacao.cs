using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Implantacao;
using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Infra.Servicos;

/// <summary>===================== O MODELO DA CLÍNICA =====================
/// O dono confere o que o tipo de clínica traz: desmarca o que não usa e ajusta as durações.
///
/// ⚠️ Aplicar NUNCA apaga nem renomeia. O que falta é criado; o que a clínica já tem é reconhecido pelo
/// nome (sem diferenciar maiúsculas) e só muda se o dono mexer na linha dele: desmarcar desativa, marcar
/// reativa, e a duração vale para as próximas consultas. O preço não é tocado, e cadastro que o modelo
/// não conhece fica como está.
/// ===================================================================</summary>
public sealed class ServicoImplantacao(CareInDbContext db, IContextoClinica contexto, TimeProvider relogio) : IServicoImplantacao
{
    /// <summary>A escolha de tipo, igual para o operador e para o dono.</summary>
    public static readonly IReadOnlyList<OpcaoDeTipoDeClinica> Opcoes = Enum.GetValues<TipoClinica>()
        .Select(t => new OpcaoDeTipoDeClinica(TextosClinica.Tipo.Texto(t), ModelosDeClinica.Nome(t), ModelosDeClinica.Descricao(t),
            t == TipoClinica.Multiprofissional, ModelosDeClinica.Areas.Contains(t))).ToList();

    public static PreviaDoModelo Previa(string? tipo, IReadOnlyList<string>? areas)
    {
        var (t, a) = ModelosDeClinica.Ler(tipo, areas);
        var m = ModelosDeClinica.Montar(t, a);
        return new PreviaDoModelo(m.Especialidades, m.TiposConsulta);
    }

    public async Task<ConferenciaDoModelo> ConferirModeloAsync(string? tipo, IReadOnlyList<string>? areas, CancellationToken ct)
    {
        var clinica = await db.Clinicas.AsNoTracking().FirstOrDefaultAsync(ct) ?? throw new NaoEncontradoException();
        var tipoSalvo = clinica.Tipo is { } salvo ? TextosClinica.Tipo.Texto(salvo) : null;
        var escolhido = string.IsNullOrWhiteSpace(tipo) ? tipoSalvo : tipo;
        if (escolhido is null)
            return new ConferenciaDoModelo(null, [], null, [], Opcoes, [], [], []);

        var (t, a) = ModelosDeClinica.Ler(escolhido, string.IsNullOrWhiteSpace(tipo) ? clinica.Areas : areas);
        var modelo = ModelosDeClinica.Montar(t, a);
        // O que já foi oferecido e não está na clínica ficou de fora de propósito: volta desmarcado.
        var oferecido = clinica.Tipo is { } ts ? ModelosDeClinica.Montar(ts, AreasDe(clinica)) : new ModeloDeClinica([], []);
        var jaOferecidos = oferecido.TiposConsulta.Select(x => x.Nome).ToHashSet();

        var especialidades = PorChave(await db.Especialidades.AsNoTracking().ToListAsync(ct), e => e.Nome);
        var tipos = PorChave(await db.TiposConsulta.AsNoTracking().ToListAsync(ct), x => x.Nome);

        var linhasEsp = modelo.Especialidades.Select(nome =>
        {
            var e = especialidades.GetValueOrDefault(Chave(nome));
            return new EspecialidadeNaConferencia(e?.Nome ?? nome, Situacao(e?.Ativa), e?.Ativa ?? !oferecido.Especialidades.Contains(nome));
        }).ToList();
        var linhasTipos = modelo.TiposConsulta.Select(m =>
        {
            var x = tipos.GetValueOrDefault(Chave(m.Nome));
            return new TipoConsultaNaConferencia(x?.Nome ?? m.Nome, Situacao(x?.Ativo), x?.Ativo ?? !jaOferecidos.Contains(m.Nome),
                x?.DuracaoMinutos ?? m.DuracaoMinutos, m.DuracaoMinutos);
        }).ToList();

        var doModelo = modelo.Especialidades.Select(Chave).ToHashSet();
        var tiposDoModelo = modelo.TiposConsulta.Select(m => Chave(m.Nome)).ToHashSet();
        var fora = especialidades.Where(p => p.Value.Ativa && !doModelo.Contains(p.Key)).Select(p => p.Value.Nome).Order()
            .Concat(tipos.Where(p => p.Value.Ativo && !tiposDoModelo.Contains(p.Key)).Select(p => p.Value.Nome).Order()).ToList();

        return new ConferenciaDoModelo(tipoSalvo, clinica.Areas, TextosClinica.Tipo.Texto(t), a.Select(TextosClinica.Tipo.Texto).ToList(),
            Opcoes, linhasEsp, linhasTipos, fora);
    }

    public async Task<ModeloAplicado> AplicarModeloAsync(AplicacaoDoModelo pedido, CancellationToken ct)
    {
        var (tipo, areas) = ModelosDeClinica.Ler(pedido.Tipo, pedido.Areas);
        var modelo = ModelosDeClinica.Montar(tipo, areas);
        // A tela pode devolver o nome como a clínica escreveu; a chave é a mesma.
        var escolhasEsp = PorNome(pedido.Especialidades ?? [], x => x.Nome, modelo.Especialidades);
        var escolhasTipos = PorNome(pedido.TiposConsulta ?? [], x => x.Nome, modelo.TiposConsulta.Select(m => m.Nome));
        foreach (var x in escolhasTipos.Values.Where(x => x.Marcada)) ServicoCadastrosClinicos.Duracao(x.DuracaoMinutos);

        int criados = 0, reativados = 0, desativados = 0, duracoes = 0;
        var agora = relogio.GetUtcNow().UtcDateTime;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var clinica = await db.Clinicas.FirstOrDefaultAsync(ct) ?? throw new NaoEncontradoException();
            clinica.Tipo = tipo;
            clinica.Areas = areas.Select(TextosClinica.Tipo.Texto).ToArray();

            var especialidades = PorChave(await db.Especialidades.ToListAsync(ct), e => e.Nome);
            foreach (var nome in modelo.Especialidades)
            {
                if (!escolhasEsp.TryGetValue(Chave(nome), out var escolha)) continue;
                if (!especialidades.TryGetValue(Chave(nome), out var e))
                {
                    if (!escolha.Marcada) continue;
                    db.Especialidades.Add(new Especialidade { Nome = nome, CriadoEm = agora });
                    criados++;
                }
                else if (e.Ativa != escolha.Marcada)
                {
                    e.Ativa = escolha.Marcada;
                    if (escolha.Marcada) reativados++; else desativados++;
                }
            }

            var tipos = PorChave(await db.TiposConsulta.ToListAsync(ct), x => x.Nome);
            foreach (var m in modelo.TiposConsulta)
            {
                if (!escolhasTipos.TryGetValue(Chave(m.Nome), out var escolha)) continue;
                if (!tipos.TryGetValue(Chave(m.Nome), out var x))
                {
                    if (!escolha.Marcada) continue;
                    db.TiposConsulta.Add(new TipoConsulta { Nome = m.Nome, DuracaoMinutos = escolha.DuracaoMinutos, CriadoEm = agora, AtualizadoEm = agora });
                    criados++;
                    continue;
                }
                if (x.Ativo != escolha.Marcada)
                {
                    x.Ativo = escolha.Marcada;
                    x.AtualizadoEm = agora;
                    if (escolha.Marcada) reativados++; else desativados++;
                }
                if (escolha.Marcada && x.DuracaoMinutos != escolha.DuracaoMinutos)
                {
                    x.DuracaoMinutos = escolha.DuracaoMinutos;
                    x.AtualizadoEm = agora;
                    duracoes++;
                }
            }

            ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.ModeloDeClinicaAplicado,
                $"tipo:{TextosClinica.Tipo.Texto(tipo)};criados:{criados};reativados:{reativados};desativados:{desativados};duracoes:{duracoes}");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new RegraDeNegocioException("Outra pessoa mudou os cadastros agora há pouco. Abra o modelo de novo e confira.", conflito: true);
        }
        return new ModeloAplicado(criados, reativados, desativados, duracoes, await ConferirModeloAsync(null, null, ct));
    }

    private static TipoClinica[] AreasDe(Clinica c) => c.Areas.Select(x => TextosClinica.Tipo.DoTexto(x)!.Value).ToArray();

    private static string Situacao(bool? ativo) => ativo switch { null => "nova", true => "ativa", _ => "desativada" };

    /// <summary>A mesma chave do índice único (`nome_chave = lower(nome)`).</summary>
    private static string Chave(string nome) => nome.ToLowerInvariant();

    private static Dictionary<string, T> PorChave<T>(IEnumerable<T> itens, Func<T, string> nome) =>
        itens.GroupBy(x => Chave(nome(x))).ToDictionary(g => g.Key, g => g.First());

    /// <summary>As escolhas da tela por nome. Nome fora do modelo é recusado: a rota aplica o modelo, não é
    /// um atalho para criar qualquer cadastro.</summary>
    private static Dictionary<string, T> PorNome<T>(IReadOnlyList<T> escolhas, Func<T, string?> nome, IEnumerable<string> doModelo)
    {
        var conhecidos = doModelo.Select(Chave).ToHashSet();
        var mapa = new Dictionary<string, T>();
        foreach (var x in escolhas)
        {
            var chave = Chave(nome(x)?.Trim() ?? "");
            if (!conhecidos.Contains(chave)) throw new RegraDeNegocioException("Um dos itens não faz parte deste modelo. Abra o modelo de novo.");
            if (!mapa.TryAdd(chave, x)) throw new RegraDeNegocioException("O mesmo item veio duas vezes. Abra o modelo de novo.");
        }
        return mapa;
    }
}
