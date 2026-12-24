using System.Globalization;
using CareIn.Core;
using CareIn.Core.Confirmacao;
using CareIn.Core.Entidades;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Core.Texto;
using CareIn.Core.Whatsapp;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CareIn.Infra.Servicos;

/// <summary>O que a resposta do paciente à oferta deu: o texto que volta na conversa e, se ficou com
/// a vaga, a consulta nova.</summary>
public sealed record DesfechoOferta(string Resposta, long? ConsultaId);

/// <summary>===================== A LISTA DE ESPERA =====================
///
///   • A VAGA nasce na transação do cancelamento ou da remarcação (qualquer canal: recepção, portal,
///     WhatsApp), com a lista ligada e o horário a mais de 1 hora (`AntecedenciaMinima`).
///   • A RODADA (por clínica, sob uma trava do Postgres) vence as ofertas sem resposta, fecha as vagas
///     que deixaram de servir (ocupadas por outro caminho, ou perto demais) e oferece cada vaga aberta
///     ao PRIMEIRO da fila que combina: mesmo profissional ou especialidade dele, dia da semana e
///     turno, sem consulta no mesmo horário, sem ter recebido esta vaga antes.
///   • A OFERTA sai pela automática (QR = texto; oficial = janela de 24h ou o template da lista). Não
///     saiu = "ligar" para a recepção, e a vaga segue para o próximo. Uma oferta em aberto por vaga.
///   • ACEITAR reserva pela mesma `ServicoConsultas` (mesma trava, mesma constraint): se alguém ocupou
///     antes, o paciente fica sabendo e continua na lista. Recusar mantém o lugar; sair tira.
/// ======================================================================</summary>
public sealed class ServicoListaEspera(
    CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, IDireitoWhatsappOficial direitos,
    EnviadorMensagem enviador, ServicoConsultas consultas, IServiceScopeFactory escopos, ILogger<ServicoListaEspera> log)
    : IServicoListaEspera
{
    /// <summary>Vaga mais perto do que isto não é oferecida: não dá tempo de o paciente se organizar.</summary>
    public static readonly TimeSpan AntecedenciaMinima = TimeSpan.FromHours(1);

    /// <summary>O prazo da oferta acaba, no máximo, 30 minutos antes do horário.</summary>
    public static readonly TimeSpan FolgaDoPrazo = TimeSpan.FromMinutes(30);

    /// <summary>Depois do prazo, a conversa ainda escuta a resposta por 24h — para dizer que passou.</summary>
    public static readonly TimeSpan EscutaDepoisDoPrazo = TimeSpan.FromHours(24);

    public const int MaxEntradasPorPaciente = 3;
    public const int MaxTentativasPorVaga = 5;

    public const string PrazoPassou =
        "Esse horário não está mais reservado para você: o prazo para responder passou. Você continua na lista de espera e avisamos quando abrir outro.";

    private DateTime Agora => relogio.GetUtcNow().UtcDateTime;
    private long? Quem => contexto.UsuarioId == 0 ? null : contexto.UsuarioId;

    // ==================================================================== a vaga nasce
    /// <summary>Chamado por `ServicoConsultas` dentro da transação que tira a consulta da agenda
    /// (mesmo `SaveChanges`).</summary>
    internal static async Task AbrirVagaAsync(CareInDbContext db, Consulta c, DateTime agora, CancellationToken ct)
    {
        if (c.Inicio <= agora + AntecedenciaMinima) return;
        var cfg = await db.ConfiguracoesListaEspera.AsNoTracking().FirstOrDefaultAsync(ct);
        if (cfg is not { Ativo: true }) return;
        if (await db.Vagas.AnyAsync(v => v.ConsultaOrigemId == c.Id, ct)) return;
        // A consulta de teste não chama paciente de verdade.
        if (await db.Pacientes.AnyAsync(p => p.Id == c.PacienteId && p.Teste, ct)) return;
        db.Vagas.Add(new Vaga
        {
            ClinicaId = c.ClinicaId, ConsultaOrigemId = c.Id, ProfissionalId = c.ProfissionalId, TipoConsultaId = c.TipoConsultaId,
            Inicio = c.Inicio, Fim = c.Fim, CriadoEm = agora, AtualizadoEm = agora
        });
    }

    // ==================================================================== a rodada
    /// <summary>Uma rodada da clínica assumida no contexto. Quem chama segura a trava da lista dela.</summary>
    internal async Task RodadaAsync(CancellationToken ct)
    {
        var agora = Agora;
        var cfg = await ConfiguracaoAsync(ct);

        // 1. Ofertas sem resposta no prazo: o paciente volta a esperar, a vaga vai para o próximo.
        var vencidas = await db.OfertasVaga.Where(o => o.Estado == EstadoOferta.Ofertada && o.PrazoAte <= agora)
            .Select(o => o.Id).ToListAsync(ct);
        foreach (var id in vencidas)
            await FecharOfertaAsync(id, EstadoOferta.Expirada, "O prazo para responder passou.", EstadoEntradaLista.Aguardando, ct);

        // 2. Vagas que não servem mais.
        var ocupam = TextosConsulta.Ocupam;
        var abertas = await db.Vagas.Where(v => v.Estado == EstadoVaga.Aberta).OrderBy(v => v.Inicio).ThenBy(v => v.Id).ToListAsync(ct);
        var vivas = new List<Vaga>();
        foreach (var v in abertas)
        {
            if (v.Inicio <= agora + AntecedenciaMinima)
                await FecharVagaAsync(v.Id, EstadoVaga.Expirada, "O horário chegou perto sem ninguém aceitar.", ct);
            else if (await db.Consultas.AnyAsync(c => c.ProfissionalId == v.ProfissionalId && c.Inicio < v.Fim && c.Fim > v.Inicio
                                                      && ocupam.Contains(c.Estado), ct))
                await FecharVagaAsync(v.Id, EstadoVaga.Perdida, "O horário foi ocupado por outra marcação.", ct);
            else
                vivas.Add(v);
        }
        if (!cfg.Ativo) return;

        // 3. Cada vaga aberta, sem oferta em aberto, vai ao primeiro da fila que combina.
        var fuso = await db.Clinicas.AsNoTracking().Select(c => c.FusoHorario).FirstAsync(ct);
        foreach (var v in vivas)
        {
            if (await db.OfertasVaga.AnyAsync(o => o.VagaId == v.Id && o.Estado == EstadoOferta.Ofertada, ct)) continue;
            for (var i = 0; i < MaxTentativasPorVaga; i++)
            {
                var entrada = await ProximaAsync(v, fuso, ct);
                if (entrada is null) break;
                if (await EnviarOfertaAsync(v, entrada, cfg, OrigemOferta.Automatica, ct) == EstadoOferta.Ofertada) break;
            }
        }
    }

    /// <summary>O primeiro da fila que combina com a vaga.</summary>
    private async Task<EntradaListaEspera?> ProximaAsync(Vaga v, string fuso, CancellationToken ct) =>
        await (await QueCombinamAsync(v, fuso, ct)).FirstOrDefaultAsync(ct);

    /// <summary>Quem da fila combina com a vaga, na ordem de chegada: profissional ou especialidade,
    /// dia e turno, sem outra oferta em aberto, sem ter recebido esta, sem consulta no horário.</summary>
    private async Task<IQueryable<EntradaListaEspera>> QueCombinamAsync(Vaga v, string fuso, CancellationToken ct)
    {
        var local = HorarioDaClinica.ParaLocal(v.Inicio, fuso);
        var bit = 1 << (int)local.DayOfWeek;
        var turno = local.Hour < 12 ? TurnoPreferido.Manha : TurnoPreferido.Tarde;
        var especialidades = db.ProfissionaisEspecialidades.Where(pe => pe.ProfissionalId == v.ProfissionalId).Select(pe => pe.EspecialidadeId);
        var pacienteOrigem = await db.Consultas.Where(c => c.Id == v.ConsultaOrigemId).Select(c => c.PacienteId).FirstAsync(ct);
        var ocupam = TextosConsulta.Ocupam;

        return db.ListaEspera
            .Where(e => e.Estado == EstadoEntradaLista.Aguardando
                        && (e.ProfissionalId == v.ProfissionalId || (e.EspecialidadeId != null && especialidades.Contains(e.EspecialidadeId.Value)))
                        && (e.DiasSemana == 0 || (e.DiasSemana & bit) != 0)
                        && (e.Turno == TurnoPreferido.Qualquer || e.Turno == turno)
                        && e.PacienteId != pacienteOrigem
                        // Um paciente com outra oferta em aberto espera a resposta dela.
                        && !db.ListaEspera.Any(x => x.PacienteId == e.PacienteId && x.Estado == EstadoEntradaLista.Ofertada)
                        // Esta vaga não volta a quem já a recebeu (por esta ou outra entrada).
                        && !db.OfertasVaga.Any(o => o.VagaId == v.Id
                                                    && db.ListaEspera.Any(x => x.Id == o.EntradaId && x.PacienteId == e.PacienteId))
                        // Já tem consulta nesse horário.
                        && !db.Consultas.Any(c => c.PacienteId == e.PacienteId && c.Inicio < v.Fim && c.Fim > v.Inicio
                                                  && ocupam.Contains(c.Estado))
                        && db.Pacientes.Any(p => p.Id == e.PacienteId && p.Ativo))
            .OrderBy(e => e.CriadoEm).ThenBy(e => e.Id);
    }

    /// <summary>Cria a oferta (a vaga fica prometida) e manda a mensagem. Devolve como ficou:
    /// `Ofertada` (saiu, ou talvez tenha saído) ou `NaoSaiu` (a recepção liga; a vaga segue).</summary>
    private async Task<EstadoOferta> EnviarOfertaAsync(Vaga v, EntradaListaEspera entrada, ConfiguracaoListaEspera cfg,
        OrigemOferta origem, CancellationToken ct)
    {
        var agora = Agora;
        var prazoMax = v.Inicio - FolgaDoPrazo;
        var prazo = agora.AddMinutes(cfg.PrazoMinutos);
        if (prazo > prazoMax) prazo = prazoMax;

        var oferta = new OfertaVaga
        {
            ClinicaId = v.ClinicaId, VagaId = v.Id, EntradaId = entrada.Id, Origem = origem, PrazoAte = prazo,
            CriadoPor = Quem, CriadoEm = agora
        };
        db.OfertasVaga.Add(oferta);
        var linhas = await db.ListaEspera.Where(e => e.Id == entrada.Id && e.Estado == EstadoEntradaLista.Aguardando)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Estado, EstadoEntradaLista.Ofertada).SetProperty(e => e.AtualizadoEm, agora), ct);
        if (linhas == 0)
        {
            db.ChangeTracker.Clear();
            throw new RegraDeNegocioException("O paciente não está mais esperando na lista.", conflito: true);
        }
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            await db.ListaEspera.Where(x => x.Id == entrada.Id && x.Estado == EstadoEntradaLista.Ofertada)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoEntradaLista.Aguardando), ct);
            throw new RegraDeNegocioException("Esta vaga acabou de ser oferecida a outra pessoa.", conflito: true);
        }
        db.ChangeTracker.Clear();

        var dados = await (
                from p in db.Pacientes
                join prof in db.Profissionais on v.ProfissionalId equals prof.Id
                join cli in db.Clinicas on p.ClinicaId equals cli.Id
                where p.Id == entrada.PacienteId
                select new { Paciente = p.Nome, p.Telefone, p.AutorizacaoLembrete, Profissional = prof.Nome, Clinica = cli.Nome, cli.FusoHorario })
            .AsNoTracking().FirstAsync(ct);
        if (string.IsNullOrEmpty(dados.Telefone))
            return await NaoSaiuAsync(oferta.Id, "O paciente não tem WhatsApp no cadastro.", ct);
        if (TextosContatos.Impedimento(dados.AutorizacaoLembrete) is { } semAutorizacao) return await NaoSaiuAsync(oferta.Id, semAutorizacao, ct);

        var conexoes = await db.Conexoes.AsNoTracking().ToListAsync(ct);
        var conexao = ServicoLembretes.Escolhida(cfg.ConexaoId, conexoes);
        if (conexao is null) return await NaoSaiuAsync(oferta.Id, "Nenhum número de WhatsApp escolhido para a lista de espera.", ct);
        if (conexao.Status != StatusConexao.Conectado)
            return await NaoSaiuAsync(oferta.Id, $"O número {conexao.Nome} não está conectado.", ct);

        var conversa = await ProcessadorLembretes.ConversaDoPacienteAsync(db, v.ClinicaId, conexao.Id, dados.Telefone,
            dados.Paciente, agora, ct);
        await db.OfertasVaga.Where(o => o.Id == oferta.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.ConversaId, conversa.Id), ct);

        var inicio = HorarioDaClinica.ParaLocal(v.Inicio, dados.FusoHorario);
        var modelo = new DadosDoModelo(dados.Paciente, dados.Clinica, dados.Profissional, inicio);
        var destino = conexao.Canal == CanalWhatsapp.CloudApi && conversa.WaId != null ? conversa.WaId : conversa.Telefone;
        var pedido = new PedidoAutomatico(v.ClinicaId, conexao.Id, destino, conversa.UltimaEntradaEm, cfg.ModeloId,
            "a oferta de vaga", modelo);
        var texto = TextoOferta(dados.Paciente, dados.Profissional, inicio, HorarioDaClinica.ParaLocal(prazo, dados.FusoHorario));
        var feito = await enviador.EnviarAutomaticaAsync(pedido, conversa.Id, conexao.InstanceName, texto, ct);

        await db.OfertasVaga.Where(o => o.Id == oferta.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.MensagemId, feito.MensagemId), CancellationToken.None);
        log.LogInformation("Oferta de vaga {VagaId}: {Resultado}.", v.Id, feito.Resultado);
        return feito.Resultado switch
        {
            ResultadoEnvio.Enviada => EstadoOferta.Ofertada,
            // Pode ter chegado: a oferta fica de pé (o paciente pode responder).
            ResultadoEnvio.Incerta => await MotivoAsync(oferta.Id, feito.Erro),
            _ => await NaoSaiuAsync(oferta.Id, feito.Erro ?? "O WhatsApp recusou.", CancellationToken.None)
        };
    }

    private async Task<EstadoOferta> MotivoAsync(long ofertaId, string? motivo)
    {
        await db.OfertasVaga.Where(o => o.Id == ofertaId)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.Motivo, Cortar(motivo)), CancellationToken.None);
        return EstadoOferta.Ofertada;
    }

    private async Task<EstadoOferta> NaoSaiuAsync(long ofertaId, string motivo, CancellationToken ct)
    {
        await FecharOfertaAsync(ofertaId, EstadoOferta.NaoSaiu, motivo, EstadoEntradaLista.Aguardando, ct);
        return EstadoOferta.NaoSaiu;
    }

    internal static string TextoOferta(string paciente, string profissional, DateTime inicio, DateTime prazo)
    {
        static string Quando(DateTime d) =>
            $"{d.ToString("dd/MM", CultureInfo.InvariantCulture)} às {d.ToString("HH:mm", CultureInfo.InvariantCulture)}";
        var quando = Quando(inicio);
        var ate = Quando(prazo);
        return $"Olá, {NomeDePessoa.Primeiro(paciente)}! Abriu um horário com {profissional} em {quando}, e você está na nossa lista de espera. Quer ficar com ele?" +
               $"\n\nResponda 1 para ficar com o horário, 2 para recusar e continuar na lista, ou 3 para sair da lista. A oferta vale até {ate}.";
    }

    // ==================================================================== a resposta do paciente
    /// <summary>Aplica a resposta à oferta (a clínica já está assumida, o canal é o WhatsApp).
    /// `recebidaEm`: quando a mensagem chegou — responder dentro do prazo vale, mesmo se a rodada só
    /// olhar depois.</summary>
    internal async Task<DesfechoOferta> ResponderAsync(long ofertaId, IntencaoOferta intencao, DateTime recebidaEm, CancellationToken ct)
    {
        var o = await db.OfertasVaga.AsNoTracking().FirstAsync(x => x.Id == ofertaId, ct);
        var v = await db.Vagas.AsNoTracking().FirstAsync(x => x.Id == o.VagaId, ct);
        var e = await db.ListaEspera.AsNoTracking().FirstAsync(x => x.Id == o.EntradaId, ct);
        var agora = Agora;

        switch (intencao)
        {
            case IntencaoOferta.Aceitar:
                if (o.Estado != EstadoOferta.Ofertada || o.PrazoAte < recebidaEm) return new DesfechoOferta(PrazoPassou, null);
                try
                {
                    var nova = await consultas.MarcarDaListaAsync(v.ProfissionalId, e.PacienteId, v.TipoConsultaId, v.Inicio,
                        $"pela lista de espera (oferta #{o.Id})", async c =>
                        {
                            var n = await db.OfertasVaga.Where(x => x.Id == o.Id && x.Estado == EstadoOferta.Ofertada)
                                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoOferta.Aceita)
                                    .SetProperty(x => x.RespondidaEm, agora), ct);
                            if (n == 0) throw new RegraDeNegocioException(PrazoPassou);
                            await db.Vagas.Where(x => x.Id == v.Id).ExecuteUpdateAsync(s => s
                                .SetProperty(x => x.Estado, EstadoVaga.Preenchida).SetProperty(x => x.ConsultaId, c.Id)
                                .SetProperty(x => x.AtualizadoEm, agora), ct);
                            await db.ListaEspera.Where(x => x.Id == e.Id).ExecuteUpdateAsync(s => s
                                .SetProperty(x => x.Estado, EstadoEntradaLista.Atendida).SetProperty(x => x.ConsultaId, c.Id)
                                .SetProperty(x => x.AtualizadoEm, agora), ct);
                        }, ct);
                    var dados = await (
                            from p in db.Profissionais
                            join cli in db.Clinicas on p.ClinicaId equals cli.Id
                            where p.Id == v.ProfissionalId
                            select new { p.Nome, cli.FusoHorario })
                        .AsNoTracking().FirstAsync(ct);
                    var local = HorarioDaClinica.ParaLocal(nova.Inicio, dados.FusoHorario);
                    return new DesfechoOferta(
                        $"Pronto! Sua consulta ficou marcada: {local.ToString("dd/MM", CultureInfo.InvariantCulture)} às " +
                        $"{local.ToString("HH:mm", CultureInfo.InvariantCulture)}, com {dados.Nome}. Até lá!", nova.Id);
                }
                catch (RegraDeNegocioException ex)
                {
                    db.ChangeTracker.Clear();
                    if (ex.Message == PrazoPassou) return new DesfechoOferta(PrazoPassou, null);
                    // Ocupado entre a oferta e o aceite (a recepção marcou alguém, um bloqueio novo...).
                    log.LogInformation("Oferta {Id}: o aceite não reservou ({Erro}).", o.Id, ex.Message);
                    await FecharVagaAsync(v.Id, EstadoVaga.Perdida, "O horário foi ocupado antes do aceite.", ct);
                    return new DesfechoOferta(
                        "Que pena: esse horário acabou de ser ocupado. Você continua na lista de espera e avisamos quando abrir outro.", null);
                }

            case IntencaoOferta.Recusar:
                await FecharOfertaAsync(o.Id, EstadoOferta.Recusada, null, EstadoEntradaLista.Aguardando, ct, agora);
                return new DesfechoOferta(
                    "Tudo bem! Você continua na lista de espera e avisamos quando abrir outro horário.", null);

            default:
                await FecharOfertaAsync(o.Id, EstadoOferta.Saiu, null, EstadoEntradaLista.Saiu, ct, agora);
                await db.ListaEspera.Where(x => x.Id == e.Id
                                                && (x.Estado == EstadoEntradaLista.Aguardando || x.Estado == EstadoEntradaLista.Ofertada))
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoEntradaLista.Saiu).SetProperty(x => x.AtualizadoEm, agora), ct);
                ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, null, AcoesTrilha.ListaEsperaSaiu, $"lista:{e.Id}:whatsapp");
                await db.SaveChangesAsync(ct);
                return new DesfechoOferta("Pronto, você saiu da lista de espera. Se precisar, é só escrever aqui.", null);
        }
    }

    // ==================================================================== fechar oferta e vaga
    /// <summary>Fecha a oferta SE ainda estiver em aberto, e devolve a entrada ao estado dado (só se
    /// ela estava esperando a resposta desta oferta).</summary>
    private async Task FecharOfertaAsync(long ofertaId, EstadoOferta estado, string? motivo, EstadoEntradaLista entradaVolta,
        CancellationToken ct, DateTime? respondidaEm = null)
    {
        var agora = Agora;
        var texto = Cortar(motivo);
        var entradaId = await db.OfertasVaga.Where(o => o.Id == ofertaId).Select(o => o.EntradaId).FirstAsync(ct);
        var n = await db.OfertasVaga.Where(o => o.Id == ofertaId && o.Estado == EstadoOferta.Ofertada)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.Estado, estado).SetProperty(o => o.Motivo, o => texto ?? o.Motivo)
                .SetProperty(o => o.RespondidaEm, respondidaEm), ct);
        if (n == 0) return;
        await db.ListaEspera.Where(e => e.Id == entradaId && e.Estado == EstadoEntradaLista.Ofertada)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Estado, entradaVolta).SetProperty(e => e.AtualizadoEm, agora), ct);
    }

    private async Task FecharVagaAsync(long vagaId, EstadoVaga estado, string motivo, CancellationToken ct)
    {
        await db.Vagas.Where(v => v.Id == vagaId && v.Estado == EstadoVaga.Aberta)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.Estado, estado).SetProperty(v => v.AtualizadoEm, Agora), ct);
        var abertas = await db.OfertasVaga.Where(o => o.VagaId == vagaId && o.Estado == EstadoOferta.Ofertada).Select(o => o.Id).ToListAsync(ct);
        foreach (var id in abertas) await FecharOfertaAsync(id, EstadoOferta.Perdida, motivo, EstadoEntradaLista.Aguardando, ct);
    }

    // ==================================================================== recepção
    public async Task<ListaEsperaDto> ListarAsync(CancellationToken ct)
    {
        var fuso = await db.Clinicas.AsNoTracking().Select(c => c.FusoHorario).FirstAsync(ct);
        var cfg = await ConfiguracaoAsync(ct);
        var entradas = await EntradasAsync(null, fuso, ct);

        var desde = Agora.AddDays(-1);
        var vagas = await db.Vagas.AsNoTracking().Where(v => v.Estado == EstadoVaga.Aberta || v.Inicio > desde)
            .OrderBy(v => v.Inicio).ThenBy(v => v.Id).Take(60).ToListAsync(ct);
        return new ListaEsperaDto(cfg.Ativo, entradas, await VagasDtoAsync(vagas, fuso, ct));
    }

    /// <summary>A vaga que o cancelamento desta consulta abriu e quem da fila combina com ela (até 5),
    /// para a recepção oferecer ali mesmo. Sem vaga, `Motivo` diz por quê.</summary>
    public async Task<VagaDaConsultaDto> VagaDaConsultaAsync(long consultaId, CancellationToken ct)
    {
        var c = await db.Consultas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == consultaId, ct) ?? throw new NaoEncontradoException();
        var cfg = await ConfiguracaoAsync(ct);
        var v = await db.Vagas.AsNoTracking().Where(x => x.ConsultaOrigemId == c.Id).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (v is null)
        {
            var motivo = !cfg.Ativo ? "A lista de espera está desligada: o horário ficou livre na agenda."
                : c.Inicio <= Agora + AntecedenciaMinima ? "O horário está perto demais para oferecer pelo WhatsApp: ligue para alguém da lista, se quiser."
                : "O horário ficou livre na agenda.";
            return new VagaDaConsultaDto(cfg.Ativo, null, [], motivo);
        }
        var fuso = await db.Clinicas.AsNoTracking().Select(x => x.FusoHorario).FirstAsync(ct);
        var dto = (await VagasDtoAsync([v], fuso, ct))[0];
        if (v.Estado != EstadoVaga.Aberta) return new VagaDaConsultaDto(cfg.Ativo, dto, [], null);
        var ids = await (await QueCombinamAsync(v, fuso, ct)).Select(e => e.Id).Take(5).ToListAsync(ct);
        var entradas = ids.Count == 0 ? [] : await EntradasAsync(null, fuso, ct);
        var candidatos = ids.Select(id => entradas.FirstOrDefault(e => e.Id == id)).OfType<EntradaListaDto>().ToList();
        return new VagaDaConsultaDto(cfg.Ativo, dto, candidatos, null);
    }

    public async Task<EntradaListaDto> IncluirAsync(NovaEntradaLista n, CancellationToken ct)
    {
        if ((n.ProfissionalId is null) == (n.EspecialidadeId is null))
            throw new RegraDeNegocioException("Escolha um profissional OU uma especialidade.");
        var paciente = await db.Pacientes.AsNoTracking().FirstOrDefaultAsync(p => p.Id == n.PacienteId, ct)
                       ?? throw new NaoEncontradoException("Paciente não encontrado.");
        if (!paciente.Ativo) throw new RegraDeNegocioException("O paciente está desativado.");
        if (string.IsNullOrEmpty(paciente.Telefone))
            throw new RegraDeNegocioException("A oferta de vaga sai pelo WhatsApp: cadastre o telefone do paciente antes.");
        if (n.ProfissionalId is { } pid && !await db.Profissionais.AnyAsync(p => p.Id == pid && p.Ativo, ct))
            throw new NaoEncontradoException("Profissional não encontrado.");
        if (n.EspecialidadeId is { } eid && !await db.Especialidades.AnyAsync(x => x.Id == eid && x.Ativa, ct))
            throw new NaoEncontradoException("Especialidade não encontrada.");

        var dias = 0;
        foreach (var d in n.Dias ?? [])
        {
            if (d is < 0 or > 6) throw new RegraDeNegocioException("Dia da semana inválido: use 0 (domingo) a 6 (sábado).");
            dias |= 1 << d;
        }
        if (dias == EntradaListaEspera.TodosOsDias) dias = 0;
        var turno = TextosListaEspera.Turno.DoTexto(string.IsNullOrWhiteSpace(n.Turno) ? "qualquer" : n.Turno.Trim().ToLowerInvariant())
                    ?? throw new RegraDeNegocioException("Turno inválido. Use manha, tarde ou qualquer.");
        var observacao = n.Observacao?.Trim();
        if (string.IsNullOrEmpty(observacao)) observacao = null;
        else if (observacao.Length > EntradaListaEspera.MaxObservacao)
            throw new RegraDeNegocioException($"A observação passa de {EntradaListaEspera.MaxObservacao} caracteres.");

        var ativas = await db.ListaEspera.CountAsync(e => e.PacienteId == n.PacienteId
            && (e.Estado == EstadoEntradaLista.Aguardando || e.Estado == EstadoEntradaLista.Ofertada), ct);
        if (ativas >= MaxEntradasPorPaciente)
            throw new RegraDeNegocioException($"O paciente já está {ativas} vezes na lista de espera.", conflito: true);

        var agora = Agora;
        var e = new EntradaListaEspera
        {
            ClinicaId = contexto.ClinicaId, PacienteId = n.PacienteId, ProfissionalId = n.ProfissionalId, EspecialidadeId = n.EspecialidadeId,
            DiasSemana = dias, Turno = turno, Observacao = observacao, CriadoPor = Quem, CriadoEm = agora, AtualizadoEm = agora
        };
        db.ListaEspera.Add(e);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new RegraDeNegocioException("O paciente já está na lista de espera para isso.", conflito: true);
        }
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, Quem, AcoesTrilha.ListaEsperaEntrou, $"lista:{e.Id}");
        await db.SaveChangesAsync(ct);
        var fuso = await db.Clinicas.AsNoTracking().Select(c => c.FusoHorario).FirstAsync(ct);
        return (await EntradasAsync(e.Id, fuso, ct))[0];
    }

    public async Task RetirarAsync(long id, CancellationToken ct)
    {
        var e = await db.ListaEspera.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException();
        if (e.Estado is EstadoEntradaLista.Atendida or EstadoEntradaLista.Saiu)
            throw new RegraDeNegocioException("Esta entrada já saiu da lista.", conflito: true);
        var aberta = await db.OfertasVaga.Where(o => o.EntradaId == id && o.Estado == EstadoOferta.Ofertada).Select(o => (long?)o.Id)
            .FirstOrDefaultAsync(ct);
        if (aberta is { } oid) await FecharOfertaAsync(oid, EstadoOferta.Perdida, "A recepção tirou o paciente da lista.", EstadoEntradaLista.Saiu, ct);
        await db.ListaEspera.Where(x => x.Id == id && (x.Estado == EstadoEntradaLista.Aguardando || x.Estado == EstadoEntradaLista.Ofertada))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Estado, EstadoEntradaLista.Saiu).SetProperty(x => x.AtualizadoEm, Agora), ct);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, Quem, AcoesTrilha.ListaEsperaSaiu, $"lista:{id}");
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A recepção oferece a vaga a quem ela escolher (fora da ordem, se quiser): mesma
    /// mensagem, mesmo prazo, registrada com quem ofereceu. Sob a mesma trava da rodada.</summary>
    public async Task<VagaDto> OfertarAsync(long vagaId, OfertaManual pedido, CancellationToken ct)
    {
        await using var trava = await TravarAsync(esperar: true, ct);
        var v = await db.Vagas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == vagaId, ct) ?? throw new NaoEncontradoException();
        if (v.Estado != EstadoVaga.Aberta) throw new RegraDeNegocioException("Esta vaga não está mais aberta.", conflito: true);
        if (v.Inicio <= Agora + AntecedenciaMinima)
            throw new RegraDeNegocioException("A vaga está perto demais do horário para ser oferecida pelo WhatsApp.", conflito: true);
        if (await db.OfertasVaga.AnyAsync(o => o.VagaId == vagaId && o.Estado == EstadoOferta.Ofertada, ct))
            throw new RegraDeNegocioException("A vaga já está oferecida a alguém: espere a resposta ou o prazo.", conflito: true);
        var e = await db.ListaEspera.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pedido.EntradaId, ct)
                ?? throw new NaoEncontradoException("Entrada da lista não encontrada.");
        if (e.Estado != EstadoEntradaLista.Aguardando)
            throw new RegraDeNegocioException("O paciente não está esperando na lista (já tem oferta em aberto, ou saiu).", conflito: true);

        var cfg = await ConfiguracaoAsync(ct);
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, Quem, AcoesTrilha.VagaOfertadaManual, $"vaga:{v.Id}:lista:{e.Id}");
        await db.SaveChangesAsync(ct);
        await EnviarOfertaAsync(v, e, cfg, OrigemOferta.Manual, ct);
        var fuso = await db.Clinicas.AsNoTracking().Select(c => c.FusoHorario).FirstAsync(ct);
        var atual = await db.Vagas.AsNoTracking().FirstAsync(x => x.Id == vagaId, ct);
        return (await VagasDtoAsync([atual], fuso, ct))[0];
    }

    /// <summary>A trava da lista desta clínica, numa conexão à parte: o envio ao WhatsApp acontece
    /// FORA de transação (a mensagem é gravada antes de sair), mas duas rodadas nunca oferecem ao
    /// mesmo tempo.</summary>
    internal async Task<IAsyncDisposable?> TravarAsync(bool esperar, CancellationToken ct) =>
        await TravaDaLista.PegarAsync(escopos, contexto.ClinicaId, esperar, ct);

    // ==================================================================== configuração
    public async Task<ConfiguracaoListaEsperaDto> ObterConfiguracaoAsync(CancellationToken ct) =>
        await ConfiguracaoDtoAsync(await ConfiguracaoAsync(ct), ct);

    public async Task<ConfiguracaoListaEsperaDto> AlterarConfiguracaoAsync(AlteracaoListaEspera a, CancellationToken ct)
    {
        if (a.PrazoMinutos is < ConfiguracaoListaEspera.PrazoMinimo or > ConfiguracaoListaEspera.PrazoMaximo)
            throw new RegraDeNegocioException(
                $"O prazo para responder vai de {ConfiguracaoListaEspera.PrazoMinimo} minutos a {ConfiguracaoListaEspera.PrazoMaximo / 60} horas.");
        Conexao? conexao = null;
        if (a.ConexaoId is { } cid)
            conexao = await db.Conexoes.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid, ct)
                      ?? throw new NaoEncontradoException("Número de WhatsApp não encontrado.");
        if (a.ModeloId is { } mid)
        {
            var modelo = await db.ModelosMensagem.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mid, ct)
                         ?? throw new NaoEncontradoException("Modelo não encontrado.");
            if (conexao is null || modelo.WabaId != conexao.WabaId)
                throw new RegraDeNegocioException("O modelo tem de ser da conta da Meta do número escolhido.");
            if (modelo.Categoria != CategoriaModelo.Utility)
                throw new RegraDeNegocioException("O modelo tem de ser de utilidade.");
        }

        var cfg = await db.ConfiguracoesListaEspera.FirstOrDefaultAsync(ct);
        if (cfg is null)
        {
            cfg = new ConfiguracaoListaEspera { ClinicaId = contexto.ClinicaId };
            db.ConfiguracoesListaEspera.Add(cfg);
        }
        cfg.Ativo = a.Ativo;
        cfg.PrazoMinutos = a.PrazoMinutos;
        cfg.ConexaoId = a.ConexaoId;
        cfg.ModeloId = a.ModeloId;
        cfg.AtualizadoEm = Agora;
        ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, Quem, AcoesTrilha.ListaEsperaAlterada,
            a.Ativo ? "lista:ligada" : "lista:desligada");
        await db.SaveChangesAsync(ct);
        return await ConfiguracaoDtoAsync(cfg, ct);
    }

    private async Task<ConfiguracaoListaEspera> ConfiguracaoAsync(CancellationToken ct) =>
        await db.ConfiguracoesListaEspera.AsNoTracking().FirstOrDefaultAsync(ct) ?? new ConfiguracaoListaEspera();

    private async Task<ConfiguracaoListaEsperaDto> ConfiguracaoDtoAsync(ConfiguracaoListaEspera cfg, CancellationToken ct)
    {
        var conexoes = await db.Conexoes.AsNoTracking().OrderBy(c => c.Nome).ToListAsync(ct);
        var modelos = await db.ModelosMensagem.AsNoTracking().Where(m => m.Categoria == CategoriaModelo.Utility)
            .OrderBy(m => m.Nome).ToListAsync(ct);
        var liberado = await direitos.LiberadoAsync(contexto.ClinicaId, ct);
        var situacao = SituacaoDoEnvio.De(SituacaoDoEnvio.ListaDeEspera, cfg.Ativo,
            await ServicoLembretes.PlanoEnviaAsync(db, contexto.ClinicaId, Agora, ct), ServicoLembretes.Escolhida(cfg.ConexaoId, conexoes),
            ServicoLembretes.PrecisaEscolher(cfg.ConexaoId, conexoes), liberado, [modelos.FirstOrDefault(m => m.Id == cfg.ModeloId)]);
        var avisos = new List<string>();
        if (cfg.Ativo)
        {
            var conexao = ServicoLembretes.Escolhida(cfg.ConexaoId, conexoes);
            if (conexao is null)
                avisos.Add(cfg.ConexaoId is null && conexoes.Count(c => c.Status == StatusConexao.Conectado) > 1
                    ? "Há mais de um número conectado: escolha por qual as ofertas saem."
                    : "Nenhum número de WhatsApp conectado: as ofertas não saem, e a recepção vê quem ligar.");
            else if (SituacaoDoNumero.De(conexao, liberado) is { Envio: EnvioDoNumero.Nenhum, Codigo: not "so_recebe" } s)
                avisos.Add($"O número {conexao.Nome} não está enviando ({s.Causa}): as ofertas não saem até ele voltar.");
            if (conexao?.Canal == CanalWhatsapp.CloudApi)
            {
                if (!liberado) avisos.Add(OficialForaDoPlano.Motivo);
                var modelo = modelos.FirstOrDefault(m => m.Id == cfg.ModeloId);
                if (modelo is null)
                    avisos.Add("Sem modelo: no número oficial a oferta só sai para quem escreveu nas últimas 24 horas. Para os outros, a recepção vê quem ligar.");
                else if (modelo.Status != StatusModelo.Aprovado)
                    avisos.Add($"O modelo da oferta {ServicoLembretes.SituacaoDoModelo(modelo)}: por enquanto, ela só sai para quem escreveu nas últimas 24 horas.");
            }
        }
        return new ConfiguracaoListaEsperaDto(cfg.Ativo, cfg.PrazoMinutos, cfg.ConexaoId, cfg.ModeloId,
            conexoes.Select(c => new ConexaoParaLembrete(c.Id, c.Nome, TextosWhatsapp.Canal.Texto(c.Canal),
                    c.Status == StatusConexao.Conectado, SituacaoDoNumero.ParaTela(c, liberado)))
                .ToList(),
            modelos.Select(ServicoLembretes.ParaTela).ToList(), avisos, situacao);
    }

    // ==================================================================== dtos
    private async Task<IReadOnlyList<EntradaListaDto>> EntradasAsync(long? soId, string fuso, CancellationToken ct)
    {
        var desde = Agora.AddDays(-7);
        var linhas = await (
                from e in db.ListaEspera
                join p in db.Pacientes on e.PacienteId equals p.Id
                join prof in db.Profissionais on e.ProfissionalId equals prof.Id into gp
                from prof in gp.DefaultIfEmpty()
                join esp in db.Especialidades on e.EspecialidadeId equals esp.Id into ge
                from esp in ge.DefaultIfEmpty()
                where soId == null ? (e.Estado == EstadoEntradaLista.Aguardando || e.Estado == EstadoEntradaLista.Ofertada || e.AtualizadoEm > desde)
                    : e.Id == soId
                orderby e.CriadoEm, e.Id
                select new { e, Paciente = p.Nome, p.Telefone, Profissional = prof == null ? null : prof.Nome, Especialidade = esp == null ? null : esp.Nome })
            .AsNoTracking().ToListAsync(ct);

        var posicao = 0;
        if (soId is { } id)
            posicao = await db.ListaEspera.CountAsync(x => (x.Estado == EstadoEntradaLista.Aguardando || x.Estado == EstadoEntradaLista.Ofertada)
                                                           && (x.CriadoEm < linhas[0].e.CriadoEm || (x.CriadoEm == linhas[0].e.CriadoEm && x.Id < id)), ct);
        return linhas.Select(x =>
        {
            var naFila = x.e.Estado is EstadoEntradaLista.Aguardando or EstadoEntradaLista.Ofertada;
            int? pos = naFila ? ++posicao : null;
            var dias = Enumerable.Range(0, 7).Where(d => x.e.DiasSemana != 0 && (x.e.DiasSemana & (1 << d)) != 0).ToList();
            return new EntradaListaDto(x.e.Id, pos, x.e.PacienteId, x.Paciente,
                x.Telefone is { } t ? CanonicalizadorTelefone.Formatar(t) : null, x.e.ProfissionalId, x.Profissional,
                x.e.EspecialidadeId, x.Especialidade, dias, TextosListaEspera.Turno.Texto(x.e.Turno),
                TextosListaEspera.EstadoEntrada.Texto(x.e.Estado), x.e.Observacao, HoraLocal(x.e.CriadoEm, fuso), x.e.ConsultaId);
        }).ToList();
    }

    private async Task<IReadOnlyList<VagaDto>> VagasDtoAsync(IReadOnlyList<Vaga> vagas, string fuso, CancellationToken ct)
    {
        if (vagas.Count == 0) return [];
        var ids = vagas.Select(v => v.Id).ToList();
        var profIds = vagas.Select(v => v.ProfissionalId).Distinct().ToList();
        var profs = await db.Profissionais.AsNoTracking().Where(p => profIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Nome, ct);
        var ofertas = await (
                from o in db.OfertasVaga
                join e in db.ListaEspera on o.EntradaId equals e.Id
                join p in db.Pacientes on e.PacienteId equals p.Id
                join u in db.Usuarios on o.CriadoPor equals u.Id into gu
                from u in gu.DefaultIfEmpty()
                where ids.Contains(o.VagaId)
                orderby o.Id
                select new { o, Paciente = p.Nome, Por = u == null ? null : u.Nome })
            .AsNoTracking().ToListAsync(ct);
        return vagas.Select(v => new VagaDto(v.Id, v.ProfissionalId, profs[v.ProfissionalId], HoraLocal(v.Inicio, fuso), HoraLocal(v.Fim, fuso),
            TextosListaEspera.EstadoVaga.Texto(v.Estado), v.ConsultaId,
            ofertas.Where(x => x.o.VagaId == v.Id).Select(x => new OfertaDto(x.o.Id, x.o.EntradaId, x.Paciente,
                TextosListaEspera.EstadoOferta.Texto(x.o.Estado), TextosListaEspera.Origem.Texto(x.o.Origem), HoraLocal(x.o.PrazoAte, fuso),
                x.o.Motivo, HoraLocal(x.o.CriadoEm, fuso), x.Por)).ToList())).ToList();
    }

    private static string HoraLocal(DateTime utc, string fuso) =>
        HorarioDaClinica.ParaLocal(utc, fuso).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);

    private static string? Cortar(string? s) => s is { Length: > 300 } ? s[..300] : s;
}

/// <summary>A trava da lista de uma clínica: `pg_advisory_xact_lock` numa transação de uma conexão
/// própria (escopo de DI à parte), que dura enquanto o objeto devolvido vive.</summary>
internal sealed class TravaDaLista : IAsyncDisposable
{
    private readonly IServiceScope _escopo;
    private readonly Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction _tx;

    private TravaDaLista(IServiceScope escopo, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx)
    {
        _escopo = escopo;
        _tx = tx;
    }

    /// <summary>`esperar` = false: devolve nulo se outra rodada está com a trava.</summary>
    public static async Task<IAsyncDisposable?> PegarAsync(IServiceScopeFactory escopos, long clinicaId, bool esperar, CancellationToken ct)
    {
        var escopo = escopos.CreateScope();
        try
        {
            var db = escopo.ServiceProvider.GetRequiredService<CareInDbContext>();
            var tx = await db.Database.BeginTransactionAsync(ct);
            var chave = "carein:lista:" + clinicaId;
            if (esperar)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({chave}, 0))", ct);
            }
            else
            {
                var pegou = (await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(hashtextextended({chave}, 0)) AS \"Value\"")
                    .ToListAsync(ct))[0];
                if (!pegou)
                {
                    await tx.DisposeAsync();
                    escopo.Dispose();
                    return null;
                }
            }
            return new TravaDaLista(escopo, tx);
        }
        catch
        {
            escopo.Dispose();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _tx.DisposeAsync();
        _escopo.Dispose();
    }
}

/// <summary>===================== A RODADA DA LISTA DE ESPERA =====================
///
/// Fora de requisição: acha as clínicas com algo a fazer (vaga aberta ou oferta em aberto) e, para
/// cada uma, pega a trava da lista dela SEM esperar (outra instância já está nela = pula) e roda num
/// escopo próprio com a clínica assumida (`ContextoDeFundo`).
/// ======================================================================</summary>
public sealed class ProcessadorListaEspera(CareInDbContext db, IServiceScopeFactory escopos, ILogger<ProcessadorListaEspera> log)
{
    public async Task<int> ProcessarAsync(long? soDaClinica, CancellationToken ct)
    {
        var clinicas = await db.Vagas.IgnoreQueryFilters().Where(v => v.Estado == EstadoVaga.Aberta).Select(v => v.ClinicaId)
            .Union(db.OfertasVaga.IgnoreQueryFilters().Where(o => o.Estado == EstadoOferta.Ofertada).Select(o => o.ClinicaId))
            .Where(c => soDaClinica == null || c == soDaClinica)
            // Clínica bloqueada pelo operador: a lista para (não oferta, não vence oferta, não anda a fila).
            .Where(c => db.Clinicas.IgnoreQueryFilters().Any(cl => cl.Id == c && cl.Ativa))
            .Distinct().ToListAsync(ct);
        foreach (var clinicaId in clinicas)
        {
            try
            {
                await using var trava = await TravaDaLista.PegarAsync(escopos, clinicaId, esperar: false, ct);
                if (trava is null) continue;
                using var escopo = escopos.CreateScope();
                escopo.ServiceProvider.GetRequiredService<ContextoDeFundo>().Assumir(clinicaId);
                await escopo.ServiceProvider.GetRequiredService<ServicoListaEspera>().RodadaAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "A rodada da lista de espera da clínica {ClinicaId} falhou.", clinicaId);
            }
        }
        return clinicas.Count;
    }
}
