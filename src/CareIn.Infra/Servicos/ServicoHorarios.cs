using System.Globalization;
using CareIn.Core.Agenda;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>===================== OFERTA DE HORÁRIOS =====================
///
/// Carrega (via `LeitorDeAgenda`) e entrega ao motor puro. "Agora" vem do relógio, convertido para a
/// hora da clínica; antecedência vem da clínica; duração vem do tipo de consulta (ou a padrão do
/// profissional). As consultas que já ocupam o profissional entram com a reserva (bloco 5).
/// ======================================================================</summary>
public sealed class ServicoHorarios(CareInDbContext db, LeitorDeAgenda leitor, TimeProvider relogio) : IServicoHorarios
{
    public const int MaxDias = 31;

    public async Task<OfertaDeHorarios> HorariosAsync(long profissionalId, long? tipoConsultaId, string de, string? ate, CancellationToken ct)
    {
        var (duracao, antecedencia, fuso) = await ParametrosAsync(profissionalId, tipoConsultaId, ct);
        var inicio = Data(de);
        var fim = ate is null ? inicio : Data(ate);
        if (fim < inicio) throw new RegraDeNegocioException("O fim do período vem antes do início.");
        if (fim.DayNumber - inicio.DayNumber >= MaxDias) throw new RegraDeNegocioException($"No máximo {MaxDias} dias por consulta.");

        var agora = HorarioDaClinica.ParaLocal(relogio.GetUtcNow().UtcDateTime, fuso);
        var dias = await leitor.DiasAsync(profissionalId, inicio, fim, fuso, ct);
        var ocupados = await OcupadosAsync(profissionalId, inicio, fim, fuso, ct);
        return new OfertaDeHorarios(profissionalId, duracao, antecedencia, dias.Select(d => new HorariosDoDia(
                Texto(d.Data),
                MotorDeSlots.Horarios(d.Livre, ocupados, duracao, agora, antecedencia).Select(Horario).ToList()))
            .ToList());
    }

    public async Task<ConferenciaDeHorario> ConferirAsync(long profissionalId, long? tipoConsultaId, string inicio, CancellationToken ct)
    {
        var (duracao, antecedencia, fuso) = await ParametrosAsync(profissionalId, tipoConsultaId, ct);
        if (!DateTime.TryParseExact(inicio?.Trim(), "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var comeco))
            throw new RegraDeNegocioException("Início inválido. Use AAAA-MM-DDTHH:mm.");
        var pedido = new IntervaloLocal(comeco, comeco.AddMinutes(duracao));
        var dia = DateOnly.FromDateTime(comeco);
        var d = (await leitor.DiasAsync(profissionalId, dia, dia, fuso, ct))[0];
        var agora = HorarioDaClinica.ParaLocal(relogio.GetUtcNow().UtcDateTime, fuso);
        var conflitos = MotorDeSlots.Conflitos(pedido, d.Turnos, d.Feriado is not null, d.Bloqueios,
            await OcupadosAsync(profissionalId, dia, dia, fuso, ct), agora, antecedencia);
        return new ConferenciaDeHorario(conflitos.Count == 0,
            conflitos.Select(c => new ConflitoDto(Nome(c.Motivo), Descricao(c.Motivo, d.Feriado), c.Com is { } i ? Horario(i) : null)).ToList());
    }

    /// <summary>As consultas que ocupam o profissional. Ainda não há consulta (a reserva é o bloco 5):
    /// por ora, nada ocupa.</summary>
    private static Task<IReadOnlyList<IntervaloLocal>> OcupadosAsync(long profissionalId, DateOnly de, DateOnly ate, string fuso, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<IntervaloLocal>>([]);

    private async Task<(int Duracao, int Antecedencia, string Fuso)> ParametrosAsync(long profissionalId, long? tipoConsultaId, CancellationToken ct)
    {
        var prof = await db.Profissionais.AsNoTracking().Where(p => p.Id == profissionalId)
            .Select(p => new { p.DuracaoPadraoMinutos, p.Ativo }).FirstOrDefaultAsync(ct)
            ?? throw new NaoEncontradoException("Profissional não encontrado.");
        if (!prof.Ativo) throw new RegraDeNegocioException("Profissional desativado não recebe marcação.", conflito: true);
        var duracao = prof.DuracaoPadraoMinutos;
        if (tipoConsultaId is { } tid)
        {
            var tipo = await db.TiposConsulta.AsNoTracking().Where(t => t.Id == tid)
                .Select(t => new { t.DuracaoMinutos, t.Ativo }).FirstOrDefaultAsync(ct)
                ?? throw new NaoEncontradoException("Tipo de consulta não encontrado.");
            if (!tipo.Ativo) throw new RegraDeNegocioException("Tipo de consulta desativado.", conflito: true);
            duracao = tipo.DuracaoMinutos;
        }
        var clinica = await db.Clinicas.AsNoTracking().Select(c => new { c.FusoHorario, c.AntecedenciaMinimaMinutos })
            .FirstOrDefaultAsync(ct) ?? throw new NaoEncontradoException();
        return (duracao, clinica.AntecedenciaMinimaMinutos, clinica.FusoHorario);
    }

    private static string Nome(MotivoConflito m) => m switch
    {
        MotivoConflito.ForaDaGrade => "fora_da_grade", MotivoConflito.Bloqueado => "bloqueado", MotivoConflito.Feriado => "feriado",
        MotivoConflito.Ocupado => "ocupado", MotivoConflito.Passado => "passado", _ => "antecedencia"
    };

    private static string Descricao(MotivoConflito m, string? feriado) => m switch
    {
        MotivoConflito.ForaDaGrade => "Fora do horário de atendimento do profissional.",
        MotivoConflito.Bloqueado => "Cai num bloqueio.",
        MotivoConflito.Feriado => $"Feriado: {feriado}.",
        MotivoConflito.Ocupado => "Já há consulta nesse horário.",
        MotivoConflito.Passado => "O horário já passou.",
        _ => "Abaixo da antecedência mínima da clínica."
    };

    private static DateOnly Data(string? texto) =>
        DateOnly.TryParseExact(texto?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d : throw new RegraDeNegocioException("Data inválida. Use AAAA-MM-DD.");

    private static string Texto(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static Horario Horario(IntervaloLocal i) =>
        new(i.Inicio.ToString("HH:mm", CultureInfo.InvariantCulture), i.Fim.ToString("HH:mm", CultureInfo.InvariantCulture));
}
