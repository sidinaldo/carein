using System.Globalization;
using CareIn.Core;
using CareIn.Core.Agenda;
using CareIn.Core.Entidades;
using CareIn.Core.Implantacao;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>===================== A TELA GUIADA E A CONSULTA DE TESTE =====================
/// A consulta de teste passa pela marcação de verdade (mesma reserva, mesmos lembretes), com o WhatsApp de
/// quem está implantando: é a prova de que a clínica está pronta. O que a separa das outras é o paciente
/// (`Paciente.Teste`), então métrica, lista de espera e exclusão olham um lugar só.
/// ==================================================================================</summary>
public sealed class ServicoGuiaImplantacao(CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, LeitorDeAgenda leitor,
    IServicoHorarios horarios, ServicoConsultas consultas, IDireitoWhatsappOficial direitos, IAvisosAoVivo avisos) : IServicoGuiaImplantacao
{
    /// <summary>Até quantos dias à frente se procura o primeiro horário livre para o teste.</summary>
    public const int DiasDeBusca = 21;

    public async Task<GuiaDaImplantacao> GuiaAsync(CancellationToken ct)
    {
        var clinica = await db.Clinicas.AsNoTracking().Select(c => new { c.Telefone, c.Tipo }).FirstOrDefaultAsync(ct);
        var andamento = (await LeituraDaImplantacao.DasClinicasAsync(db, [contexto.ClinicaId], ct)).GetValueOrDefault(contexto.ClinicaId)
                        ?? throw new NaoEncontradoException();
        var profissionais = await db.Profissionais.AsNoTracking().Where(p => p.Ativo).OrderBy(p => p.Nome)
            .Select(p => new ProfissionalNoGuia(p.Id, p.Nome, db.GradeTurnos.Any(g => g.ProfissionalId == p.Id))).ToListAsync(ct);
        var conexoes = await db.Conexoes.AsNoTracking().OrderBy(c => c.Nome).ToListAsync(ct);
        var conectada = conexoes.FirstOrDefault(c => c.Status == StatusConexao.Conectado && c.ProblemaConferencia == null);
        return new GuiaDaImplantacao(andamento.Passos, andamento.Concluido, clinica?.Telefone,
            await ServicoQuemAtende.LimiteAsync(db, contexto.ClinicaId, ct), profissionais,
            new WhatsappNoGuia(conectada is not null, conectada?.Nome, await LembretesAsync(conexoes, ct)), await TesteAsync(ct),
            clinica?.Tipo is { } tipo ? ModelosDeClinica.Nome(tipo) : null);
    }

    /// <summary>A mesma situação das outras telas, mais o que só o teste precisa: o lembrete da véspera
    /// ligado, e o caminho para ligar quando está desligado.</summary>
    private async Task<SituacaoEnvioDto> LembretesAsync(IReadOnlyList<Conexao> conexoes, CancellationToken ct)
    {
        const string Rota = "/clinica?aba=lembretes";
        var cfg = await ServicoLembretes.ConfiguracaoAsync(db, ct);
        if (!cfg.Ativo || !cfg.VesperaAtivo)
        {
            var causa = cfg.Ativo ? "o lembrete da véspera está desligado" : "os lembretes estão desligados";
            var texto = cfg.Ativo ? "Lembrete da véspera desligado" : "Lembretes desligados";
            return new(SituacaoDoEnvio.Desligado, SituacaoNaMeta.TomAtencao, texto, texto, causa, "Ligar os lembretes", Rota);
        }
        return await ServicoLembretes.SituacaoAsync(db, contexto.ClinicaId, cfg, conexoes, await direitos.LiberadoAsync(contexto.ClinicaId, ct), Agora, ct);
    }

    // ==================================================================== marcar
    public async Task<ConsultaDeTesteDto> MarcarTesteAsync(NovaConsultaDeTeste nova, CancellationToken ct)
    {
        var telefone = ServicoPacientes.Telefone(nova.Telefone)
                       ?? throw new RegraDeNegocioException("Informe o seu WhatsApp com DDD: é nele que o lembrete de teste chega.");
        if (nova.EnviarLembrete)
        {
            var situacao = await LembretesAsync(await db.Conexoes.AsNoTracking().ToListAsync(ct), ct);
            if (situacao.Codigo is SituacaoDoEnvio.Desligado or SituacaoDoEnvio.NaoEnvia)
                throw new RegraDeNegocioException("O lembrete de teste não sairia agora: " + (situacao.Causa ?? situacao.Texto) + ".", conflito: true);
        }
        var (profissionalId, inicio) = await PrimeiroHorarioAsync(nova.ProfissionalId, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(7302, {(int)contexto.ClinicaId})", ct);
        if (await db.Pacientes.AnyAsync(p => p.Teste, ct))
            throw new RegraDeNegocioException("Já existe uma consulta de teste. Apague a atual para marcar outra.", conflito: true);
        var agora = Agora;
        var paciente = await db.Pacientes.FirstOrDefaultAsync(p => p.Telefone == telefone && p.Nome == Paciente.NomeDeTeste, ct);
        if (paciente is not null)
            throw new RegraDeNegocioException($"Já há um paciente chamado \"{Paciente.NomeDeTeste}\" com este WhatsApp. Renomeie esse cadastro ou use outro número.", conflito: true);
        paciente = new Paciente { Nome = Paciente.NomeDeTeste, Telefone = telefone, Teste = true, CriadoEm = agora, AtualizadoEm = agora };
        db.Pacientes.Add(paciente);
        (await db.Clinicas.FirstAsync(ct)).TelefoneDeTeste = telefone;
        await db.SaveChangesAsync(ct);

        var consulta = await consultas.MarcarNaTransacaoAsync(new NovaConsulta(profissionalId, paciente.Id, null, null, inicio,
            "Consulta de teste da implantação.", false, null), ct);
        if (nova.EnviarLembrete)
        {
            // O da véspera sai na próxima rodada, em vez de esperar a véspera.
            var lembrete = await db.Lembretes.FirstOrDefaultAsync(l => l.ConsultaId == consulta.Id && l.Tipo == TipoLembrete.D1, ct);
            if (lembrete is null) db.Lembretes.Add(lembrete = new Lembrete { ConsultaId = consulta.Id, Tipo = TipoLembrete.D1, CriadoEm = agora });
            lembrete.AgendadoPara = lembrete.ProximaTentativaEm = lembrete.AtualizadoEm = agora;
        }
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.ConsultaDeTesteMarcada, $"consulta:{consulta.Id}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await avisos.AgendaMudouAsync(contexto.ClinicaId, profissionalId);
        return (await TesteAsync(ct))!;
    }

    /// <summary>O primeiro horário livre de amanhã em diante: o lembrete sai antes da consulta, como na vida real.</summary>
    private async Task<(long ProfissionalId, string Inicio)> PrimeiroHorarioAsync(long? escolhido, CancellationToken ct)
    {
        var ids = escolhido is { } id ? [id]
            : await db.Profissionais.AsNoTracking().Where(p => p.Ativo).OrderBy(p => p.Nome).Select(p => p.Id).ToListAsync(ct);
        if (ids.Count == 0) throw new RegraDeNegocioException("Cadastre quem atende antes de marcar a consulta de teste.");
        var amanha = DateOnly.FromDateTime(HorarioDaClinica.ParaLocal(Agora, await leitor.FusoAsync(ct))).AddDays(1);
        (long, string)? melhor = null;
        foreach (var p in ids)
        {
            var oferta = await horarios.HorariosAsync(p, null, Texto(amanha), Texto(amanha.AddDays(DiasDeBusca - 1)), ct);
            var dia = oferta.Dias.FirstOrDefault(d => d.Horarios.Count > 0);
            if (dia is null) continue;
            var inicio = $"{dia.Data}T{dia.Horarios[0].Inicio}";
            if (melhor is null || string.CompareOrdinal(inicio, melhor.Value.Item2) < 0) melhor = (p, inicio);
        }
        return melhor ?? throw new RegraDeNegocioException($"Não há horário livre nos próximos {DiasDeBusca} dias. Monte os horários de quem atende e tente de novo.", conflito: true);
    }

    // ==================================================================== ler e apagar
    private async Task<ConsultaDeTesteDto?> TesteAsync(CancellationToken ct)
    {
        var x = await (from c in db.Consultas.AsNoTracking()
                       join p in db.Pacientes on c.PacienteId equals p.Id
                       join prof in db.Profissionais on c.ProfissionalId equals prof.Id
                       where p.Teste
                       orderby c.Id descending
                       select new { c, p.Telefone, Profissional = prof.Nome }).FirstOrDefaultAsync(ct);
        if (x is null) return null;
        var fuso = await leitor.FusoAsync(ct);
        var lembretes = await ServicoLembretes.DaConsultaAsync(db, x.c.Id, fuso, ct);
        return new ConsultaDeTesteDto(x.c.Id, HorarioDaClinica.ParaLocal(x.c.Inicio, fuso).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture),
            x.Profissional, x.Telefone is { } t ? CanonicalizadorTelefone.Formatar(t) : null, EstadosDaConsulta.Nome(x.c.Estado),
            lembretes.FirstOrDefault(l => l.Tipo == TextosLembrete.Tipo.Texto(TipoLembrete.D1)));
    }

    /// <summary>Apaga o paciente de teste e TUDO o que é da agenda dele. A conversa do WhatsApp fica: ela é do
    /// número de quem testou, e pode ter mensagem de verdade.</summary>
    public async Task ApagarTesteAsync(CancellationToken ct)
    {
        var paciente = await db.Pacientes.AsNoTracking().FirstOrDefaultAsync(p => p.Teste, ct)
                       ?? throw new NaoEncontradoException("Não há consulta de teste para apagar.");
        if (await db.RegistrosClinicos.AnyAsync(r => r.PacienteId == paciente.Id, ct) || await db.DocumentosClinicos.AnyAsync(d => d.PacienteId == paciente.Id, ct))
            throw new RegraDeNegocioException("O paciente de teste tem registro no prontuário, e prontuário não se apaga. Ele continua fora das métricas.", conflito: true);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var ids = await db.Consultas.Where(c => c.PacienteId == paciente.Id).Select(c => c.Id).ToListAsync(ct);
        var profissionais = await db.Consultas.Where(c => c.PacienteId == paciente.Id).Select(c => c.ProfissionalId).Distinct().ToListAsync(ct);
        await db.RespostasPaciente.Where(r => r.ConsultaId != null && ids.Contains(r.ConsultaId.Value))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ConsultaId, (long?)null), ct);
        await db.ListaEspera.Where(e => e.PacienteId == paciente.Id).ExecuteDeleteAsync(ct);
        await db.LinksRemarcacao.Where(l => ids.Contains(l.ConsultaId)).ExecuteDeleteAsync(ct);
        await db.Lembretes.Where(l => ids.Contains(l.ConsultaId)).ExecuteDeleteAsync(ct);
        await db.ConsultasEventos.Where(e => ids.Contains(e.ConsultaId)).ExecuteDeleteAsync(ct);
        // A remarcada aponta para a original: tudo num DELETE só, e o banco confere as chaves no fim dele.
        await db.Consultas.Where(c => ids.Contains(c.Id)).ExecuteDeleteAsync(ct);
        await db.SolicitacoesTitular.Where(s => s.PacienteId == paciente.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.PacienteId, (long?)null), ct);
        await db.Pacientes.Where(p => p.Id == paciente.Id).ExecuteDeleteAsync(ct);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, AcoesTrilha.ConsultaDeTesteApagada, $"consultas:{ids.Count}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        foreach (var p in profissionais) await avisos.AgendaMudouAsync(contexto.ClinicaId, p);
    }

    private DateTime Agora => relogio.GetUtcNow().UtcDateTime;
    private static string Texto(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
