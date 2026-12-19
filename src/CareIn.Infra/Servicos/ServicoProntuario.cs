using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>O armazenamento PRIVADO dos documentos do prontuário: o desenho das mídias (nome sorteado,
/// sem extensão, chave conferida na forma e na clínica antes de virar caminho), noutra pasta, e o conteúdo
/// já chega CIFRADO. Sem retenção curta: entra inteiro no backup. A chave é sorteada ANTES de gravar
/// porque ela entra no dado associado da cifra do arquivo.</summary>
public sealed class ArmazenamentoProntuario(OpcoesProntuario opcoes)
{
    private static readonly System.Text.RegularExpressions.Regex Forma = new(@"^(\d{1,19})/\d{4}/\d{2}/[0-9a-f]{32}$");
    private string Raiz => Path.GetFullPath(opcoes.Pasta);

    public static string NovaChave(long clinicaId, DateTime quando) =>
        $"{clinicaId}/{quando:yyyy}/{quando:MM}/{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}";

    public async Task GravarAsync(long clinicaId, string chave, byte[] cifrado, CancellationToken ct)
    {
        var caminho = Caminho(clinicaId, chave) ?? throw new InvalidOperationException("Chave de arquivo inválida.");
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        var temporario = caminho + ".parcial";
        await File.WriteAllBytesAsync(temporario, cifrado, ct);
        File.Move(temporario, caminho);
    }

    public Stream? Abrir(long clinicaId, string chave)
    {
        var caminho = Caminho(clinicaId, chave);
        return caminho is null || !File.Exists(caminho) ? null : new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
    }

    private string? Caminho(long clinicaId, string chave)
    {
        var m = Forma.Match(chave);
        if (!m.Success || m.Groups[1].Value != clinicaId.ToString(CultureInfo.InvariantCulture)) return null;
        var raiz = Raiz;
        var caminho = Path.GetFullPath(Path.Combine(raiz, chave));
        return caminho.StartsWith(raiz + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? caminho : null;
    }
}

/// <summary>===================== O PRONTUÁRIO SIMPLES (FASE 4, BLOCO 3) =====================
///
/// Decisões do Muse (bloco 3):
///   • só quem é PROFISSIONAL ATIVO da clínica (médico ou dono ligado a um profissional) lê e
///     escreve; a recepção nunca, nem por exceção; todo profissional lê qualquer paciente da clínica,
///     e TODA leitura (abrir, baixar, exportar) vai à trilha;
///   • conteúdo cifrado com a chave da clínica, amarrado a clínica, paciente e registro;
///   • rascunho só do autor; assinar sela o texto exato (hash) e o banco recusa mudar depois;
///     correção = adendo, que nasce assinado;
///   • anamnese por modelo, com CÓPIA dos campos no registro;
///   • documentos PDF/JPG/PNG pelo conteúdo, até 16 MB, cifrados; download autenticado;
///   • nada se apaga (só o rascunho nunca assinado); exportação em ZIP.
/// ==========================================================================================</summary>
public sealed class ServicoProntuario(
    CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, ChavesDoProntuario chaves,
    ArmazenamentoProntuario arquivos, OpcoesProntuario opcoes) : IServicoProntuario
{
    public const string SoProfissional =
        "Só quem está cadastrado como profissional ativo da clínica abre o prontuário.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    /// <summary>Em microssegundos, a precisão do Postgres: o horário que entra no selo é o mesmo que volta do banco.</summary>
    private DateTime Agora { get { var t = relogio.GetUtcNow().UtcDateTime; return new DateTime(t.Ticks - t.Ticks % 10, DateTimeKind.Utc); } }

    // ==================================================================== quem pode
    /// <summary>O profissional ligado a quem está logado, ou 403. Além do gesto da rota (que já barra a
    /// recepção), o vínculo: o dono que não atende não lê prontuário.</summary>
    private async Task<(long ProfissionalId, string Nome)> ProfissionalAsync(Permissao gesto, CancellationToken ct)
    {
        contexto.Exigir(gesto, SoProfissional);
        var p = await db.Profissionais.AsNoTracking()
            .Where(x => x.UsuarioId == contexto.UsuarioId && x.Ativo)
            .Select(x => new { x.Id, x.Nome }).FirstOrDefaultAsync(ct);
        return p is null ? throw new RecursoNaoLiberadoException(SoProfissional) : (p.Id, p.Nome);
    }

    private async Task<Paciente> PacienteAsync(long pacienteId, CancellationToken ct) =>
        await db.Pacientes.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pacienteId, ct)
        ?? throw new NaoEncontradoException("Paciente não encontrado.");

    private void Trilha(string acao, string alvo) =>
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, acao, alvo);

    // ==================================================================== ler
    public async Task<ProntuarioDto> AbrirAsync(long pacienteId, CancellationToken ct)
    {
        await ProfissionalAsync(Permissao.LerProntuario, ct);
        var paciente = await PacienteAsync(pacienteId, ct);
        var fuso = await FusoAsync(ct);

        var registros = await RegistrosDtoAsync(pacienteId, fuso, ct);
        var documentos = await DocumentosDtoAsync(pacienteId, fuso, ct);
        var consultas = await (from c in db.Consultas.AsNoTracking()
                               join p in db.Profissionais.AsNoTracking() on c.ProfissionalId equals p.Id
                               where c.PacienteId == pacienteId
                               orderby c.Inicio descending
                               select new { c.Id, c.Inicio, Profissional = p.Nome, c.Estado }).Take(50).ToListAsync(ct);

        Trilha(AcoesTrilha.ProntuarioLido, $"paciente:{pacienteId}");
        await db.SaveChangesAsync(ct);

        return new ProntuarioDto(paciente.Id, paciente.Nome,
            paciente.DataNascimento?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            registros, documentos,
            consultas.Select(c => new ConsultaDoProntuario(c.Id, Hora(c.Inicio, fuso), c.Profissional, TextosConsulta.Estado.Texto(c.Estado))).ToList(),
            (await ModelosAsync(ct)).Where(m => m.Ativo).ToList(),
            ResumoDoProntuario.Montar(registros));
    }

    private async Task<List<RegistroClinicoDto>> RegistrosDtoAsync(long pacienteId, string fuso, CancellationToken ct)
    {
        // Rascunho é do autor: os outros não veem o que ainda não foi assinado.
        var linhas = await (from r in db.RegistrosClinicos.AsNoTracking()
                            join u in db.Usuarios.AsNoTracking() on r.AutorId equals u.Id
                            join p in db.Profissionais.AsNoTracking() on r.ProfissionalId equals p.Id
                            where r.PacienteId == pacienteId
                                  && (r.Estado == EstadoRegistroClinico.Assinado || r.AutorId == contexto.UsuarioId)
                            orderby r.CriadoEm descending, r.Id descending
                            select new { r, Autor = u.Nome, Profissional = p.Nome }).ToListAsync(ct);
        var consultas = await db.Consultas.AsNoTracking()
            .Where(c => c.PacienteId == pacienteId).Select(c => new { c.Id, c.Inicio }).ToDictionaryAsync(c => c.Id, c => c.Inicio, ct);

        var dtos = new Dictionary<long, RegistroClinicoDto>();
        foreach (var l in linhas)
            dtos[l.r.Id] = await DtoAsync(l.r, l.Autor, l.Profissional, fuso,
                l.r.ConsultaId is { } cid && consultas.TryGetValue(cid, out var ini) ? Hora(ini, fuso) : null, [], ct);

        // Adendos sob o original, do mais antigo ao mais novo.
        var adendos = linhas.Where(l => l.r.Tipo == TipoRegistroClinico.Adendo).OrderBy(l => l.r.AssinadoEm).ThenBy(l => l.r.Id)
            .GroupBy(l => l.r.RegistroOrigemId!.Value).ToDictionary(g => g.Key, g => g.Select(x => dtos[x.r.Id]).ToList());
        return linhas.Where(l => l.r.Tipo != TipoRegistroClinico.Adendo)
            .Select(l => dtos[l.r.Id] with { Adendos = adendos.GetValueOrDefault(l.r.Id) ?? [] })
            .ToList();
    }

    private async Task<RegistroClinicoDto> DtoAsync(RegistroClinico r, string autor, string profissional, string fuso, string? consulta,
        IReadOnlyList<RegistroClinicoDto> adendos, CancellationToken ct)
    {
        string? claro;
        try { claro = await DecifrarAsync(r, ct); }
        catch (CryptographicException) { claro = null; } // alterado no banco: aparece com o alerta, sem texto
        var ok = claro is not null && (r.Estado != EstadoRegistroClinico.Assinado
                 || CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Selo(r, claro)), Encoding.ASCII.GetBytes(r.HashAssinatura!)));
        string? texto = claro;
        string? modelo = null;
        IReadOnlyList<RespostaAnamnese>? respostas = null;
        if (r.Tipo == TipoRegistroClinico.Anamnese && claro is not null)
        {
            var a = JsonSerializer.Deserialize<AnamneseCifrada>(claro, Json)!;
            texto = null; modelo = a.Modelo; respostas = a.Respostas;
        }
        var meu = r.AutorId == contexto.UsuarioId;
        var rascunho = r.Estado == EstadoRegistroClinico.Rascunho;
        return new RegistroClinicoDto(r.Id, TextosProntuario.TipoRegistro.Texto(r.Tipo), TextosProntuario.Estado.Texto(r.Estado),
            r.ConsultaId, consulta, autor, profissional, Hora(r.CriadoEm, fuso), r.AssinadoEm is { } a2 ? Hora(a2, fuso) : null,
            texto, modelo, respostas, ok,
            PodeEditar: rascunho && meu && claro is not null, PodeAssinar: rascunho && meu && claro is not null,
            PodeAdendar: !rascunho && r.Tipo != TipoRegistroClinico.Adendo && contexto.Pode(Permissao.EscreverProntuario),
            adendos);
    }

    private sealed record AnamneseCifrada(string Modelo, List<RespostaAnamnese> Respostas);

    // ==================================================================== escrever
    public async Task<RegistroClinicoDto> CriarAsync(long pacienteId, NovoRegistroClinico novo, CancellationToken ct)
    {
        var (profissionalId, _) = await ProfissionalAsync(Permissao.EscreverProntuario, ct);
        await PacienteAsync(pacienteId, ct);
        var tipo = TextosProntuario.TipoRegistro.DoTexto(novo.Tipo);
        if (tipo is not (TipoRegistroClinico.Anamnese or TipoRegistroClinico.Evolucao))
            throw new RegraDeNegocioException("Tipo de registro inválido: use anamnese ou evolucao.");
        if (novo.ConsultaId is { } cid && !await db.Consultas.AnyAsync(c => c.Id == cid && c.PacienteId == pacienteId, ct))
            throw new RegraDeNegocioException("A consulta indicada não é deste paciente.");

        var claro = tipo == TipoRegistroClinico.Evolucao
            ? TextoValido(novo.Texto)
            : await AnamneseAsync(novo.ModeloId, novo.Respostas, ct);

        await using var transacao = await db.Database.BeginTransactionAsync(ct);
        var r = new RegistroClinico
        {
            PacienteId = pacienteId, ConsultaId = novo.ConsultaId, Tipo = tipo.Value, Estado = EstadoRegistroClinico.Rascunho,
            AutorId = contexto.UsuarioId, ProfissionalId = profissionalId, Conteudo = "-", CriadoEm = Agora, AtualizadoEm = Agora
        };
        db.RegistrosClinicos.Add(r);
        await db.SaveChangesAsync(ct);
        await CifrarAsync(r, claro, ct); // a cifra amarra o id, que só existe depois do INSERT
        await db.SaveChangesAsync(ct);
        await transacao.CommitAsync(ct);
        return await UmAsync(r.Id, ct);
    }

    public async Task<RegistroClinicoDto> EditarAsync(long pacienteId, long registroId, EdicaoRegistroClinico edicao, CancellationToken ct)
    {
        await ProfissionalAsync(Permissao.EscreverProntuario, ct);
        var r = await RascunhoMeuAsync(pacienteId, registroId, ct);
        string claro;
        if (r.Tipo == TipoRegistroClinico.Evolucao) claro = TextoValido(edicao.Texto);
        else
        {
            // A anamnese mantém a cópia dos campos que ela já tem: só os valores mudam.
            var atual = JsonSerializer.Deserialize<AnamneseCifrada>(await DecifrarAsync(r, ct), Json)!;
            claro = Serializar(atual.Modelo, atual.Respostas.Select(c => c with { Valor = Valor(edicao.Respostas, c) }).ToList());
        }
        await CifrarAsync(r, claro, ct);
        r.AtualizadoEm = Agora;
        await db.SaveChangesAsync(ct);
        return await UmAsync(r.Id, ct);
    }

    public async Task DescartarRascunhoAsync(long pacienteId, long registroId, CancellationToken ct)
    {
        await ProfissionalAsync(Permissao.EscreverProntuario, ct);
        var r = await RascunhoMeuAsync(pacienteId, registroId, ct);
        db.RegistrosClinicos.Remove(r);
        await db.SaveChangesAsync(ct);
    }

    public async Task<RegistroClinicoDto> AssinarAsync(long pacienteId, long registroId, CancellationToken ct)
    {
        await ProfissionalAsync(Permissao.EscreverProntuario, ct);
        var r = await RascunhoMeuAsync(pacienteId, registroId, ct);
        Selar(r, await DecifrarAsync(r, ct));
        Trilha(AcoesTrilha.ProntuarioAssinado, $"paciente:{pacienteId}:registro:{r.Id}");
        await db.SaveChangesAsync(ct);
        return await UmAsync(r.Id, ct);
    }

    public async Task<RegistroClinicoDto> AdendarAsync(long pacienteId, long registroId, NovoAdendo adendo, CancellationToken ct)
    {
        var (profissionalId, _) = await ProfissionalAsync(Permissao.EscreverProntuario, ct);
        var origem = await db.RegistrosClinicos.AsNoTracking()
                         .FirstOrDefaultAsync(x => x.Id == registroId && x.PacienteId == pacienteId, ct)
                     ?? throw new NaoEncontradoException("Registro não encontrado.");
        if (origem.Estado != EstadoRegistroClinico.Assinado)
            throw new RegraDeNegocioException("Rascunho se edita; adendo é só para registro assinado.", conflito: true);
        if (origem.Tipo == TipoRegistroClinico.Adendo)
            throw new RegraDeNegocioException("O adendo vai no registro original, não em outro adendo.");
        var texto = TextoValido(adendo.Texto);

        await using var transacao = await db.Database.BeginTransactionAsync(ct);
        var r = new RegistroClinico
        {
            PacienteId = pacienteId, ConsultaId = origem.ConsultaId, Tipo = TipoRegistroClinico.Adendo, RegistroOrigemId = origem.Id,
            Estado = EstadoRegistroClinico.Rascunho, AutorId = contexto.UsuarioId, ProfissionalId = profissionalId, Conteudo = "-",
            CriadoEm = Agora, AtualizadoEm = Agora
        };
        db.RegistrosClinicos.Add(r);
        await db.SaveChangesAsync(ct);
        await CifrarAsync(r, texto, ct);
        Selar(r, texto); // nasce assinado: o rascunho só existiu dentro desta transação
        Trilha(AcoesTrilha.ProntuarioAdendo, $"paciente:{pacienteId}:registro:{origem.Id}:adendo:{r.Id}");
        await db.SaveChangesAsync(ct);
        await transacao.CommitAsync(ct);
        return await UmAsync(r.Id, ct);
    }

    private async Task<RegistroClinico> RascunhoMeuAsync(long pacienteId, long registroId, CancellationToken ct)
    {
        var r = await db.RegistrosClinicos.FirstOrDefaultAsync(x => x.Id == registroId && x.PacienteId == pacienteId, ct);
        // O rascunho de outra pessoa nem aparece: 404, como o que não existe.
        if (r is null || (r.Estado == EstadoRegistroClinico.Rascunho && r.AutorId != contexto.UsuarioId))
            throw new NaoEncontradoException("Registro não encontrado.");
        if (r.Estado == EstadoRegistroClinico.Assinado)
            throw new RegraDeNegocioException("Registro assinado não muda. Para corrigir, escreva um adendo.", conflito: true);
        return r;
    }

    private void Selar(RegistroClinico r, string claro)
    {
        r.Estado = EstadoRegistroClinico.Assinado;
        r.AssinadoEm = Agora;
        r.AtualizadoEm = r.AssinadoEm.Value;
        r.HashAssinatura = Selo(r, claro);
    }

    /// <summary>O selo: paciente, tipo, autor, horário e o texto EXATO. Mudou qualquer um, não bate.</summary>
    private static string Selo(RegistroClinico r, string claro) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n',
            r.ClinicaId, r.PacienteId, r.Id, TextosProntuario.TipoRegistro.Texto(r.Tipo), r.AutorId,
            r.AssinadoEm!.Value.ToString("O", CultureInfo.InvariantCulture), claro))));

    private async Task CifrarAsync(RegistroClinico r, string claro, CancellationToken ct)
    {
        var (versao, chave) = await chaves.AtualAsync(contexto.ClinicaId, ct);
        r.Conteudo = CifraProntuario.CifrarTexto(chave, versao, claro, CifraProntuario.AadRegistro(contexto.ClinicaId, r.PacienteId, r.Id));
    }

    private async Task<string> DecifrarAsync(RegistroClinico r, CancellationToken ct)
    {
        var chave = await chaves.AbrirAsync(r.ClinicaId, CifraProntuario.VersaoDoTexto(r.Conteudo), ct);
        return CifraProntuario.DecifrarTexto(chave, r.Conteudo, CifraProntuario.AadRegistro(r.ClinicaId, r.PacienteId, r.Id));
    }

    private async Task<RegistroClinicoDto> UmAsync(long id, CancellationToken ct)
    {
        var fuso = await FusoAsync(ct);
        var l = await (from r in db.RegistrosClinicos.AsNoTracking()
                       join u in db.Usuarios.AsNoTracking() on r.AutorId equals u.Id
                       join p in db.Profissionais.AsNoTracking() on r.ProfissionalId equals p.Id
                       where r.Id == id
                       select new { r, Autor = u.Nome, Profissional = p.Nome }).FirstAsync(ct);
        return await DtoAsync(l.r, l.Autor, l.Profissional, fuso, null, [], ct);
    }

    private static string TextoValido(string? texto)
    {
        var t = texto?.Trim();
        if (string.IsNullOrEmpty(t)) throw new RegraDeNegocioException("Escreva o texto do registro.");
        if (t.Length > RegistroClinico.MaxTexto) throw new RegraDeNegocioException($"O texto tem no máximo {RegistroClinico.MaxTexto} caracteres.");
        return t;
    }

    // ==================================================================== anamnese
    private async Task<string> AnamneseAsync(long? modeloId, IReadOnlyDictionary<string, string?>? respostas, CancellationToken ct)
    {
        if (modeloId is not { } id) throw new RegraDeNegocioException("Escolha o modelo de anamnese.");
        var m = await db.ModelosAnamnese.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Ativo, ct)
                ?? throw new RegraDeNegocioException("Modelo de anamnese não encontrado ou desativado.");
        var campos = JsonSerializer.Deserialize<List<CampoAnamnese>>(m.CamposJson, Json)!;
        return Serializar(m.Nome, campos.Select(c => new RespostaAnamnese(c.Chave, c.Rotulo, c.Tipo, Valor(respostas, c.Chave, c.Tipo))).ToList());
    }

    private static string? Valor(IReadOnlyDictionary<string, string?>? respostas, RespostaAnamnese c) => Valor(respostas, c.Chave, c.Tipo);

    private static string? Valor(IReadOnlyDictionary<string, string?>? respostas, string chave, string tipo)
    {
        var v = respostas is not null && respostas.TryGetValue(chave, out var x) ? x?.Trim() : null;
        if (string.IsNullOrEmpty(v)) return null;
        if (tipo == "sim_nao" && v is not ("sim" or "nao")) throw new RegraDeNegocioException("Resposta de sim/não inválida.");
        if (v.Length > 5000) throw new RegraDeNegocioException("Resposta longa demais (máximo 5000 caracteres).");
        return v;
    }

    private static string Serializar(string modelo, List<RespostaAnamnese> respostas)
    {
        if (respostas.All(r => r.Valor is null)) throw new RegraDeNegocioException("Responda ao menos um campo da anamnese.");
        return JsonSerializer.Serialize(new AnamneseCifrada(modelo, respostas), Json);
    }

    public async Task<IReadOnlyList<ModeloAnamneseDto>> ModelosAsync(CancellationToken ct)
    {
        contexto.Exigir(Permissao.LerProntuario, SoProfissional);
        var linhas = await (from m in db.ModelosAnamnese.AsNoTracking()
                            join e in db.Especialidades.AsNoTracking() on m.EspecialidadeId equals e.Id into es
                            from e in es.DefaultIfEmpty()
                            orderby m.Nome
                            select new { m, Especialidade = e != null ? e.Nome : null }).ToListAsync(ct);
        return linhas.Select(l => Dto(l.m, l.Especialidade)).ToList();
    }

    public async Task<ModeloAnamneseDto> CriarModeloAsync(DadosModeloAnamnese dados, CancellationToken ct)
    {
        await ProfissionalAsync(Permissao.EscreverProntuario, ct);
        var m = new ModeloAnamnese { CriadoEm = Agora };
        await PreencherAsync(m, dados, ct);
        db.ModelosAnamnese.Add(m);
        await db.SaveChangesAsync(ct);
        Trilha(AcoesTrilha.ModeloAnamneseAlterado, $"modelo:{m.Id}:criado");
        await db.SaveChangesAsync(ct);
        return (await ModelosAsync(ct)).First(x => x.Id == m.Id);
    }

    public async Task<ModeloAnamneseDto> AlterarModeloAsync(long id, DadosModeloAnamnese dados, CancellationToken ct)
    {
        await ProfissionalAsync(Permissao.EscreverProntuario, ct);
        var m = await db.ModelosAnamnese.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        await PreencherAsync(m, dados, ct);
        Trilha(AcoesTrilha.ModeloAnamneseAlterado, $"modelo:{m.Id}");
        await db.SaveChangesAsync(ct);
        return (await ModelosAsync(ct)).First(x => x.Id == m.Id);
    }

    private async Task PreencherAsync(ModeloAnamnese m, DadosModeloAnamnese d, CancellationToken ct)
    {
        m.Nome = Validacao.Nome(d.Nome, "nome do modelo");
        if (d.EspecialidadeId is { } eid && !await db.Especialidades.AnyAsync(e => e.Id == eid, ct))
            throw new RegraDeNegocioException("Especialidade não encontrada.");
        m.EspecialidadeId = d.EspecialidadeId;
        if (d.Campos is not { Count: > 0 }) throw new RegraDeNegocioException("O modelo precisa de ao menos um campo.");
        if (d.Campos.Count > ModeloAnamnese.MaxCampos) throw new RegraDeNegocioException($"No máximo {ModeloAnamnese.MaxCampos} campos.");
        var campos = new List<CampoAnamnese>();
        foreach (var c in d.Campos)
        {
            var rotulo = c.Rotulo?.Trim();
            if (string.IsNullOrEmpty(rotulo) || rotulo.Length > 120) throw new RegraDeNegocioException("Cada campo precisa de um rótulo (até 120 caracteres).");
            if (TextosProntuario.TipoCampo.DoTexto(c.Tipo) is null) throw new RegraDeNegocioException("Tipo de campo inválido: texto, texto_longo ou sim_nao.");
            var chave = string.IsNullOrWhiteSpace(c.Chave) ? $"c{campos.Count + 1}" : c.Chave.Trim().ToLowerInvariant();
            if (campos.Any(x => x.Chave == chave)) throw new RegraDeNegocioException("Dois campos com a mesma chave.");
            campos.Add(new CampoAnamnese(chave, rotulo, c.Tipo));
        }
        m.CamposJson = JsonSerializer.Serialize(campos, Json);
        m.Ativo = d.Ativo;
        m.AtualizadoEm = Agora;
    }

    private static ModeloAnamneseDto Dto(ModeloAnamnese m, string? especialidade) =>
        new(m.Id, m.Nome, m.EspecialidadeId, especialidade, JsonSerializer.Deserialize<List<CampoAnamnese>>(m.CamposJson, Json)!, m.Ativo);

    // ==================================================================== documentos
    public async Task<DocumentoClinicoDto> AnexarAsync(long pacienteId, string tipo, string descricao, byte[] conteudo, string? tipoAnunciado,
        CancellationToken ct)
    {
        var (profissionalId, _) = await ProfissionalAsync(Permissao.EscreverProntuario, ct);
        await PacienteAsync(pacienteId, ct);
        var t = TextosProntuario.TipoDocumento.DoTexto(tipo) ?? throw new RegraDeNegocioException("Tipo de documento inválido.");
        var desc = descricao?.Trim();
        if (string.IsNullOrEmpty(desc) || desc.Length > DocumentoClinico.MaxDescricao)
            throw new RegraDeNegocioException($"Descreva o documento (até {DocumentoClinico.MaxDescricao} caracteres).");
        if (conteudo.Length == 0 || conteudo.Length > opcoes.MaxBytesDocumento)
            throw new RegraDeNegocioException($"O arquivo precisa ter até {opcoes.MaxBytesDocumento / (1024 * 1024)} MB.");
        // O tipo é o do CONTEÚDO (os primeiros bytes), não o que o navegador anunciou.
        var mime = ValidadorMidia.DetectarTipo(conteudo, tipoAnunciado);
        if (mime is not ("application/pdf" or "image/jpeg" or "image/png"))
            throw new RegraDeNegocioException("Só PDF, JPG ou PNG.");

        var (versao, chave) = await chaves.AtualAsync(contexto.ClinicaId, ct);
        // Sorteia a chave do arquivo antes, porque ela entra no dado associado da cifra.
        var agora = Agora;
        var arquivoChave = ArmazenamentoProntuario.NovaChave(contexto.ClinicaId, agora);
        var cifrado = CifraProntuario.Selar(chave, conteudo, CifraProntuario.AadDocumento(contexto.ClinicaId, pacienteId, arquivoChave));
        await arquivos.GravarAsync(contexto.ClinicaId, arquivoChave, cifrado, ct);

        var d = new DocumentoClinico
        {
            PacienteId = pacienteId, Tipo = t, Descricao = desc, TipoConteudo = mime, Tamanho = conteudo.Length,
            ArquivoChave = arquivoChave, ChaveVersao = versao, HashConteudo = Convert.ToHexStringLower(SHA256.HashData(conteudo)),
            EnviadoPor = contexto.UsuarioId, ProfissionalId = profissionalId, EnviadoEm = agora
        };
        db.DocumentosClinicos.Add(d);
        await db.SaveChangesAsync(ct);
        Trilha(AcoesTrilha.ProntuarioDocumentoEnviado, $"paciente:{pacienteId}:documento:{d.Id}");
        await db.SaveChangesAsync(ct);
        return (await DocumentosDtoAsync(pacienteId, await FusoAsync(ct), ct)).First(x => x.Id == d.Id);
    }

    public async Task<ArquivoDoProntuario> BaixarAsync(long pacienteId, long documentoId, CancellationToken ct)
    {
        await ProfissionalAsync(Permissao.LerProntuario, ct);
        var d = await db.DocumentosClinicos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == documentoId && x.PacienteId == pacienteId, ct)
                ?? throw new NaoEncontradoException("Documento não encontrado.");
        var conteudo = await ConteudoAsync(d, ct);
        Trilha(AcoesTrilha.ProntuarioDocumentoBaixado, $"paciente:{pacienteId}:documento:{d.Id}");
        await db.SaveChangesAsync(ct);
        return new ArquivoDoProntuario(NomeDoArquivo(d), d.TipoConteudo, conteudo);
    }

    private async Task<byte[]> ConteudoAsync(DocumentoClinico d, CancellationToken ct)
    {
        await using var s = arquivos.Abrir(d.ClinicaId, d.ArquivoChave)
                            ?? throw new NaoEncontradoException("O arquivo deste documento não está no armazenamento.");
        using var m = new MemoryStream();
        await s.CopyToAsync(m, ct);
        var chave = await chaves.AbrirAsync(d.ClinicaId, d.ChaveVersao, ct);
        return CifraProntuario.Abrir(chave, m.ToArray(), CifraProntuario.AadDocumento(d.ClinicaId, d.PacienteId, d.ArquivoChave));
    }

    private static string NomeDoArquivo(DocumentoClinico d) =>
        $"{TextosProntuario.TipoDocumento.Texto(d.Tipo)}-{d.Id}{d.TipoConteudo switch { "application/pdf" => ".pdf", "image/png" => ".png", _ => ".jpg" }}";

    private async Task<List<DocumentoClinicoDto>> DocumentosDtoAsync(long pacienteId, string fuso, CancellationToken ct) =>
        (await (from d in db.DocumentosClinicos.AsNoTracking()
                join u in db.Usuarios.AsNoTracking() on d.EnviadoPor equals u.Id
                where d.PacienteId == pacienteId
                orderby d.EnviadoEm descending
                select new { d, u.Nome }).ToListAsync(ct))
        .Select(x => new DocumentoClinicoDto(x.d.Id, TextosProntuario.TipoDocumento.Texto(x.d.Tipo), x.d.Descricao, x.d.TipoConteudo,
            x.d.Tamanho, x.Nome, Hora(x.d.EnviadoEm, fuso)))
        .ToList();

    // ==================================================================== exportar
    /// <summary>ZIP com `prontuario.json` (cadastro mínimo, registros assinados e adendos, lista de
    /// documentos) e os documentos decifrados. Rascunho não entra: não é prontuário ainda.</summary>
    public async Task<ArquivoDoProntuario> ExportarAsync(long pacienteId, CancellationToken ct)
    {
        await ProfissionalAsync(Permissao.LerProntuario, ct);
        var paciente = await PacienteAsync(pacienteId, ct);
        var fuso = await FusoAsync(ct);
        var registros = (await RegistrosDtoAsync(pacienteId, fuso, ct)).Where(r => r.Estado == "assinado").ToList();
        var docs = await db.DocumentosClinicos.AsNoTracking().Where(d => d.PacienteId == pacienteId).OrderBy(d => d.Id).ToListAsync(ct);

        using var zip = new MemoryStream();
        using (var arquivo = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            var json = JsonSerializer.Serialize(new
            {
                geradoEm = Hora(Agora, fuso),
                paciente = new { paciente.Id, paciente.Nome, nascimento = paciente.DataNascimento?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
                registros = registros.Select(r => new
                {
                    r.Id, r.Tipo, r.Autor, r.Profissional, r.AssinadoEm, r.IntegridadeOk, r.Texto, r.Modelo, r.Respostas,
                    adendos = r.Adendos.Select(a => new { a.Id, a.Autor, a.Profissional, a.AssinadoEm, a.IntegridadeOk, a.Texto })
                }),
                documentos = docs.Select(d => new
                {
                    d.Id, tipo = TextosProntuario.TipoDocumento.Texto(d.Tipo), d.Descricao, d.TipoConteudo, d.Tamanho,
                    enviadoEm = Hora(d.EnviadoEm, fuso), sha256 = d.HashConteudo, arquivo = $"documentos/{NomeDoArquivo(d)}"
                })
            }, new JsonSerializerOptions(Json) { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            await using (var e = arquivo.CreateEntry("prontuario.json").Open())
                await e.WriteAsync(Encoding.UTF8.GetBytes(json), ct);
            foreach (var d in docs)
            {
                var conteudo = await ConteudoAsync(d, ct);
                await using var e = arquivo.CreateEntry($"documentos/{NomeDoArquivo(d)}").Open();
                await e.WriteAsync(conteudo, ct);
            }
        }

        Trilha(AcoesTrilha.ProntuarioExportado, $"paciente:{pacienteId}");
        await db.SaveChangesAsync(ct);
        return new ArquivoDoProntuario($"prontuario-paciente-{pacienteId}.zip", "application/zip", zip.ToArray());
    }

    // ==================================================================== tempo
    private async Task<string> FusoAsync(CancellationToken ct) =>
        await db.Clinicas.AsNoTracking().Select(c => c.FusoHorario).FirstOrDefaultAsync(ct) ?? Clinica.FusoPadrao;

    private static string Hora(DateTime utc, string fuso) =>
        HorarioDaClinica.ParaLocal(utc, fuso).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
