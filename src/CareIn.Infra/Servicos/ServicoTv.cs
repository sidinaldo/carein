using System.Globalization;
using System.Security.Cryptography;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>Cria, lista e revoga os painéis de TV. No banco, o hash (entrada) e o token cifrado (mostrar de novo).</summary>
public sealed class ServicoPaineisTv(CareInDbContext db, IContextoClinica contexto, LeitorDeAgenda leitor, TimeProvider relogio,
    IAvisosAoVivo avisos, CifraSegredos cifra)
    : IServicoPaineisTv
{
    public async Task<IReadOnlyList<PainelTvDto>> ListarAsync(CancellationToken ct)
    {
        var fuso = await leitor.FusoAsync(ct);
        var paineis = await db.PaineisTv.AsNoTracking().OrderBy(p => p.RevogadoEm != null).ThenByDescending(p => p.CriadoEm).ToListAsync(ct);
        return paineis.Select(p => Dto(p, fuso)).ToList();
    }

    public async Task<PainelTvCriado> CriarAsync(NovoPainelTv novo, CancellationToken ct)
    {
        var nome = novo.Nome?.Trim() ?? "";
        if (nome.Length == 0) throw new RegraDeNegocioException("Dê um nome ao painel (ex.: TV da recepção).");
        if (nome.Length > PainelTv.MaxNome) throw new RegraDeNegocioException($"O nome passa de {PainelTv.MaxNome} caracteres.");
        if (await db.PaineisTv.CountAsync(p => p.RevogadoEm == null, ct) >= PainelTv.MaxAtivosPorClinica)
            throw new RegraDeNegocioException($"No máximo {PainelTv.MaxAtivosPorClinica} painéis ligados. Revogue um antes.", conflito: true);

        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        var agora = relogio.GetUtcNow().UtcDateTime;
        var painel = new PainelTv
        {
            ClinicaId = contexto.ClinicaId, Nome = nome, TokenHash = ServicoRespostas.Hash(token),
            TokenCifrado = cifra.Cifrar(token, FinalidadeSegredo.TokenTv), CriadoEm = agora, CriadoPor = contexto.UsuarioId
        };
        db.PaineisTv.Add(painel);
        await db.SaveChangesAsync(ct);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.PainelTvCriado, $"painel_tv:{painel.Id}");
        await db.SaveChangesAsync(ct);
        return new PainelTvCriado(Dto(painel, await leitor.FusoAsync(ct)), token);
    }

    public async Task<IReadOnlyList<LinkTvDto>> LinksAsync(CancellationToken ct)
    {
        var paineis = await db.PaineisTv.AsNoTracking().Where(p => p.RevogadoEm == null).OrderBy(p => p.Nome).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.Nome, p.TokenCifrado }).ToListAsync(ct);
        return paineis.Select(p => new LinkTvDto(p.Id, p.Nome, Decifrar(p.TokenCifrado))).ToList();
    }

    /// <summary>Chave de cifra trocada não derruba a lista: o painel só fica sem endereço para mostrar (a TV entra pelo hash).</summary>
    private string? Decifrar(string? cifrado)
    {
        if (cifrado is null) return null;
        try { return cifra.Decifrar(cifrado, FinalidadeSegredo.TokenTv); }
        catch (CryptographicException) { return null; }
    }

    public async Task RevogarAsync(long id, CancellationToken ct)
    {
        var painel = await db.PaineisTv.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new NaoEncontradoException();
        if (painel.RevogadoEm is not null) return;
        painel.RevogadoEm = relogio.GetUtcNow().UtcDateTime;
        painel.TokenCifrado = null;
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.PainelTvRevogado, $"painel_tv:{painel.Id}");
        await db.SaveChangesAsync(ct);
        // A TV ligada a ele para de receber avisos na hora (sai do grupo).
        await avisos.PainelTvRevogadoAsync(contexto.ClinicaId, painel.Id);
    }

    private static PainelTvDto Dto(PainelTv p, string fuso) => new(p.Id, p.Nome, Curta(p.CriadoEm, fuso),
        p.UltimoAcessoEm is { } u ? Curta(u, fuso) : null, p.RevogadoEm is null, p.RevogadoEm is { } r ? Curta(r, fuso) : null);

    private static string Curta(DateTime utc, string fuso) =>
        HorarioDaClinica.ParaLocal(utc, fuso).ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>===================== A TELA DA TV =====================
///
/// Sem login: o token do painel diz a clínica. Token desconhecido, revogado ou de clínica inativa →
/// nulo, que a rota responde com o MESMO 404, e a TV não mostra nada. Não é exceção: toda TV aberta
/// passa por aqui ao ser desligada, e o depurador pararia nela a cada vez.
/// Mostra as chamadas de HOJE (em atendimento ou já atendidas),
/// a mais recente em destaque, com primeiro nome + inicial do sobrenome e o profissional. Nada mais.
/// ======================================================================</summary>
public sealed class ServicoTv(CareInDbContext db, ContextoDeFundo fundo, IContextoClinica contexto, TimeProvider relogio,
    LeitorDeAgenda leitor, CifraSegredos cifra) : IServicoTv
{
    public const int MaxAnteriores = 5;

    public async Task<PainelTvLigado?> PainelDoTokenAsync(string? token, CancellationToken ct)
    {
        var hash = Hash(token);
        if (hash.Length == 0) return null;
        return await (
                from p in db.PaineisTv.IgnoreQueryFilters()
                join c in db.Clinicas.IgnoreQueryFilters() on p.ClinicaId equals c.Id
                where p.TokenHash == hash && p.RevogadoEm == null && c.Ativa
                select new PainelTvLigado(p.ClinicaId, p.Id))
            .AsNoTracking().FirstOrDefaultAsync(ct);
    }

    private static string Hash(string? token) =>
        string.IsNullOrWhiteSpace(token) || token.Length > 100 ? "" : ServicoRespostas.Hash(token.Trim());

    public async Task<TelaTvDto?> ChamadasAsync(string? token, CancellationToken ct)
    {
        var hash = Hash(token);
        var achado = await (
                from p in db.PaineisTv.IgnoreQueryFilters()
                join c in db.Clinicas.IgnoreQueryFilters() on p.ClinicaId equals c.Id
                where p.TokenHash == hash && p.RevogadoEm == null && c.Ativa
                select new { Painel = p, c.Nome, c.FusoHorario })
            .FirstOrDefaultAsync(ct);
        if (achado is null) return null;
        fundo.Assumir(achado.Painel.ClinicaId);
        if (contexto.ClinicaId != achado.Painel.ClinicaId)
            throw new InvalidOperationException("TV com contexto de outra clínica: a rota não descartou o usuário.");

        var agora = relogio.GetUtcNow().UtcDateTime;
        // Último acesso sem uma escrita por leitura: no máximo uma por minuto.
        if (achado.Painel.UltimoAcessoEm is null || agora - achado.Painel.UltimoAcessoEm > TimeSpan.FromMinutes(1))
            await db.PaineisTv.Where(p => p.Id == achado.Painel.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.UltimoAcessoEm, agora), ct);

        // Painel de antes de o token ser guardado: a TV acabou de provar o token, então guarda agora.
        if (achado.Painel.TokenCifrado is null)
        {
            var cifrado = cifra.Cifrar(token!.Trim(), FinalidadeSegredo.TokenTv);
            await db.PaineisTv.Where(p => p.Id == achado.Painel.Id && p.RevogadoEm == null)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.TokenCifrado, cifrado), ct);
        }

        var fuso = achado.FusoHorario;
        var hoje = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(agora, fuso));
        var iniUtc = HorarioDaClinica.ParaUtc(hoje.ToDateTime(TimeOnly.MinValue), fuso);
        var chamadas = await (
                from c in db.Consultas
                join pac in db.Pacientes on c.PacienteId equals pac.Id
                join prof in db.Profissionais on c.ProfissionalId equals prof.Id
                where c.ChamadoEm != null && c.ChamadoEm >= iniUtc
                      && (c.Estado == EstadoConsulta.EmAtendimento || c.Estado == EstadoConsulta.Atendida)
                orderby c.ChamadoEm descending
                select new { c.Id, c.ProfissionalId, c.Inicio, ChamadoEm = c.ChamadoEm!.Value, Paciente = pac.Nome, Profissional = prof.Nome })
            .AsNoTracking().Take(MaxAnteriores + 1).ToListAsync(ct);

        var salas = await leitor.SalasAsync(chamadas.Select(x => (x.Id, x.ProfissionalId, HorarioDaClinica.ParaLocal(x.Inicio, fuso))).ToList(), ct);
        var lista = chamadas.Select(x => new ChamadaTv(x.ChamadoEm.Ticks.ToString(CultureInfo.InvariantCulture), NomeCurto(x.Paciente),
            x.Profissional, HorarioDaClinica.ParaLocal(x.ChamadoEm, fuso).ToString("HH:mm", CultureInfo.InvariantCulture),
            salas.GetValueOrDefault(x.Id))).ToList();
        return new TelaTvDto(achado.Nome, HorarioDaClinica.ParaLocal(agora, fuso).ToString("HH:mm", CultureInfo.InvariantCulture),
            lista.FirstOrDefault(), lista.Skip(1).ToList());
    }

    /// <summary>"Maria das Graças Souza" → "Maria S."; "Maria" → "Maria". Nunca o nome completo.</summary>
    public static string NomeCurto(string nome)
    {
        var partes = nome.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (partes.Length == 0) return "";
        return partes.Length == 1 ? partes[0] : $"{partes[0]} {char.ToUpperInvariant(partes[^1][0])}.";
    }
}
