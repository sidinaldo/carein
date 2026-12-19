using System.Globalization;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Infra.Servicos;

/// <summary>===================== PACIENTES =====================
///
/// Busca rápida da recepção (nome sem acento, ou pedaço do telefone, ou CPF), cadastro completo e
/// a ficha. Tudo pela clínica do token: o mesmo telefone em duas clínicas são dois pacientes, e um id
/// de outra clínica é 404. Nada clínico aqui (Fase 4).
/// ======================================================================</summary>
public sealed class ServicoPacientes(CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, LeitorDeAgenda leitor)
    : IServicoPacientes
{
    public const int MaxResultados = 30;
    private const int UltimasConsultas = 10;
    /// <summary>A "próxima consulta" da lista: o que ainda vai acontecer ou está acontecendo.</summary>
    private static readonly EstadoConsulta[] EstadosMarcados =
        [EstadoConsulta.Solicitada, EstadoConsulta.Agendada, EstadoConsulta.Confirmada, EstadoConsulta.Aguardando, EstadoConsulta.EmAtendimento];

    // ==================================================================== busca
    public async Task<IReadOnlyList<PacienteResumo>> BuscarAsync(string? busca, bool incluirInativos, CancellationToken ct, string? filtro = null)
    {
        if (filtro is not (null or "" or "hoje" or "faltosos"))
            throw new RegraDeNegocioException("Filtro desconhecido: use hoje ou faltosos.");
        var q = db.Pacientes.AsNoTracking();
        if (filtro == "faltosos") q = q.Where(p => db.Consultas.Any(c => c.PacienteId == p.Id && c.Estado == EstadoConsulta.Faltou));
        if (!incluirInativos) q = q.Where(p => p.Ativo);

        var termo = busca?.Trim() ?? "";
        if (termo.Length > 0)
        {
            var digitos = new string(termo.Where(char.IsAsciiDigit).ToArray());
            if (digitos.Length >= 4 && digitos.Length * 2 >= termo.Count(c => !char.IsWhiteSpace(c)))
            {
                // Telefone (pedaço, ou o número inteiro com/sem o nono dígito) ou CPF.
                var chave = CanonicalizadorTelefone.EhValido(digitos) ? CanonicalizadorTelefone.Chave(digitos) : null;
                q = q.Where(p => (p.Telefone != null && (p.Telefone.Contains(digitos) || p.Telefone == chave)) || p.Cpf == digitos);
            }
            else
            {
                var padrao = "%" + termo.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
                q = q.Where(p => EF.Functions.ILike(EF.Functions.Unaccent(p.Nome), EF.Functions.Unaccent(padrao)));
            }
        }

        // Sem busca, a lista abre com quem ainda vem HOJE (na ordem do horário) e depois o resto em ordem
        // alfabética. Quem já foi atendido ou faltou hoje não está "vindo": fica no lugar dele.
        var fuso = await leitor.FusoAsync(ct);
        var agora = relogio.GetUtcNow().UtcDateTime;
        var hojeLocal = HorarioDaClinica.ParaLocal(agora, fuso).Date;
        var (iniHoje, fimHoje) = (HorarioDaClinica.ParaUtc(hojeLocal, fuso), HorarioDaClinica.ParaUtc(hojeLocal.AddDays(1), fuso));
        var deHoje = await db.Consultas.AsNoTracking()
            .Where(c => c.Inicio >= iniHoje && c.Inicio < fimHoje && c.Fim > agora && EstadosMarcados.Contains(c.Estado))
            .OrderBy(c => c.Inicio).Select(c => c.PacienteId).ToListAsync(ct);
        var hoje = deHoje.Distinct().ToList();
        if (filtro == "hoje") q = q.Where(p => hoje.Contains(p.Id));

        var lista = await q.OrderBy(p => p.Nome).ThenBy(p => p.Id).Take(MaxResultados).ToListAsync(ct);
        if (termo.Length == 0 && hoje.Count > 0 && filtro != "faltosos")
        {
            var faltando = hoje.Where(id => lista.All(p => p.Id != id)).ToList();
            var extras = faltando.Count == 0 ? [] : await db.Pacientes.AsNoTracking()
                .Where(p => faltando.Contains(p.Id) && (incluirInativos || p.Ativo)).ToListAsync(ct);
            var todos = lista.Concat(extras).ToList();
            lista = hoje.Select(id => todos.FirstOrDefault(p => p.Id == id)).Where(p => p is not null).Select(p => p!)
                .Concat(todos.Where(p => !hoje.Contains(p.Id))).ToList();
        }

        var ids = lista.Select(p => p.Id).ToList();
        var proximas = await db.Consultas.AsNoTracking()
            .Where(c => ids.Contains(c.PacienteId) && c.Fim > agora && EstadosMarcados.Contains(c.Estado))
            .Join(db.Profissionais, c => c.ProfissionalId, x => x.Id, (c, x) => new { c.PacienteId, c.Inicio, Prof = x.Nome })
            .ToListAsync(ct);
        var proxima = proximas.GroupBy(x => x.PacienteId).ToDictionary(g => g.Key, g => g.MinBy(x => x.Inicio)!);
        var faltas = await db.Consultas.AsNoTracking().Where(c => ids.Contains(c.PacienteId) && c.Estado == EstadoConsulta.Faltou)
            .GroupBy(c => c.PacienteId).Select(g => new { g.Key, Total = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Total, ct);
        // Faltosos: quem mais faltou primeiro.
        if (filtro == "faltosos") lista = lista.OrderByDescending(p => faltas.GetValueOrDefault(p.Id)).ThenBy(p => p.Nome).ToList();
        return lista.Select(p =>
        {
            var px = proxima.GetValueOrDefault(p.Id);
            return new PacienteResumo(p.Id, p.Nome, Fone(p.Telefone), DataTexto(p.DataNascimento), p.Ativo,
                px is null ? null : HorarioDaClinica.ParaLocal(px.Inicio, fuso).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture),
                px?.Prof, faltas.GetValueOrDefault(p.Id), hoje.Contains(p.Id));
        }).ToList();
    }

    // ==================================================================== ficha
    public async Task<PacienteDetalhe> ObterAsync(long id, CancellationToken ct)
    {
        var p = await db.Pacientes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        var fuso = await leitor.FusoAsync(ct);
        var agora = relogio.GetUtcNow().UtcDateTime;

        var base_ = db.Consultas.AsNoTracking().Where(c => c.PacienteId == id)
            .Join(db.Profissionais, c => c.ProfissionalId, x => x.Id, (c, x) => new { c.Id, c.Inicio, c.Estado, c.Encaixe, Prof = x.Nome });
        var futuras = await base_.Where(c => c.Inicio >= agora).OrderBy(c => c.Inicio).ToListAsync(ct);
        var passadas = await base_.Where(c => c.Inicio < agora).OrderByDescending(c => c.Inicio).Take(UltimasConsultas).ToListAsync(ct);
        var consultas = futuras.Concat(passadas).Select(c => new ConsultaDoPaciente(c.Id,
            HorarioDaClinica.ParaLocal(c.Inicio, fuso).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture),
            c.Prof, TextosConsulta.Estado.Texto(c.Estado), c.Encaixe)).ToList();

        // A conversa é da recepção (decisão da Fase 1): quem não atende conversas não vê nem que existe.
        List<ConversaDoPaciente>? conversas = null;
        if (contexto.Pode(Permissao.AtenderConversas))
            conversas = p.Telefone is null ? [] : await db.Conversas.AsNoTracking().Where(c => c.TelefoneChave == p.Telefone)
                .Join(db.Conexoes, c => c.ConexaoId, x => x.Id, (c, x) => new { c.Id, x.Nome, c.UltimaMensagemEm })
                .OrderByDescending(c => c.UltimaMensagemEm)
                .Select(c => new ConversaDoPaciente(c.Id, c.Nome, c.UltimaMensagemEm)).ToListAsync(ct);

        return new PacienteDetalhe(Dto(p, fuso), consultas, conversas);
    }

    // ==================================================================== cadastro
    public async Task<PacienteDto> CriarAsync(DadosPaciente d, CancellationToken ct)
    {
        var p = new Paciente { CriadoEm = Agora(), AtualizadoEm = Agora() };
        Aplicar(p, d);
        db.Pacientes.Add(p);
        await SalvarAsync(ct);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.PacienteCriado, $"paciente:{p.Id}");
        await db.SaveChangesAsync(ct);
        return Dto(p, await leitor.FusoAsync(ct));
    }

    public async Task<PacienteDto> AlterarAsync(long id, DadosPaciente d, CancellationToken ct)
    {
        var p = await db.Pacientes.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        Aplicar(p, d);
        if (d.Ativo is { } ativo) p.Ativo = ativo;
        p.AtualizadoEm = Agora();
        // Sem os dados na trilha (só quem e qual paciente): a trilha não é cópia do cadastro.
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.PacienteAlterado, $"paciente:{p.Id}");
        await SalvarAsync(ct);
        return Dto(p, await leitor.FusoAsync(ct));
    }

    private void Aplicar(Paciente p, DadosPaciente d)
    {
        p.Nome = NomeDoPaciente(d.Nome);
        p.Telefone = Telefone(d.Telefone);
        p.Email = string.IsNullOrWhiteSpace(d.Email) ? null : Validacao.Email(d.Email);
        p.DataNascimento = Nascimento(d.DataNascimento);
        p.Cpf = Cpf(d.Cpf);
        var obs = d.Observacao?.Trim();
        if (obs?.Length > Paciente.MaxObservacao)
            throw new RegraDeNegocioException($"A observação passa de {Paciente.MaxObservacao} caracteres.");
        p.Observacao = string.IsNullOrEmpty(obs) ? null : obs;
    }

    private async Task SalvarAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            throw new RegraDeNegocioException(pg.ConstraintName == "uq_pacientes_cpf"
                ? "Já há um paciente com este CPF."
                : "Já há um paciente com este nome e este telefone.", conflito: true);
        }
    }

    // ==================================================================== regras de entrada (também da marcação)
    internal static string NomeDoPaciente(string? nome)
    {
        var n = Validacao.Nome(nome, "nome do paciente");
        return string.Join(' ', n.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Na chave da conversa do WhatsApp, ou nulo. Lixo falha alto: número que não casa com
    /// mensagem nenhuma é o defeito mais caro e mais silencioso deste desenho.</summary>
    internal static string? Telefone(string? telefone)
    {
        if (string.IsNullOrWhiteSpace(telefone)) return null;
        if (!CanonicalizadorTelefone.EhValido(telefone))
            throw new RegraDeNegocioException("Telefone inválido. Use DDD e número, como (84) 98888-7777.");
        return CanonicalizadorTelefone.Chave(telefone);
    }

    internal static string? Cpf(string? cpf)
    {
        if (string.IsNullOrWhiteSpace(cpf)) return null;
        var d = new string(cpf.Where(char.IsAsciiDigit).ToArray());
        if (d.Length != 11 || d.Distinct().Count() == 1 || Dv(d, 9) != d[9] - '0' || Dv(d, 10) != d[10] - '0')
            throw new RegraDeNegocioException("CPF inválido.");
        return d;

        static int Dv(string d, int n)
        {
            var soma = 0;
            for (var i = 0; i < n; i++) soma += (d[i] - '0') * (n + 1 - i);
            var resto = soma % 11;
            return resto < 2 ? 0 : 11 - resto;
        }
    }

    private DateOnly? Nascimento(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        if (!DateOnly.TryParseExact(texto.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            throw new RegraDeNegocioException("Data de nascimento inválida. Use AAAA-MM-DD.");
        if (d > DateOnly.FromDateTime(Agora()) || d.Year < 1900) throw new RegraDeNegocioException("Data de nascimento fora do possível.");
        return d;
    }

    // ==================================================================== apoio
    private static PacienteDto Dto(Paciente p, string fuso) => new(p.Id, p.Nome, Fone(p.Telefone), p.Email,
        DataTexto(p.DataNascimento), p.Cpf is { } c ? $"{c[..3]}.{c[3..6]}.{c[6..9]}-{c[9..]}" : null, p.Observacao, p.Ativo,
        HorarioDaClinica.ParaLocal(p.CriadoEm, fuso).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture));

    private static string? Fone(string? t) => t is null ? null : CanonicalizadorTelefone.Formatar(t);
    private static string? DataTexto(DateOnly? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private DateTime Agora() => relogio.GetUtcNow().UtcDateTime;
}
