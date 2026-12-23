using System.Globalization;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Infra.Servicos;

/// <summary>===================== OS DOCUMENTOS LEGAIS =====================
///
/// A SoftIO (operadora) publica termos de uso, política de privacidade, contrato operador/controlador
/// e o registro das operações de tratamento, cada um com versão. O TEXTO é do operador — o código
/// não escreve nenhum. A versão vigente é a última publicada de cada tipo.
///
/// Cada pessoa aceita o que lhe cabe (`TextosLgpd.ExigidosPara`): todos, termos e privacidade; o dono,
/// também o contrato. Enquanto falta aceite da versão vigente, a API recusa tudo que não seja ler e
/// aceitar (o filtro da Api). Sem documento publicado, não há o que aceitar.
/// ======================================================================</summary>
public sealed class ServicoLegal(CareInDbContext db, IContextoClinica contexto, TimeProvider relogio) : IServicoLegal
{
    public async Task<DocumentoLegalDto> PublicarAsync(NovoDocumentoLegal novo, CancellationToken ct)
    {
        var tipo = TextosLgpd.Documento.DoTexto(novo.Tipo?.Trim()) ?? throw new RegraDeNegocioException(
            "Tipo desconhecido. Use termos_uso, politica_privacidade, contrato_operador ou registro_operacoes.");
        var versao = Exigido(novo.Versao, DocumentoLegal.MaxVersao, "A versão");
        var titulo = Exigido(novo.Titulo, DocumentoLegal.MaxTitulo, "O título");
        var conteudo = Exigido(novo.Conteudo, DocumentoLegal.MaxConteudo, "O texto");
        var doc = new DocumentoLegal { Tipo = tipo, Versao = versao, Titulo = titulo, Conteudo = conteudo, PublicadoEm = relogio.GetUtcNow().UtcDateTime };
        db.DocumentosLegais.Add(doc);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new RegraDeNegocioException("Esta versão já foi publicada: publique com outra versão.", conflito: true);
        }
        return Dto(doc);
    }

    public async Task<DocumentoLegalDto> AtualAsync(string tipo, CancellationToken ct)
    {
        var t = TextosLgpd.Documento.DoTexto(tipo?.Trim()) ?? throw new NaoEncontradoException();
        var doc = await Vigentes(db).Where(d => d.Tipo == t).FirstOrDefaultAsync(ct) ?? throw new NaoEncontradoException("Documento ainda não publicado.");
        return Dto(doc);
    }

    /// <summary>Todas as versões publicadas, da mais nova para a mais antiga. Só o operador (sem clínica).</summary>
    public async Task<IReadOnlyList<DocumentoPublicado>> PublicadosAsync(CancellationToken ct)
    {
        var docs = await db.DocumentosLegais.AsNoTracking()
            .Select(d => new { d.Id, d.Tipo, d.Versao, d.Titulo, d.PublicadoEm }).ToListAsync(ct);
        var vigentes = (await Vigentes(db).Select(d => d.Id).ToListAsync(ct)).ToHashSet();
        var aceites = await db.AceitesLegais.IgnoreQueryFilters().GroupBy(a => a.DocumentoId)
            .Select(g => new { g.Key, Total = g.Select(a => a.UsuarioId).Distinct().Count() }).ToDictionaryAsync(x => x.Key, x => x.Total, ct);
        var faltam = new Dictionary<long, int>();
        foreach (var d in docs.Where(d => vigentes.Contains(d.Id)))
        {
            var papeis = Enum.GetValues<PapelUsuario>().Where(p => TextosLgpd.ExigidosPara(p).Contains(d.Tipo)).ToList();
            faltam[d.Id] = await db.Usuarios.IgnoreQueryFilters().CountAsync(u => u.Ativo && u.SenhaHash != null && papeis.Contains(u.Papel)
                && db.Clinicas.Any(c => c.Id == u.ClinicaId && c.Ativa)
                && !db.AceitesLegais.Any(a => a.UsuarioId == u.Id && a.DocumentoId == d.Id), ct);
        }
        return docs.OrderByDescending(d => d.PublicadoEm).ThenByDescending(d => d.Id)
            .Select(d => new DocumentoPublicado(d.Id, TextosLgpd.Documento.Texto(d.Tipo), d.Versao, d.Titulo,
                HorarioDaClinica.ParaLocal(d.PublicadoEm, Clinica.FusoPadrao).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                vigentes.Contains(d.Id), d.Tipo != TipoDocumentoLegal.RegistroDeOperacoes,
                aceites.GetValueOrDefault(d.Id), faltam.GetValueOrDefault(d.Id)))
            .ToList();
    }

    public async Task<DocumentoLegalDto> PublicadoAsync(long id, CancellationToken ct) =>
        Dto(await db.DocumentosLegais.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct)
            ?? throw new NaoEncontradoException("Documento não encontrado."));

    public async Task<PendenciasLegais> PendenciasAsync(CancellationToken ct) =>
        new((await PendentesAsync(db, contexto.UsuarioId, contexto.Papel, ct)).Select(Dto).ToList());

    public async Task AceitarAsync(AceiteDeDocumentos aceite, string? ip, CancellationToken ct)
    {
        var ids = aceite.DocumentoIds?.Distinct().ToList() ?? [];
        if (ids.Count == 0) throw new RegraDeNegocioException("Marque os documentos que você aceita.");
        var pendentes = await PendentesAsync(db, contexto.UsuarioId, contexto.Papel, ct);
        // Só se aceita a versão VIGENTE que cabe à pessoa: id antigo, de outro tipo ou já aceito não passa.
        if (ids.Any(id => pendentes.All(p => p.Id != id)))
            throw new RegraDeNegocioException("Algum documento não está entre os que faltam aceitar. Recarregue a página.", conflito: true);
        var agora = relogio.GetUtcNow().UtcDateTime;
        foreach (var id in ids)
        {
            db.AceitesLegais.Add(new AceiteLegal
            {
                ClinicaId = contexto.ClinicaId, UsuarioId = contexto.UsuarioId, DocumentoId = id, AceitoEm = agora,
                Ip = ip is { Length: > 64 } ? ip[..64] : ip
            });
            var doc = pendentes.First(p => p.Id == id);
            ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.DocumentoLegalAceito,
                $"documento:{TextosLgpd.Documento.Texto(doc.Tipo)}:{doc.Versao}", ip);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AceiteLegalDto>> AceitesDaClinicaAsync(CancellationToken ct)
    {
        var fuso = await db.Clinicas.AsNoTracking().Select(c => c.FusoHorario).FirstAsync(ct);
        var linhas = await (
                from a in db.AceitesLegais
                join u in db.Usuarios on a.UsuarioId equals u.Id
                join d in db.DocumentosLegais on a.DocumentoId equals d.Id
                orderby a.AceitoEm descending, a.Id descending
                select new { u.Nome, u.Papel, d.Tipo, d.Versao, a.AceitoEm })
            .AsNoTracking().Take(500).ToListAsync(ct);
        return linhas.Select(l => new AceiteLegalDto(l.Nome, Papeis.Texto(l.Papel), TextosLgpd.Documento.Texto(l.Tipo), l.Versao,
            HorarioDaClinica.ParaLocal(l.AceitoEm, fuso).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture))).ToList();
    }

    /// <summary>A versão vigente de cada tipo: a última publicada.</summary>
    internal static IQueryable<DocumentoLegal> Vigentes(CareInDbContext db) =>
        db.DocumentosLegais.AsNoTracking()
            .Where(d => !db.DocumentosLegais.Any(o => o.Tipo == d.Tipo && (o.PublicadoEm > d.PublicadoEm || (o.PublicadoEm == d.PublicadoEm && o.Id > d.Id))));

    /// <summary>As versões vigentes que a pessoa ainda não aceitou, entre as que o papel exige.</summary>
    public static async Task<List<DocumentoLegal>> PendentesAsync(CareInDbContext db, long usuarioId, PapelUsuario? papel, CancellationToken ct)
    {
        if (usuarioId == 0 || papel is null) return [];
        var exigidos = TextosLgpd.ExigidosPara(papel.Value);
        return await Vigentes(db)
            .Where(d => exigidos.Contains(d.Tipo) && !db.AceitesLegais.IgnoreQueryFilters().Any(a => a.UsuarioId == usuarioId && a.DocumentoId == d.Id))
            .OrderBy(d => d.Tipo).ToListAsync(ct);
    }

    private static DocumentoLegalDto Dto(DocumentoLegal d) => new(d.Id, TextosLgpd.Documento.Texto(d.Tipo), d.Versao, d.Titulo, d.Conteudo,
        d.PublicadoEm.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    private static string Exigido(string? texto, int max, string campo)
    {
        var t = texto?.Trim() ?? "";
        if (t.Length == 0) throw new RegraDeNegocioException($"{campo} é obrigatório.");
        if (t.Length > max) throw new RegraDeNegocioException($"{campo} passa de {max} caracteres.");
        return t;
    }
}
