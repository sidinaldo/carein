using System.Globalization;
using CareIn.Core;
using CareIn.Core.Agenda;
using CareIn.Core.Entidades;
using CareIn.Core.Planos;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>===================== OS LEMBRETES DA CLÍNICA =====================
///
/// A configuração (ligar, número, templates, faixa do dia) e o PLANEJAMENTO: os lembretes nascem na
/// transação da consulta, sempre — mesmo com os lembretes desligados. Quem decide se sai é a rodada,
/// na hora (`ProcessadorLembretes`): ligar os lembretes vale para as consultas já marcadas.
///
/// Os `Avisos` são o "o sistema avisa a clínica": sem número, número oficial sem liberação, template
/// faltando, não aprovado ou de outra conta. A tela mostra; o servidor decide.
/// ======================================================================</summary>
public sealed class ServicoLembretes(CareInDbContext db, IContextoClinica contexto, TimeProvider relogio,
    IDireitoWhatsappOficial direitos) : IServicoLembretes
{
    public async Task<ConfiguracaoLembretesDto> ObterAsync(CancellationToken ct) => await DtoAsync(await ConfiguracaoAsync(db, ct), ct);

    public async Task<ConfiguracaoLembretesDto> AlterarAsync(AlteracaoLembretes a, CancellationToken ct)
    {
        var inicio = Hora(a.JanelaInicio, "início");
        var fim = Hora(a.JanelaFim, "fim");
        if (inicio >= fim) throw new RegraDeNegocioException("O início do horário de envio vem antes do fim.");

        Conexao? conexao = null;
        if (a.ConexaoId is { } cid)
            conexao = await db.Conexoes.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid, ct)
                      ?? throw new NaoEncontradoException("Número de WhatsApp não encontrado.");
        foreach (var (id, nome) in new[] { (a.ModeloVesperaId, "da véspera"), (a.ModeloDuasHorasId, "de 2 horas antes") })
        {
            if (id is null) continue;
            var modelo = await db.ModelosMensagem.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, ct)
                         ?? throw new NaoEncontradoException("Modelo não encontrado.");
            if (conexao is null || modelo.WabaId != conexao.WabaId)
                throw new RegraDeNegocioException($"O modelo {nome} tem de ser da conta da Meta do número escolhido.");
            if (modelo.Categoria != CategoriaModelo.Utility)
                throw new RegraDeNegocioException($"O modelo {nome} tem de ser de utilidade: lembrete não é marketing.");
        }

        var agora = relogio.GetUtcNow().UtcDateTime;
        var cfg = await db.ConfiguracoesLembretes.FirstOrDefaultAsync(ct);
        if (cfg is null)
        {
            cfg = new ConfiguracaoLembretes { ClinicaId = contexto.ClinicaId };
            db.ConfiguracoesLembretes.Add(cfg);
        }
        var janelaMudou = cfg.JanelaInicio != inicio || cfg.JanelaFim != fim;
        cfg.Ativo = a.Ativo;
        cfg.VesperaAtivo = a.VesperaAtivo;
        cfg.DuasHorasAtivo = a.DuasHorasAtivo;
        cfg.ConexaoId = a.ConexaoId;
        cfg.ModeloVesperaId = a.ModeloVesperaId;
        cfg.ModeloDuasHorasId = a.ModeloDuasHorasId;
        cfg.JanelaInicio = inicio;
        cfg.JanelaFim = fim;
        cfg.AtualizadoEm = agora;
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId == 0 ? null : contexto.UsuarioId,
            AcoesTrilha.LembretesAlterados, a.Ativo ? "lembretes:ligados" : "lembretes:desligados");
        await db.SaveChangesAsync(ct);
        if (janelaMudou) await ReplanejarPendentesAsync(cfg, agora, ct);
        return await DtoAsync(cfg, ct);
    }

    // ==================================================================== planejamento
    /// <summary>Cria os lembretes da consulta nova (no mesmo `SaveChanges` de quem chama). Só os que
    /// ainda estão no futuro: consulta marcada para daqui a 3h não ganha o da véspera.</summary>
    internal static async Task PlanejarAsync(CareInDbContext db, Consulta c, string fuso, DateTime agoraUtc, CancellationToken ct)
    {
        var cfg = await ConfiguracaoAsync(db, ct);
        var inicioLocal = HorarioDaClinica.ParaLocal(c.Inicio, fuso);
        // Sem autorização, o lembrete já nasce descartado: a tela não promete o que não vai sair.
        var impedimento = TextosContatos.Impedimento(await db.Pacientes.AsNoTracking().Where(p => p.Id == c.PacienteId)
            .Select(p => p.AutorizacaoLembrete).FirstAsync(ct));
        if (c.ImportacaoAgendaId is { } i && !await db.ImportacoesAgenda.AnyAsync(x => x.Id == i && x.LiberadaEm != null, ct))
            impedimento ??= ImportacaoAgenda.LembreteParado;
        foreach (var tipo in new[] { TipoLembrete.D1, TipoLembrete.H2 })
        {
            if (AgendaDeLembretes.Planejar(tipo, inicioLocal, cfg.JanelaInicio, cfg.JanelaFim) is not { } local) continue;
            var utc = HorarioDaClinica.ParaUtc(local, fuso);
            if (utc <= agoraUtc) continue;
            db.Lembretes.Add(new Lembrete
            {
                ClinicaId = c.ClinicaId, ConsultaId = c.Id, Tipo = tipo, AgendadoPara = utc, ProximaTentativaEm = utc,
                Estado = impedimento is null ? EstadoLembrete.Pendente : EstadoLembrete.Descartado, Motivo = impedimento,
                CriadoEm = agoraUtc, AtualizadoEm = agoraUtc
            });
        }
    }

    /// <summary>O paciente autorizou: a autorização entra no histórico do número, e os lembretes das consultas
    /// futuras que só esperavam por ela voltam para a fila. Quem chama grava.</summary>
    internal static async Task AutorizarAsync(CareInDbContext db, long clinicaId, long? usuarioId, Paciente p, string? como, DateTime agora,
        CancellationToken ct)
    {
        var motivos = new[] { TextosContatos.Impedimento(AutorizacaoLembrete.SemAutorizacao), TextosContatos.Impedimento(AutorizacaoLembrete.Recusado) };
        p.AutorizacaoLembrete = AutorizacaoLembrete.Autorizado;
        p.AtualizadoEm = agora;
        db.ConsentimentosMensagem.Add(new ConsentimentoMensagem
        {
            ClinicaId = clinicaId, TelefoneChave = p.Telefone!, Acao = AcaoConsentimento.Autorizou, Motivo = como, UsuarioId = usuarioId, Quando = agora
        });
        var parados = await db.Lembretes.Where(l => l.Estado == EstadoLembrete.Descartado && motivos.Contains(l.Motivo) && l.AgendadoPara > agora
            && db.Consultas.Any(c => c.Id == l.ConsultaId && c.PacienteId == p.Id
                                     && (c.Estado == EstadoConsulta.Agendada || c.Estado == EstadoConsulta.Confirmada))).ToListAsync(ct);
        var daAgendaParada = await db.Consultas.Where(c => c.PacienteId == p.Id
            && db.ImportacoesAgenda.Any(i => i.Id == c.ImportacaoAgendaId && i.LiberadaEm == null)).Select(c => c.Id).ToListAsync(ct);
        foreach (var l in parados)
        {
            l.AtualizadoEm = agora;
            // Já pode receber, mas a agenda importada ainda espera o dono: troca o motivo e continua parado.
            if (daAgendaParada.Contains(l.ConsultaId))
            {
                l.Motivo = ImportacaoAgenda.LembreteParado;
                continue;
            }
            l.Estado = EstadoLembrete.Pendente;
            l.Motivo = null;
        }
    }

    /// <summary>A consulta saiu da agenda (cancelada, remarcada, faltou, atendida): o que ainda
    /// esperava não sai. A rodada também revalida — isto só deixa a fila e a tela em dia.</summary>
    internal static Task DescartarPendentesAsync(CareInDbContext db, long consultaId, string motivo, DateTime agoraUtc,
        CancellationToken ct) =>
        db.Lembretes.Where(l => l.ConsultaId == consultaId && l.Estado == EstadoLembrete.Pendente)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Estado, EstadoLembrete.Descartado)
                .SetProperty(l => l.Motivo, motivo).SetProperty(l => l.AtualizadoEm, agoraUtc), ct);

    internal static async Task<ConfiguracaoLembretes> ConfiguracaoAsync(CareInDbContext db, CancellationToken ct) =>
        await db.ConfiguracoesLembretes.AsNoTracking().FirstOrDefaultAsync(ct) ?? new ConfiguracaoLembretes();

    internal static async Task<IReadOnlyList<LembreteDto>> DaConsultaAsync(CareInDbContext db, long consultaId, string fuso,
        CancellationToken ct) =>
        (await db.Lembretes.AsNoTracking().Where(l => l.ConsultaId == consultaId).OrderBy(l => l.AgendadoPara).ToListAsync(ct))
        .Select(l => new LembreteDto(TextosLembrete.Tipo.Texto(l.Tipo),
            HorarioDaClinica.ParaLocal(l.AgendadoPara, fuso).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture),
            TextosLembrete.Estado.Texto(l.Estado), l.Motivo, l.Tentativas)).ToList();

    /// <summary>A faixa mudou: os pendentes de consultas futuras são replanejados (os que ainda não
    /// tentaram; quem está esperando nova tentativa segue a espera).</summary>
    private async Task ReplanejarPendentesAsync(ConfiguracaoLembretes cfg, DateTime agora, CancellationToken ct)
    {
        var fuso = await db.Clinicas.AsNoTracking().Select(c => c.FusoHorario).FirstAsync(ct);
        var pendentes = await db.Lembretes.Where(l => l.Estado == EstadoLembrete.Pendente && l.Tentativas == 0)
            .Join(db.Consultas, l => l.ConsultaId, c => c.Id, (l, c) => new { l, c.Inicio })
            .Where(x => x.Inicio > agora).ToListAsync(ct);
        foreach (var x in pendentes)
        {
            var local = AgendaDeLembretes.Planejar(x.l.Tipo, HorarioDaClinica.ParaLocal(x.Inicio, fuso), cfg.JanelaInicio, cfg.JanelaFim);
            if (local is null)
            {
                x.l.Estado = EstadoLembrete.Descartado;
                x.l.Motivo = "Fora do horário de envio da clínica.";
            }
            else
            {
                x.l.AgendadoPara = x.l.ProximaTentativaEm = HorarioDaClinica.ParaUtc(local.Value, fuso);
            }
            x.l.AtualizadoEm = agora;
        }
        await db.SaveChangesAsync(ct);
    }

    // ==================================================================== tela
    private async Task<ConfiguracaoLembretesDto> DtoAsync(ConfiguracaoLembretes cfg, CancellationToken ct)
    {
        var conexoes = await db.Conexoes.AsNoTracking().OrderBy(c => c.Nome).ToListAsync(ct);
        var modelos = await db.ModelosMensagem.AsNoTracking().Where(m => m.Categoria == CategoriaModelo.Utility)
            .OrderBy(m => m.Nome).ToListAsync(ct);
        var liberado = await direitos.LiberadoAsync(contexto.ClinicaId, ct);
        var situacao = await SituacaoAsync(db, contexto.ClinicaId, cfg, conexoes, liberado, relogio.GetUtcNow().UtcDateTime, ct);
        var avisos = new List<string>();
        if (cfg.Ativo)
        {
            var conexao = Escolhida(cfg, conexoes);
            if (conexao is null)
                avisos.Add(cfg.ConexaoId is null && conexoes.Count(c => c.Status == StatusConexao.Conectado) > 1
                    ? "Há mais de um número conectado: escolha por qual os lembretes saem."
                    : "Nenhum número de WhatsApp conectado: os lembretes não saem.");
            else if (SituacaoDoNumero.De(conexao, liberado) is { Envio: EnvioDoNumero.Nenhum, Codigo: not "so_recebe" } s)
                avisos.Add($"O número {conexao.Nome} não está enviando ({s.Causa}): os lembretes esperam ele voltar.");
            if (conexao?.Canal == CanalWhatsapp.CloudApi)
            {
                if (!liberado)
                    avisos.Add(OficialForaDoPlano.Motivo);
                foreach (var (ligado, id, nome) in new[]
                         {
                             (cfg.VesperaAtivo, cfg.ModeloVesperaId, "da véspera"), (cfg.DuasHorasAtivo, cfg.ModeloDuasHorasId, "de 2 horas antes")
                         })
                {
                    if (!ligado) continue;
                    var modelo = modelos.FirstOrDefault(m => m.Id == id);
                    if (modelo is null)
                        avisos.Add($"Sem modelo para o lembrete {nome}: no número oficial ele só sai se o paciente tiver escrito nas últimas 24 horas.");
                    else if (modelo.Status != StatusModelo.Aprovado)
                        avisos.Add($"O modelo do lembrete {nome} {SituacaoDoModelo(modelo)}: por enquanto, ele só sai para quem escreveu nas últimas 24 horas.");
                    else if (modelo.WabaId != conexao.WabaId)
                        avisos.Add($"O modelo do lembrete {nome} é de outra conta da Meta.");
                }
            }
        }
        return new ConfiguracaoLembretesDto(cfg.Ativo, cfg.VesperaAtivo, cfg.DuasHorasAtivo, cfg.ConexaoId, cfg.ModeloVesperaId,
            cfg.ModeloDuasHorasId, cfg.JanelaInicio.ToString("HH:mm", CultureInfo.InvariantCulture),
            cfg.JanelaFim.ToString("HH:mm", CultureInfo.InvariantCulture),
            conexoes.Select(c => new ConexaoParaLembrete(c.Id, c.Nome, TextosWhatsapp.Canal.Texto(c.Canal),
                    c.Status == StatusConexao.Conectado, SituacaoDoNumero.ParaTela(c, liberado)))
                .ToList(),
            modelos.Select(ParaTela).ToList(), avisos, situacao);
    }

    internal static ModeloParaLembrete ParaTela(ModeloMensagem m)
    {
        var (rotulo, tom) = RevisaoModelo.Rotulo(m.Status);
        return new ModeloParaLembrete(m.Id, m.ConexaoId, m.Nome, TextosWhatsapp.StatusModelo.Texto(m.Status), m.Corpo, rotulo, tom, PreenchedorModelo.NomeLegivel(m.Nome));
    }

    /// <summary>Por que o modelo ainda não vale, para completar "O modelo … ".</summary>
    internal static string SituacaoDoModelo(ModeloMensagem m) => m.Status switch
    {
        StatusModelo.Enviado => "está em análise na Meta",
        StatusModelo.Rejeitado => "foi reprovado pela Meta",
        _ => "ainda é um rascunho"
    };

    /// <summary>O estado efetivo dos lembretes: a mesma resposta aqui, no menu da Clínica e no Plano.</summary>
    internal static async Task<SituacaoEnvioDto> SituacaoAsync(CareInDbContext db, long clinicaId, ConfiguracaoLembretes cfg,
        IReadOnlyList<Conexao> conexoes, bool liberado, DateTime agora, CancellationToken ct)
    {
        var ids = new[] { cfg.VesperaAtivo ? cfg.ModeloVesperaId : null, cfg.DuasHorasAtivo ? cfg.ModeloDuasHorasId : null };
        var usados = await db.ModelosMensagem.AsNoTracking().Where(m => ids.Contains(m.Id)).ToListAsync(ct);
        var modelos = new List<ModeloMensagem?>();
        if (cfg.VesperaAtivo) modelos.Add(usados.FirstOrDefault(m => m.Id == cfg.ModeloVesperaId));
        if (cfg.DuasHorasAtivo) modelos.Add(usados.FirstOrDefault(m => m.Id == cfg.ModeloDuasHorasId));
        return SituacaoDoEnvio.De(SituacaoDoEnvio.Lembretes, cfg.Ativo,
            await PlanoEnviaAsync(db, clinicaId, agora, ct), Escolhida(cfg, conexoes), PrecisaEscolher(cfg.ConexaoId, conexoes),
            liberado, modelos);
    }

    internal static async Task<bool> PlanoEnviaAsync(CareInDbContext db, long clinicaId, DateTime agora, CancellationToken ct)
    {
        var (assinatura, _) = await LeituraDoPlano.DaClinicaAsync(db, clinicaId, ct);
        return VigenciaDoPlano.EnviaAutomatico(VigenciaDoPlano.Estado(assinatura, agora));
    }

    internal static bool PrecisaEscolher(long? conexaoId, IReadOnlyList<Conexao> conexoes) =>
        conexaoId is null && conexoes.Count(c => c.Status == StatusConexao.Conectado) > 1;

    /// <summary>A escolhida, ou — sem escolha — a única conectada. Mesma regra da rodada.</summary>
    internal static Conexao? Escolhida(ConfiguracaoLembretes cfg, IReadOnlyList<Conexao> conexoes) =>
        Escolhida(cfg.ConexaoId, conexoes);

    internal static Conexao? Escolhida(long? conexaoId, IReadOnlyList<Conexao> conexoes)
    {
        if (conexaoId is { } id) return conexoes.FirstOrDefault(c => c.Id == id);
        var conectadas = conexoes.Where(c => c.Status == StatusConexao.Conectado).ToList();
        return conectadas.Count == 1 ? conectadas[0] : null;
    }

    private static TimeOnly Hora(string? texto, string qual) =>
        TimeOnly.TryParseExact(texto?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var h)
            ? h : throw new RegraDeNegocioException($"Hora de {qual} do envio inválida. Use HH:mm.");
}
