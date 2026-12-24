using System.Globalization;
using System.Text;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Implantacao;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CareIn.Infra.Servicos;

/// <summary>===================== QUEM ATENDE, EM LOTE =====================
/// A lista colada, enviada ou digitada passa SEMPRE pela mesma conferência, antes e na hora de gravar.
///
/// ⚠️ Tudo ou nada: uma linha com erro e nada é gravado. Quem já está cadastrado (mesmo nome) fica como
/// está, então repetir a lista não duplica ninguém.
///
/// O acesso é escolhido linha a linha: sem acesso (só aparece na agenda; é o caso de quem não tem e-mail),
/// convite (cria o login no papel escolhido e devolve o link uma vez) ou o login de quem está importando
/// (a dona que atende). E-mail que já é de alguém desta clínica liga ao login que existe.
/// ===================================================================</summary>
public sealed class ServicoQuemAtende(CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, IServicoPlanos planos,
    ILogger<ServicoQuemAtende> log) : IServicoQuemAtende
{
    public const int MaxLinhas = 100;
    private const int DuracaoPadrao = 30;

    // ==================================================================== ler a planilha
    /// <summary>Os títulos que reconhecemos, sem acento e em minúsculas. A ordem dos campos é a que vale
    /// quando a lista vem sem linha de título.</summary>
    private static readonly (string Campo, string[] Titulos)[] Colunas =
    [
        ("nome", ["nome", "nome completo", "profissional", "medico", "medica", "dentista", "quem atende", "doutor"]),
        ("especialidades", ["especialidade", "especialidades", "area", "areas", "area de atuacao"]),
        ("registro", ["registro", "crm", "cro", "crp", "crefito", "crn", "conselho", "registro profissional", "numero do conselho"]),
        ("duracao", ["duracao", "tempo", "duracao da consulta", "tempo de consulta", "minutos", "duracao (min)", "duracao em minutos"]),
        ("email", ["email", "e-mail", "e-mail de acesso", "correio"]),
        ("acesso", ["acesso", "login", "tem acesso", "acesso ao sistema"]),
        ("papel", ["papel", "perfil", "funcao", "cargo"])
    ];

    public async Task<ConferenciaQuemAtende> LerAsync(string? texto, byte[]? arquivo, string? nomeDoArquivo, CancellationToken ct)
    {
        if (arquivo is null && string.IsNullOrWhiteSpace(texto))
            throw new RegraDeNegocioException("Cole a lista ou escolha um arquivo.");
        if (texto?.Length > LeitorDePlanilha.MaxBytes) throw new RegraDeNegocioException("A lista colada é grande demais. Divida em partes.");
        var linhas = arquivo is not null
            ? LeitorDePlanilha.DoArquivo(arquivo, nomeDoArquivo, MaxLinhas) : LeitorDePlanilha.DoTexto(texto!, MaxLinhas);
        if (linhas.Count == 0) throw new RegraDeNegocioException("Não há nenhuma linha preenchida.");

        var titulos = linhas[0].Select(SemAcento).ToArray();
        var campos = titulos.Select(t => (string?)Colunas.FirstOrDefault(c => c.Titulos.Contains(t)).Campo).ToArray();
        var ignoradas = new List<string>();
        if (campos.Contains("nome"))
        {
            ignoradas.AddRange(linhas[0].Where((t, i) => campos[i] is null && t.Length > 0));
            linhas.RemoveAt(0);
        }
        else if (campos.Any(c => c is not null))
            throw new RegraDeNegocioException("A planilha tem títulos, mas nenhuma coluna \"Nome\". Escreva Nome no título da coluna com o nome de quem atende.");
        else campos = Colunas.Select(c => (string?)c.Campo).ToArray();

        string? Celula(string[] l, string campo)
        {
            var i = Array.IndexOf(campos, campo);
            return i >= 0 && i < l.Length && l[i].Length > 0 ? l[i] : null;
        }
        var lidas = linhas.Select(l =>
        {
            var email = Celula(l, "email");
            return new LinhaQuemAtende(Celula(l, "nome"), Celula(l, "especialidades"), Celula(l, "registro"), Celula(l, "duracao"), email,
                Acesso(Celula(l, "acesso"), email), PapelDaPlanilha(Celula(l, "papel")));
        }).ToList();
        return await ConferirAsync(lidas, ignoradas, ct);
    }

    /// <summary>"Sim" pede convite. Sem a coluna, quem tem e-mail vem com convite marcado: a pessoa vê e muda
    /// antes de gravar.</summary>
    private static string Acesso(string? celula, string? email) => SemAcento(celula ?? "") switch
    {
        "" => email is null ? "sem" : "convite",
        "nao" or "n" or "sem" or "sem acesso" or "nenhum" => "sem",
        "meu" or "eu" => "meu",
        _ => "convite"
    };

    private static string? PapelDaPlanilha(string? celula) => SemAcento(celula ?? "") switch
    {
        "" => Papeis.Medico,
        "medico" or "medica" or "dentista" or "profissional" or "psicologo" or "psicologa" or "fisioterapeuta" or "nutricionista" => Papeis.Medico,
        "recepcao" or "recepcionista" or "secretaria" => Papeis.Recepcionista,
        "dono" or "dona" or "socio" or "socia" or "administrador" or "administradora" => Papeis.Dono,
        _ => celula
    };

    // ==================================================================== conferir
    public Task<ConferenciaQuemAtende> ConferirAsync(ListaQuemAtende lista, CancellationToken ct) => ConferirAsync(Linhas(lista), [], ct);

    private static IReadOnlyList<LinhaQuemAtende> Linhas(ListaQuemAtende lista)
    {
        var linhas = lista.Linhas ?? [];
        if (linhas.Count == 0) throw new RegraDeNegocioException("Informe ao menos uma pessoa.");
        if (linhas.Count > MaxLinhas) throw new RegraDeNegocioException($"No máximo {MaxLinhas} pessoas por vez.");
        return linhas;
    }

    private async Task<ConferenciaQuemAtende> ConferirAsync(IReadOnlyList<LinhaQuemAtende> linhas, IReadOnlyList<string> ignoradas, CancellationToken ct)
    {
        var profissionais = await db.Profissionais.AsNoTracking().Select(p => new { p.Nome, p.UsuarioId, p.Ativo }).ToListAsync(ct);
        var cadastrados = profissionais.GroupBy(p => Chave(p.Nome)).ToDictionary(g => g.Key, g => g.First().Ativo);
        var ligados = profissionais.Where(p => p.UsuarioId is not null).Select(p => p.UsuarioId!.Value).ToHashSet();
        var especialidades = (await db.Especialidades.AsNoTracking().ToListAsync(ct)).ToDictionary(e => Chave(e.Nome));
        var emails = linhas.Select(l => l.Email?.Trim().ToLowerInvariant()).Where(e => !string.IsNullOrEmpty(e)).Distinct().ToList();
        // O e-mail é único no CareIn inteiro (é ele que acha a clínica no login).
        var donosDoEmail = await db.Usuarios.IgnoreQueryFilters().AsNoTracking().Where(u => emails.Contains(u.Email))
            .Select(u => new { u.Id, u.Email, u.ClinicaId, u.Ativo }).ToDictionaryAsync(u => u.Email, ct);

        var limite = await LimiteAsync(db, contexto.ClinicaId, ct);
        var vistos = new Dictionary<string, int>();
        var emailsVistos = new Dictionary<string, int>();
        int? linhaDoMeu = null;
        var novas = new SortedDictionary<string, string>();
        var conferidas = new List<LinhaConferida>();
        for (var i = 0; i < linhas.Count; i++)
        {
            var numero = i + 1;
            var erros = new Dictionary<string, string>();
            var avisos = new List<string>();
            void Erro(string campo, string texto) => erros.TryAdd(campo, texto);

            var l = linhas[i];
            var nome = l.Nome?.Trim() ?? "";
            if (nome.Length == 0) Erro("nome", "Informe o nome.");
            else if (nome.Length > 120) Erro("nome", "O nome passa de 120 caracteres.");
            var jaCadastrado = nome.Length > 0 && cadastrados.ContainsKey(Chave(nome));
            if (nome.Length > 0 && !vistos.TryAdd(Chave(nome), numero)) Erro("nome", $"Este nome já está na linha {vistos[Chave(nome)]}.");

            var nomesEsp = Especialidades(l.Especialidades);
            if (nomesEsp.Any(e => e.Length > 80)) Erro("especialidades", "O nome da especialidade passa de 80 caracteres.");
            var registro = Vazio(l.Registro);
            if (registro?.Length > 40) Erro("registro", "O registro passa de 40 caracteres.");
            if (Duracao(l.Duracao) is null) Erro("duracao", "De 5 a 480 minutos, de 5 em 5.");

            var acesso = Vazio(l.Acesso)?.ToLowerInvariant() ?? "sem";
            var papel = Vazio(l.Papel)?.ToLowerInvariant() ?? Papeis.Medico;
            var email = Vazio(l.Email)?.ToLowerInvariant();
            if (acesso is not ("sem" or "convite" or "meu")) Erro("acesso", "Escolha o acesso desta pessoa.");
            else if (jaCadastrado) { /* fica como está: o acesso se muda em Equipe */ }
            else if (acesso == "meu")
            {
                if (ligados.Contains(contexto.UsuarioId)) Erro("acesso", "O seu login já está ligado a outro profissional.");
                else if (linhaDoMeu is { } outra) Erro("acesso", $"O seu login já foi escolhido na linha {outra}.");
                else linhaDoMeu = numero;
            }
            else if (acesso == "convite")
            {
                if (email is null) Erro("email", "Informe o e-mail para o convite, ou escolha Sem acesso.");
                else if (!EmailValido(email)) Erro("email", "Este e-mail não está completo. Ex.: ana@clinica.com.");
                else if (!emailsVistos.TryAdd(email, numero)) Erro("email", $"Este e-mail já está na linha {emailsVistos[email]}.");
                else if (donosDoEmail.TryGetValue(email, out var u))
                {
                    if (u.ClinicaId != contexto.ClinicaId) Erro("email", "Este e-mail já tem acesso ao CareIn. Use outro.");
                    else if (!u.Ativo) Erro("email", "Este login está desativado. Reative em Equipe ou escolha Sem acesso.");
                    else if (ligados.Contains(u.Id)) Erro("email", "Este login já está ligado a outro profissional.");
                    else avisos.Add("Já tem login nesta clínica: será ligado a ele, sem convite novo.");
                }
                if (Papeis.DoTexto(papel) is null) Erro("papel", "Escolha o papel: Médico, Recepção ou Dono.");
            }

            if (jaCadastrado)
            {
                // Quem já está na clínica não é alterado: um erro nas outras colunas não importa.
                if (!erros.TryGetValue("nome", out var repetido)) erros.Clear();
                else { erros.Clear(); erros["nome"] = repetido; }
                avisos.Add(cadastrados[Chave(nome)] ? "Já está na clínica e fica como está." : "Já está na clínica, desativado. Reative em Cadastros.");
            }
            else if (!erros.ContainsKey("especialidades"))
                foreach (var e in nomesEsp)
                {
                    if (!especialidades.TryGetValue(Chave(e), out var existe)) { novas.TryAdd(Chave(e), e); avisos.Add($"{e}: especialidade nova, será criada."); }
                    else if (!existe.Ativa) avisos.Add($"{existe.Nome}: especialidade desativada, será reativada.");
                }

            conferidas.Add(new LinhaConferida(numero,
                new LinhaQuemAtende(nome, string.Join(", ", nomesEsp), registro, Vazio(l.Duracao), email, acesso, papel),
                erros.Count > 0 ? "com_erro" : jaCadastrado ? "ja_cadastrado" : "novo", erros, avisos));
        }

        var aCriar = conferidas.Count(c => c.Situacao != "ja_cadastrado");
        string? impedimento = null;
        if (limite.Limite is { } teto && limite.Ativos + aCriar > teto)
        {
            var vagas = Math.Max(0, teto - limite.Ativos);
            impedimento = vagas == 0
                ? $"O plano da clínica vai até {teto} profissionais ativos, e todos já estão em uso."
                : $"O plano da clínica vai até {teto} profissionais ativos: {(vagas == 1 ? "cabe mais 1" : $"cabem mais {vagas}")}, e a lista tem {aCriar}.";
        }
        return new ConferenciaQuemAtende(conferidas, conferidas.Count(c => c.Situacao == "novo"), conferidas.Count(c => c.Situacao == "ja_cadastrado"),
            conferidas.Count(c => c.Situacao == "com_erro"), limite, impedimento, novas.Values.ToList(), ignoradas);
    }

    internal static async Task<LimiteDeQuemAtende> LimiteAsync(CareInDbContext db, long clinicaId, CancellationToken ct)
    {
        var (_, plano) = await LeituraDoPlano.DaClinicaAsync(db, clinicaId, ct);
        return new LimiteDeQuemAtende(plano?.Nome, await LeituraDoPlano.LimiteProfissionaisAsync(db, clinicaId, ct),
            await db.Profissionais.AsNoTracking().CountAsync(p => p.Ativo, ct));
    }

    // ==================================================================== gravar
    public async Task<QuemAtendeGravado> GravarAsync(ListaQuemAtende lista, CancellationToken ct)
    {
        var linhas = Linhas(lista);
        var agora = relogio.GetUtcNow().UtcDateTime;
        var convites = new List<(Usuario Usuario, string Token)>();
        ConferenciaQuemAtende c;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // A mesma trava do cadastro um a um: dois cadastros simultâneos não passam do limite do plano.
            await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(7301, {(int)contexto.ClinicaId})", ct);
            c = await ConferirAsync(linhas, [], ct);
            if (c.ComErro > 0)
                throw new RegraDeNegocioException(c.ComErro == 1 ? "Há 1 linha para corrigir. Nada foi gravado." : $"Há {c.ComErro} linhas para corrigir. Nada foi gravado.");
            if (c.Impedimento is { } motivo) throw new RegraDeNegocioException(motivo + " Nada foi gravado.", conflito: true);
            if (c.Novos == 0) return new QuemAtendeGravado(0, c.JaCadastrados, [], []);
            if (c.Linhas.Any(l => l is { Situacao: "novo", Linha.Acesso: "convite" }))
                contexto.Exigir(Permissao.GerenciarEquipe, "Só o dono convida pessoas para a clínica.");

            var especialidades = (await db.Especialidades.ToListAsync(ct)).ToDictionary(e => Chave(e.Nome));
            foreach (var nome in c.EspecialidadesNovas)
            {
                var e = new Especialidade { Nome = nome, CriadoEm = agora };
                db.Especialidades.Add(e);
                especialidades[Chave(nome)] = e;
            }
            var cor = await db.Profissionais.AsNoTracking().CountAsync(ct);
            var criados = new List<(Profissional Profissional, Usuario? Usuario, LinhaQuemAtende Linha)>();
            foreach (var l in c.Linhas.Where(x => x.Situacao == "novo").Select(x => x.Linha))
            {
                Usuario? usuario = null;
                if (l.Acesso == "meu") usuario = await db.Usuarios.FirstAsync(u => u.Id == contexto.UsuarioId, ct);
                else if (l.Acesso == "convite")
                {
                    usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Email == l.Email, ct);
                    if (usuario is null)
                    {
                        usuario = new Usuario { Nome = l.Nome!, Email = l.Email!, Papel = Papeis.DoTexto(l.Papel)!.Value, CriadoEm = agora };
                        convites.Add((usuario, ServicoEquipe.NovoConvite(usuario, agora)));
                        db.Usuarios.Add(usuario);
                    }
                }
                criados.Add((new Profissional
                {
                    Nome = l.Nome!, Registro = l.Registro, DuracaoPadraoMinutos = Duracao(l.Duracao)!.Value,
                    Cor = ServicoCadastrosClinicos.Paleta[cor++ % ServicoCadastrosClinicos.Paleta.Length], CriadoEm = agora, AtualizadoEm = agora
                }, usuario, l));
            }
            // Os ids de especialidade e de usuário nascem aqui; o profissional aponta para eles.
            await db.SaveChangesAsync(ct);
            foreach (var (p, usuario, l) in criados)
            {
                p.UsuarioId = usuario?.Id;
                foreach (var nome in Especialidades(l.Especialidades))
                {
                    var e = especialidades[Chave(nome)];
                    e.Ativa = true;
                    p.Especialidades.Add(new ProfissionalEspecialidade { EspecialidadeId = e.Id });
                }
                db.Profissionais.Add(p);
            }
            await db.SaveChangesAsync(ct);
            foreach (var (p, _, _) in criados) Trilha(AcoesTrilha.ProfissionalCriado, $"profissional:{p.Id}");
            foreach (var nome in c.EspecialidadesNovas) Trilha(AcoesTrilha.EspecialidadeCriada, $"especialidade:{especialidades[Chave(nome)].Id}");
            foreach (var (u, _) in convites) Trilha(AcoesTrilha.ConviteCriado, $"usuario:{u.Id}:{Papeis.Texto(u.Papel)}");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new RegraDeNegocioException("Os cadastros mudaram agora há pouco. Confira a lista de novo. Nada foi gravado.", conflito: true);
        }
        // Já está salvo: se o gateway falhar, o valor se ajusta na próxima mudança (a cobrança não trava o cadastro).
        try { await planos.AjustarValorAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Não foi possível ajustar a mensalidade da clínica {ClinicaId} no gateway.", contexto.ClinicaId);
        }
        return new QuemAtendeGravado(c.Novos, c.JaCadastrados, c.EspecialidadesNovas,
            convites.Select(x => new ConviteDeQuemAtende(x.Usuario.Id, x.Usuario.Nome, x.Usuario.Email, x.Token, x.Usuario.ConviteExpiraEm!.Value)).ToList());
    }

    // ==================================================================== apoio
    private void Trilha(string acao, string alvo) => ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, acao, alvo);

    private static bool EmailValido(string email)
    {
        try { return Validacao.Email(email) == email && email.Contains('.'); }
        catch (RegraDeNegocioException) { return false; }
    }

    private static List<string> Especialidades(string? texto) => (texto ?? "").Split([',', ';', '|', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .DistinctBy(Chave).ToList();

    /// <summary>"30", "30 min" ou vazio (a padrão). Nulo = não é uma duração que a agenda aceite.</summary>
    private static int? Duracao(string? texto)
    {
        var limpo = SemAcento(texto ?? "").Replace("minutos", "").Replace("min", "").Trim();
        if (limpo.Length == 0) return DuracaoPadrao;
        return int.TryParse(limpo, NumberStyles.None, CultureInfo.InvariantCulture, out var m)
               && m is >= Profissional.DuracaoMinima and <= Profissional.DuracaoMaxima && m % 5 == 0 ? m : null;
    }

    private static string? Vazio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>A mesma chave do índice único (`nome_chave = lower(nome)`).</summary>
    private static string Chave(string nome) => nome.ToLowerInvariant();

    private static string SemAcento(string s) => new(s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
}
