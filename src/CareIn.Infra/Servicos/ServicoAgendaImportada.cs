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
using Npgsql;

namespace CareIn.Infra.Servicos;

/// <summary>===================== IMPORTAR A AGENDA JÁ MARCADA =====================
/// As consultas futuras que a clínica tinha em outro lugar entram na agenda do CareIn. A mesma conferência vale
/// antes e na hora de gravar, e é a do motor de horários: grade, feriado, bloqueio e horário ocupado.
///
/// ⚠️ IMPORTAR NÃO ENVIA NADA, e os lembretes ficam PARADOS até o dono conferir a agenda e liberar. A rodada de
/// envio confere isso de novo na hora (`ProcessadorLembretes`).
///
/// ⚠️ Tudo ou nada: uma linha incluída com erro, ou com conflito que ninguém decidiu, e nada é gravado. O que
/// já passou não entra. Repetir a planilha não duplica.
///
/// Desfazer apaga só a consulta futura em que ninguém mexeu e que não teve mensagem enviada, e o paciente que
/// só existia por causa dela.
/// ======================================================================</summary>
public sealed class ServicoAgendaImportada(CareInDbContext db, IContextoClinica contexto, TimeProvider relogio, LeitorDeAgenda leitor,
    IAvisosAoVivo avisos) : IServicoAgendaImportada
{
    public const int MaxConsultas = 1000;
    /// <summary>Consulta além disto é ano digitado errado.</summary>
    private const int MaxDiasNaFrente = 730;

    // ==================================================================== ler
    /// <summary>A ordem dos seis primeiros é a que vale para a lista sem títulos.</summary>
    private static readonly (string Campo, string[] Titulos)[] Colunas =
    [
        ("paciente", ["paciente", "nome", "nome do paciente", "nome completo", "cliente"]),
        ("telefone", ["telefone", "celular", "whatsapp", "fone", "contato", "telefone do paciente", "numero"]),
        ("data", ["data", "dia", "data da consulta", "data consulta", "data e hora", "data/hora", "data hora", "quando", "agendamento"]),
        ("hora", ["hora", "horario", "inicio", "hora inicio", "hora de inicio", "hora inicial", "hora da consulta", "horario da consulta"]),
        ("profissional", ["profissional", "quem atende", "dentista", "medico", "medica", "doutor", "doutora", "dr", "dr(a)", "dr.", "dra", "especialista", "terapeuta"]),
        ("tipo", ["tipo", "tipo de consulta", "procedimento", "servico", "consulta", "tratamento", "atendimento"]),
        ("duracao", ["duracao", "tempo", "minutos", "duracao (min)", "duracao em minutos"]),
        ("fim", ["fim", "termino", "hora fim", "hora final", "hora de termino"])
    ];
    private const int ColunasSemTitulo = 6;

    public async Task<ConferenciaDeAgenda> LerAsync(string? texto, byte[]? arquivo, string? nomeDoArquivo, string? dddPadrao, CancellationToken ct)
    {
        if (arquivo is null && string.IsNullOrWhiteSpace(texto)) throw new RegraDeNegocioException("Cole a agenda ou escolha um arquivo.");
        if (texto?.Length > LeitorDePlanilha.MaxBytes) throw new RegraDeNegocioException("A agenda colada é grande demais. Divida em partes.");
        var linhas = arquivo is not null ? LeitorDePlanilha.DoArquivo(arquivo, nomeDoArquivo, MaxConsultas) : LeitorDePlanilha.DoTexto(texto!, MaxConsultas);
        if (linhas.Count == 0) throw new RegraDeNegocioException("Não há nenhuma linha preenchida.");

        var titulos = linhas[0];
        var campos = titulos.Select(t => (string?)Colunas.FirstOrDefault(c => c.Titulos.Contains(TextoSemAcento.De(t))).Campo).ToArray();
        var ignoradas = new List<string>();
        if (campos.Contains("paciente") && campos.Contains("data"))
        {
            linhas.RemoveAt(0);
            ignoradas.AddRange(titulos.Where((t, i) => campos[i] is null && t.Length > 0 && linhas.Any(l => i < l.Length && l[i].Length > 0)));
            if (linhas.Count == 0) throw new RegraDeNegocioException("A planilha só tem a linha de títulos.");
        }
        else if (campos.Count(c => c is not null) >= 2)
            throw new RegraDeNegocioException($"A planilha tem títulos, mas falta a coluna \"{(campos.Contains("paciente") ? "Data" : "Paciente")}\". Escreva esse nome no título da coluna certa.");
        else campos = Colunas.Take(ColunasSemTitulo).Select(c => (string?)c.Campo).ToArray();

        string? Celula(string[] l, string campo)
        {
            for (var i = 0; i < campos.Length && i < l.Length; i++) if (campos[i] == campo && l[i].Length > 0) return l[i];
            return null;
        }
        var lidas = linhas.Select(l => new LinhaAgenda(Celula(l, "paciente"), Celula(l, "telefone"), Celula(l, "data"), Celula(l, "hora"),
            Celula(l, "profissional"), Celula(l, "tipo"), Celula(l, "duracao") ?? AteOFim(Celula(l, "data"), Celula(l, "hora"), Celula(l, "fim")))).ToList();
        return (await InterpretarAsync(lidas, dddPadrao, null, ignoradas, ct)).Conferencia;
    }

    private static string? AteOFim(string? data, string? hora, string? fim)
    {
        if (fim is null) return null;
        var inicio = DataEHoraDaPlanilha.Ler(data, hora, default).Hora;
        return inicio is { } i && DataEHoraDaPlanilha.Ler(null, fim, default).Hora is { } f && f > i ? ((int)(f - i).TotalMinutes).ToString(CultureInfo.InvariantCulture) : null;
    }

    // ==================================================================== conferir
    public async Task<ConferenciaDeAgenda> ConferirAsync(PedidoDeAgenda pedido, CancellationToken ct) =>
        (await InterpretarAsync(Linhas(pedido), pedido.DddPadrao, Regra(pedido), [], ct)).Conferencia;

    private static IReadOnlyList<LinhaAgenda> Linhas(PedidoDeAgenda pedido)
    {
        var linhas = pedido.Linhas ?? [];
        if (linhas.Count == 0) throw new RegraDeNegocioException("Informe ao menos uma consulta.");
        return linhas.Count <= MaxConsultas ? linhas : throw new RegraDeNegocioException($"No máximo {MaxConsultas} consultas por vez.");
    }

    /// <summary>"Só os marcados" não existe aqui: a planilha da agenda não traz a autorização de cada um.</summary>
    private static RegraDeLembrete? Regra(PedidoDeAgenda pedido) =>
        TextosContatos.Regra.DoTexto(pedido.Regra) is { } r && r != RegraDeLembrete.Marcados ? r : null;

    private sealed record Existente(long Id, string Nome, string? Telefone, bool Ativo);
    private sealed record Quem(long Id, string Nome, int Duracao);
    private sealed record Marcada(long PacienteId, string Paciente, IntervaloLocal Horario, EstadoConsulta Estado);
    /// <summary>A linha depois de lida, ainda sem olhar a agenda.</summary>
    private sealed class Leitura
    {
        public Dictionary<string, string> Erros { get; } = [];
        public List<string> Avisos { get; } = [];
        public List<string> Conflitos { get; } = [];
        public string Situacao { get; set; } = "nova";
        public TelefoneLido Fone { get; set; } = null!;
        public Existente? Cadastrado { get; set; }
        public Paciente? Novo { get; set; }
        public PacienteParecido? Parecido { get; set; }
        public Quem? Profissional { get; set; }
        public Quem? Tipo { get; set; }
        public DateTime? Inicio { get; set; }
        public int Duracao { get; set; }
        public DataEHoraLidas Quando { get; set; } = null!;
    }
    private sealed record Pronta(Consulta Consulta, Paciente? Novo);

    private async Task<(ConferenciaDeAgenda Conferencia, List<Pronta> Prontas)> InterpretarAsync(IReadOnlyList<LinhaAgenda> linhas,
        string? dddPadrao, RegraDeLembrete? regra, IReadOnlyList<string> ignoradas, CancellationToken ct)
    {
        var ddd = Vazio(dddPadrao);
        if (ddd is not null && !TelefoneDeContato.DddExiste(ddd)) throw new RegraDeNegocioException($"O DDD {ddd} não existe.");
        var fuso = await leitor.FusoAsync(ct);
        var agoraLocal = HorarioDaClinica.ParaLocal(Agora, fuso);
        var hoje = DateOnly.FromDateTime(agoraLocal);
        var profissionais = await db.Profissionais.AsNoTracking().Where(p => p.Ativo).OrderBy(p => p.Nome)
            .Select(p => new Quem(p.Id, p.Nome, p.DuracaoPadraoMinutos)).ToListAsync(ct);
        var tipos = await db.TiposConsulta.AsNoTracking().Where(t => t.Ativo).OrderBy(t => t.Id)
            .Select(t => new Quem(t.Id, t.Nome, t.DuracaoMinutos)).ToListAsync(ct);
        var pacientes = await db.Pacientes.AsNoTracking().Where(p => !p.Teste).OrderBy(p => p.Id)
            .Select(p => new Existente(p.Id, p.Nome, p.Telefone, p.Ativo)).ToListAsync(ct);
        var porId = pacientes.ToDictionary(p => p.Id);
        var porNome = pacientes.ToLookup(p => TextoSemAcento.De(p.Nome));
        var porTelefone = pacientes.Where(p => p.Telefone is not null).ToLookup(p => p.Telefone!);

        // O mesmo paciente pode vir com telefone numa linha e sem em outra.
        var telefoneDoNome = linhas.Select(l => (Nome: TextoSemAcento.De(l.Paciente ?? ""), Tel: TelefoneDeContato.Ler(l.Telefone, ddd).Celular))
            .Where(x => x.Tel is not null).ToLookup(x => x.Nome, x => x.Tel!);
        var criados = new Dictionary<string, Paciente>();

        // ---- 1. cada linha sozinha
        var lidas = new List<Leitura>(linhas.Count);
        foreach (var l in linhas)
        {
            var x = new Leitura { Fone = TelefoneDeContato.Ler(l.Telefone, ddd) };
            lidas.Add(x);
            LerPaciente(l, x);
            LerQuando(l, x);
            LerProfissional(l, x);
            LerTipoEDuracao(l, x);
        }

        void LerPaciente(LinhaAgenda l, Leitura x)
        {
            if (x.Fone.Erro is { } e) x.Erros["telefone"] = e;
            x.Avisos.AddRange(x.Fone.Avisos);
            if (l.PacienteId is { } id)
            {
                if (porId.TryGetValue(id, out var escolhido)) x.Cadastrado = escolhido;
                else x.Erros["paciente"] = "Este paciente não está mais no cadastro.";
            }
            else if (string.IsNullOrWhiteSpace(l.Paciente)) x.Erros["paciente"] = "Informe o nome do paciente.";
            else if (x.Fone.Erro is null)
            {
                string nome;
                try { nome = ServicoPacientes.NomeDoPaciente(l.Paciente); }
                catch (RegraDeNegocioException erro) { x.Erros["paciente"] = erro.Message; return; }
                var chave = TextoSemAcento.De(nome);
                var iguais = porNome[chave].ToList();
                var numeros = x.Fone.Celular is { } dele ? [dele] : telefoneDoNome[chave].Distinct().ToList();
                var celular = numeros is [var unico] ? unico : null;
                if (numeros.Count > 1) x.Erros["paciente"] = "A lista tem este nome com telefones diferentes. Informe o telefone.";
                else if (celular is null && iguais.Count > 1) x.Erros["paciente"] = $"Há {iguais.Count} pacientes com este nome. Informe o telefone.";
                else x.Cadastrado = celular is null ? iguais.FirstOrDefault()
                    : iguais.FirstOrDefault(p => p.Telefone == celular) ?? (iguais.Where(p => p.Telefone is null).ToList() is [var semFone] ? semFone : null);
                if (x.Cadastrado is null && !x.Erros.ContainsKey("paciente"))
                {
                    var identidade = $"{chave}|{celular}";
                    if (!criados.TryGetValue(identidade, out var novo))
                        criados[identidade] = novo = new Paciente
                        {
                            Nome = nome, Telefone = celular,
                            Observacao = celular is null && x.Fone.Fixo is not null ? $"Telefone fixo: {x.Fone.Fixo}" : null,
                            AutorizacaoLembrete = regra == RegraDeLembrete.Todos ? AutorizacaoLembrete.Autorizado : AutorizacaoLembrete.SemAutorizacao
                        };
                    x.Novo = novo;
                    if ((celular is null ? null : porTelefone[celular].FirstOrDefault()) is { } outro)
                    {
                        x.Parecido = new(outro.Id, outro.Nome);
                        x.Avisos.Add($"{outro.Nome} usa o mesmo WhatsApp.");
                    }
                    else if (iguais.FirstOrDefault() is { } xara)
                    {
                        x.Parecido = new(xara.Id, xara.Nome);
                        x.Avisos.Add($"Já existe {xara.Nome} com outro telefone.");
                    }
                    if (celular is null) x.Avisos.Add(x.Fone.Fixo is null ? "Sem WhatsApp: a consulta entra, sem lembrete."
                        : $"{x.Fone.Fixo} é telefone fixo e não recebe WhatsApp: vai para a observação do cadastro.");
                }
            }
            if (x.Cadastrado is { Ativo: false }) x.Erros["paciente"] = $"{x.Cadastrado.Nome} está com o cadastro desativado. Reative em Pacientes.";
        }

        void LerQuando(LinhaAgenda l, Leitura x)
        {
            var q = x.Quando = DataEHoraDaPlanilha.Ler(l.Data, l.Hora, hoje);
            if (q.ErroData is { } ed) x.Erros["data"] = ed;
            if (q.ErroHora is { } eh) x.Erros["hora"] = eh;
            if (q.Data is not { } data) return;
            if (data > hoje.AddDays(MaxDiasNaFrente)) { x.Erros["data"] = "Data muito longe. Confira o ano."; return; }
            if (q.Hora is { } hora) x.Inicio = data.ToDateTime(hora);
            if (data < hoje || x.Inicio < agoraLocal)
            {
                // O que já passou não entra: não há por que corrigir o resto da linha.
                x.Situacao = "passada";
                x.Erros.Clear(); x.Avisos.Clear(); x.Parecido = null;
                x.Avisos.Add("Já passou: não entra.");
            }
            else if (q.AnoSuposto) x.Avisos.Add($"A data veio sem ano: vale {data:dd/MM/yyyy}.");
        }

        void LerProfissional(LinhaAgenda l, Leitura x)
        {
            var texto = Vazio(l.Profissional);
            if (l.ProfissionalId is { } id) x.Profissional = profissionais.FirstOrDefault(p => p.Id == id);
            else if (texto is not null) x.Profissional = PeloNome(profissionais, texto);
            else if (profissionais.Count == 1) x.Profissional = profissionais[0];
            if (x.Profissional is null && x.Situacao != "passada")
                x.Erros["profissional"] = profissionais.Count == 0 ? "Cadastre quem atende antes de importar a agenda."
                    : texto is null || l.ProfissionalId is not null ? "Escolha quem atende." : $"\"{texto}\" não está em quem atende. Escolha na lista.";
        }

        void LerTipoEDuracao(LinhaAgenda l, Leitura x)
        {
            var texto = Vazio(l.Tipo);
            if (l.TipoConsultaId is { } id) x.Tipo = tipos.FirstOrDefault(t => t.Id == id);
            else if (texto is not null) x.Tipo = tipos.FirstOrDefault(t => TextoSemAcento.De(t.Nome) == TextoSemAcento.De(texto));
            x.Duracao = x.Tipo?.Duracao ?? x.Profissional?.Duracao ?? 30;
            if (x.Situacao == "passada") return;
            if (Vazio(l.Duracao) is { } d)
            {
                if (DataEHoraDaPlanilha.LerDuracao(d) is { } min && min is >= Profissional.DuracaoMinima and <= Profissional.DuracaoMaxima) x.Duracao = min;
                else x.Erros["duracao"] = $"Duração inválida. De {Profissional.DuracaoMinima} a {Profissional.DuracaoMaxima} minutos.";
            }
            if (texto is not null && x.Tipo is null)
                x.Avisos.Add($"\"{texto}\" não é um tipo cadastrado: entra sem tipo, com {x.Duracao} minutos, e o nome vai para a observação.");
        }

        // ---- 2. contra a agenda e contra as linhas de cima
        var dias = new Dictionary<long, Dictionary<DateOnly, DiaCarregado>>();
        var marcadas = new Dictionary<long, List<Marcada>>();
        foreach (var g in lidas.Where(x => x is { Profissional: not null, Inicio: not null, Situacao: "nova" }).GroupBy(x => x.Profissional!.Id))
        {
            // Uma hora depois da meia-noite pode encostar em consulta da véspera: um dia de folga de cada lado.
            var de = DateOnly.FromDateTime(g.Min(x => x.Inicio!.Value));
            var ate = DateOnly.FromDateTime(g.Max(x => x.Inicio!.Value));
            dias[g.Key] = (await leitor.DiasAsync(g.Key, de, ate, fuso, ct)).ToDictionary(d => d.Data);
            var iniUtc = HorarioDaClinica.ParaUtc(de.AddDays(-1).ToDateTime(TimeOnly.MinValue), fuso);
            var fimUtc = HorarioDaClinica.ParaUtc(ate.AddDays(2).ToDateTime(TimeOnly.MinValue), fuso);
            marcadas[g.Key] = (await db.Consultas.AsNoTracking().Where(c => c.ProfissionalId == g.Key && c.Inicio >= iniUtc && c.Inicio < fimUtc)
                    .Join(db.Pacientes, c => c.PacienteId, p => p.Id, (c, p) => new { c.PacienteId, p.Nome, c.Inicio, c.Fim, c.Estado }).ToListAsync(ct))
                .Select(c => new Marcada(c.PacienteId, c.Nome, new IntervaloLocal(HorarioDaClinica.ParaLocal(c.Inicio, fuso), HorarioDaClinica.ParaLocal(c.Fim, fuso)), c.Estado))
                .ToList();
        }

        var prontas = new List<Pronta>();
        var vistas = new Dictionary<(object Paciente, long Profissional, DateTime Inicio), int>();
        var daLista = new List<(long Profissional, object Paciente, string Nome, int Numero, IntervaloLocal Horario)>();
        var conferidas = new List<ConsultaConferida>(linhas.Count);
        for (var i = 0; i < linhas.Count; i++)
        {
            var (l, x, numero) = (linhas[i], lidas[i], i + 1);
            if (x.Situacao == "nova" && x is { Profissional: { } prof, Inicio: { } inicio } && (x.Cadastrado is not null || x.Novo is not null))
            {
                var pedido = new IntervaloLocal(inicio, inicio.AddMinutes(x.Duracao));
                object quem = x.Cadastrado is { } cad ? cad.Id : x.Novo!;
                var igual = x.Cadastrado is null ? null : marcadas[prof.Id].FirstOrDefault(m => m.PacienteId == x.Cadastrado.Id && m.Horario.Inicio == inicio);
                if (igual is not null)
                {
                    x.Situacao = "ja_na_agenda";
                    x.Erros.Clear(); x.Avisos.Clear();
                    x.Avisos.Add(igual.Estado switch
                    {
                        EstadoConsulta.Cancelada => "Esta consulta já esteve na agenda e foi cancelada: não entra de novo.",
                        EstadoConsulta.Remarcada => "Esta consulta já esteve na agenda e foi remarcada: não entra de novo.",
                        _ => "Já está na agenda, fica como está."
                    });
                }
                else if (l.Incluir && vistas.TryGetValue((quem, prof.Id, inicio), out var antes))
                {
                    x.Situacao = "repetida";
                    x.Erros.Clear(); x.Avisos.Clear();
                    x.Avisos.Add($"Igual à linha {antes}: entra uma vez só.");
                }
                else if (x.Erros.Count == 0)
                {
                    var dia = dias[prof.Id][DateOnly.FromDateTime(inicio)];
                    var ocupam = marcadas[prof.Id].Where(m => TextosConsulta.Ocupam.Contains(m.Estado) && m.Horario.Cruza(pedido)).ToList();
                    var deCima = daLista.Where(m => m.Profissional == prof.Id && m.Horario.Cruza(pedido)).ToList();
                    if (ocupam.Any(m => x.Cadastrado?.Id == m.PacienteId) || deCima.Any(m => m.Paciente.Equals(quem)))
                        x.Erros["hora"] = "Este paciente já tem consulta com este profissional nesse horário.";
                    else
                    {
                        x.Conflitos.AddRange(MotorDeSlots.Conflitos(pedido, dia.Turnos, dia.Feriado is not null, dia.Bloqueios, [], agoraLocal, 0)
                            .Select(c => ServicoHorarios.Descricao(c.Motivo, dia.Feriado)).Distinct());
                        x.Conflitos.AddRange(ocupam.Select(m => $"No mesmo horário de {m.Paciente}, que já está na agenda ({Hora(m.Horario)})."));
                        x.Conflitos.AddRange(deCima.Select(m => $"No mesmo horário de {m.Nome}, na linha {m.Numero} ({Hora(m.Horario)})."));
                    }
                }
            }
            if (x.Situacao == "nova" && x.Erros.Count > 0) x.Situacao = "com_erro";
            else if (x.Situacao == "nova" && x.Conflitos.Count > 0 && !l.Aceitar) x.Situacao = "para_decidir";

            if (l.Incluir && (x.Situacao is "nova" or "para_decidir"))
            {
                object quem = x.Cadastrado is { } cad ? cad.Id : x.Novo!;
                vistas[(quem, x.Profissional!.Id, x.Inicio!.Value)] = numero;
                daLista.Add((x.Profissional.Id, quem, x.Cadastrado?.Nome ?? x.Novo!.Nome, numero, new IntervaloLocal(x.Inicio.Value, x.Inicio.Value.AddMinutes(x.Duracao))));
                prontas.Add(new Pronta(new Consulta
                {
                    PacienteId = x.Cadastrado?.Id ?? 0, ProfissionalId = x.Profissional.Id, TipoConsultaId = x.Tipo?.Id,
                    Inicio = HorarioDaClinica.ParaUtc(x.Inicio.Value, fuso), Fim = HorarioDaClinica.ParaUtc(x.Inicio.Value.AddMinutes(x.Duracao), fuso),
                    // A mesma regra de marcar na agenda: por cima de um conflito é encaixe.
                    Encaixe = x.Conflitos.Count > 0, Estado = EstadoConsulta.Agendada,
                    Observacao = x.Tipo is null && Vazio(l.Tipo) is { } t ? Cortado($"Na planilha: {t}", ServicoConsultas.MaxObservacao) : null
                }, x.Cadastrado is null ? x.Novo : null));
            }
            var novoPaciente = x.Cadastrado is null && x.Novo is not null && x.Situacao is not ("passada" or "repetida");
            conferidas.Add(new ConsultaConferida(numero,
                // Data e hora voltam como a pessoa lê (o Excel manda 46034 e 0.604166).
                l with
                {
                    Data = x.Quando.Data?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? l.Data,
                    Hora = x.Quando.Hora?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? l.Hora,
                    Duracao = DataEHoraDaPlanilha.LerDuracao(l.Duracao)?.ToString(CultureInfo.InvariantCulture) ?? l.Duracao
                },
                x.Situacao, x.Fone.Celular is { } c ? CanonicalizadorTelefone.Formatar(c) : x.Fone.Fixo,
                x.Inicio?.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture), x.Inicio is null ? null : x.Duracao, x.Profissional?.Nome, x.Tipo?.Nome,
                novoPaciente, novoPaciente ? x.Parecido : null, x.Erros, x.Avisos, x.Conflitos));
        }

        var incluidas = conferidas.Where(c => c.Linha.Incluir).ToList();
        int Quantas(string s) => incluidas.Count(c => c.Situacao == s);
        var quando = prontas.Select(p => HorarioDaClinica.ParaLocal(p.Consulta.Inicio, fuso)).ToList();
        IReadOnlyList<NomeSemPar> SemPar(Func<LinhaAgenda, string?> texto, Func<Leitura, bool> falta) => linhas
            .Where((l, i) => l.Incluir && lidas[i].Situacao is not ("passada" or "ja_na_agenda") && Vazio(texto(l)) is not null && falta(lidas[i]))
            .GroupBy(l => TextoSemAcento.De(texto(l)!)).Select(g => new NomeSemPar(texto(g.First())!.Trim(), g.Count())).OrderByDescending(n => n.Linhas).ToList();
        return (new ConferenciaDeAgenda(conferidas, Quantas("nova"), Quantas("para_decidir"), Quantas("ja_na_agenda"), Quantas("repetida"),
            Quantas("passada"), Quantas("com_erro"), prontas.Where(p => p.Novo is not null).Select(p => p.Novo).Distinct().Count(),
            quando.Count == 0 ? null : Dia(DateOnly.FromDateTime(quando.Min())), quando.Count == 0 ? null : Dia(DateOnly.FromDateTime(quando.Max())),
            SemPar(l => l.ProfissionalId is null ? l.Profissional : null, x => x.Profissional is null),
            SemPar(l => l.TipoConsultaId is null ? l.Tipo : null, x => x.Tipo is null), ignoradas), prontas);
    }

    /// <summary>Quem atende pelo nome da planilha: igual, sem o "Dr(a).", ou só parte do nome quando não há dúvida.</summary>
    private static Quem? PeloNome(List<Quem> profissionais, string texto)
    {
        static string[] Partes(string s) => TextoSemAcento.De(s).Split([' ', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p is not ("dr" or "dra" or "a" or "prof" or "profa" or "doutor" or "doutora" or "de" or "da" or "do" or "dos" or "das")).ToArray();
        var pedido = Partes(texto);
        if (pedido.Length == 0) return null;
        var iguais = profissionais.Where(p => Partes(p.Nome).SequenceEqual(pedido)).ToList();
        if (iguais.Count == 0) iguais = profissionais.Where(p => Partes(p.Nome) is var partes && pedido.All(partes.Contains)).ToList();
        return iguais.Count == 1 ? iguais[0] : null;
    }

    // ==================================================================== gravar
    public async Task<AgendaImportada> ImportarAsync(PedidoDeAgenda pedido, CancellationToken ct)
    {
        var linhas = Linhas(pedido);
        var regra = Regra(pedido);
        if (!pedido.Confirmo) throw new RegraDeNegocioException("Confirme que a clínica pode guardar estes dados.");
        var fonte = Cortado(Vazio(pedido.Fonte) ?? "Lista colada", ImportacaoAgenda.MaxFonte);
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await ServicoContatos.TravarAsync(db, contexto.ClinicaId, ct);
            // A mesma trava de quem marca pela agenda, sempre na mesma ordem.
            foreach (var id in await db.Profissionais.Where(p => p.Ativo).OrderBy(p => p.Id).Select(p => p.Id).ToListAsync(ct))
                await ServicoConsultas.TravarAgendaAsync(db, id, ct);
            var (c, prontas) = await InterpretarAsync(linhas, pedido.DddPadrao, regra, [], ct);
            if (c.ComErro > 0)
                throw new RegraDeNegocioException(c.ComErro == 1 ? "Há 1 consulta para corrigir. Nada foi gravado." : $"Há {c.ComErro} consultas para corrigir. Nada foi gravado.");
            if (c.ParaDecidir > 0)
                throw new RegraDeNegocioException(c.ParaDecidir == 1 ? "Há 1 consulta com conflito para decidir. Nada foi gravado." : $"Há {c.ParaDecidir} consultas com conflito para decidir. Nada foi gravado.");
            if (c.PacientesNovos > 0 && regra is null) throw new RegraDeNegocioException("Escolha se os pacientes novos podem receber lembrete.");
            if (prontas.Count == 0) return new AgendaImportada(null, 0, 0, c.JaNaAgenda, c.Passadas);

            var agora = Agora;
            var importacao = new ImportacaoAgenda
            {
                Fonte = fonte, Consultas = prontas.Count, Pacientes = c.PacientesNovos, CriadoPor = contexto.UsuarioId, CriadoEm = agora
            };
            db.ImportacoesAgenda.Add(importacao);
            await db.SaveChangesAsync(ct);
            foreach (var p in prontas.Select(p => p.Novo).OfType<Paciente>().Distinct())
            {
                p.ImportacaoAgendaId = importacao.Id;
                p.CriadoEm = p.AtualizadoEm = agora;
                db.Pacientes.Add(p);
            }
            await db.SaveChangesAsync(ct);
            foreach (var (consulta, novo) in prontas)
            {
                if (novo is not null) consulta.PacienteId = novo.Id;
                consulta.ImportacaoAgendaId = importacao.Id;
                consulta.CriadoEm = consulta.AtualizadoEm = agora;
                consulta.CriadoPor = contexto.UsuarioId;
                db.Consultas.Add(consulta);
            }
            await db.SaveChangesAsync(ct);
            var fuso = await leitor.FusoAsync(ct);
            foreach (var (consulta, _) in prontas)
            {
                db.ConsultasEventos.Add(new ConsultaEvento
                {
                    ConsultaId = consulta.Id, Para = EstadoConsulta.Agendada, Motivo = "importada da agenda antiga", UsuarioId = contexto.UsuarioId, Quando = agora
                });
                await ServicoLembretes.PlanejarAsync(db, consulta, fuso, agora, ct);
            }
            Trilha(AcoesTrilha.AgendaImportada, $"importacao:{importacao.Id}:{prontas.Count}:encaixes:{prontas.Count(p => p.Consulta.Encaixe)}");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            await AvisarAsync(prontas.Select(p => p.Consulta.ProfissionalId));
            return new AgendaImportada(importacao.Id, prontas.Count, c.PacientesNovos, c.JaNaAgenda, c.Passadas);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException
                                          { SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ExclusionViolation })
        {
            throw new RegraDeNegocioException("A agenda mudou agora há pouco. Confira a lista de novo. Nada foi gravado.", conflito: true);
        }
    }

    // ==================================================================== o dono confere e libera
    private IQueryable<Consulta> Futuras(long id)
    {
        var agora = Agora;
        return db.Consultas.Where(c => c.ImportacaoAgendaId == id && c.Inicio > agora
                                       && (c.Estado == EstadoConsulta.Agendada || c.Estado == EstadoConsulta.Confirmada));
    }

    public async Task<AgendaParaConferir> ParaConferirAsync(long id, CancellationToken ct)
    {
        var importacao = await AbertaAsync(id, ct);
        var fuso = await leitor.FusoAsync(ct);
        var agora = Agora;
        var cfg = await ServicoLembretes.ConfiguracaoAsync(db, ct);
        var linhas = await (
                from c in Futuras(id)
                join p in db.Pacientes on c.PacienteId equals p.Id
                join prof in db.Profissionais on c.ProfissionalId equals prof.Id
                from t in db.TiposConsulta.Where(t => t.Id == c.TipoConsultaId).DefaultIfEmpty()
                orderby c.Inicio, prof.Nome
                select new
                {
                    c.Id, c.Inicio, c.Encaixe, Paciente = p.Nome, p.Telefone, p.AutorizacaoLembrete, Profissional = prof.Nome, Tipo = t == null ? null : t.Nome,
                    NaoQuer = db.NumerosListaNegra.Any(n => n.TelefoneChave == p.Telefone)
                }).AsNoTracking().ToListAsync(ct);
        var consultas = linhas.Select(x =>
        {
            var local = HorarioDaClinica.ParaLocal(x.Inicio, fuso);
            var haTempo = new[] { TipoLembrete.D1, TipoLembrete.H2 }.Any(t =>
                AgendaDeLembretes.Planejar(t, local, cfg.JanelaInicio, cfg.JanelaFim) is { } h && HorarioDaClinica.ParaUtc(h, fuso) > agora);
            var sem = x.Telefone is null ? "sem WhatsApp" : x.NaoQuer ? "este número pediu para não receber"
                : x.AutorizacaoLembrete == AutorizacaoLembrete.Recusado ? "não aceita receber" : x.AutorizacaoLembrete == AutorizacaoLembrete.SemAutorizacao ? "falta autorizar"
                : haTempo ? null : "já passou da hora do lembrete";
            return (Dia: DateOnly.FromDateTime(local), Dto: new ConsultaParaConferir(x.Id, local.ToString("HH:mm", CultureInfo.InvariantCulture), x.Paciente, x.Profissional, x.Tipo, x.Encaixe, sem));
        }).ToList();
        return new AgendaParaConferir(id, importacao.LiberadaEm is not null, consultas.Count, consultas.Count(c => c.Dto.SemLembretePorque is null),
            cfg.Ativo ? null : "Os lembretes da clínica estão desligados. Mesmo liberados, só saem depois de ligar em Clínica, Lembretes.",
            consultas.GroupBy(c => c.Dia).Select(g => new DiaParaConferir(Dia(g.Key), g.Select(c => c.Dto).ToList())).ToList());
    }

    public async Task<LembretesLiberados> LiberarAsync(long id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await ServicoContatos.TravarAsync(db, contexto.ClinicaId, ct);
        var importacao = await AbertaAsync(id, ct);
        if (importacao.LiberadaEm is not null) throw new RegraDeNegocioException("Os lembretes desta agenda já foram liberados.", conflito: true);
        importacao.LiberadaEm = Agora;
        importacao.LiberadaPor = contexto.UsuarioId;
        await db.SaveChangesAsync(ct);

        var consultas = await SoltarLembretesAsync(id, ct);
        var pendentes = db.ChangeTracker.Entries<Lembrete>().Count(e => e.State == EntityState.Added && e.Entity.Estado == EstadoLembrete.Pendente);
        Trilha(AcoesTrilha.AgendaImportadaLiberada, $"importacao:{id}:{consultas}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new LembretesLiberados(consultas, pendentes);
    }

    /// <summary>Os parados nascem de novo, com o horário de envio de hoje da clínica; o que já passou da hora não
    /// volta. Quem chama já marcou a importação como liberada. Devolve quantas consultas futuras há.</summary>
    private async Task<int> SoltarLembretesAsync(long id, CancellationToken ct)
    {
        var consultas = await Futuras(id).AsNoTracking().ToListAsync(ct);
        var ids = consultas.Select(c => c.Id).ToList();
        await db.Lembretes.Where(l => ids.Contains(l.ConsultaId) && l.Estado == EstadoLembrete.Descartado && l.Motivo == ImportacaoAgenda.LembreteParado)
            .ExecuteDeleteAsync(ct);
        var comLembrete = (await db.Lembretes.Where(l => ids.Contains(l.ConsultaId)).Select(l => l.ConsultaId).ToListAsync(ct)).ToHashSet();
        var fuso = await leitor.FusoAsync(ct);
        foreach (var c in consultas.Where(c => !comLembrete.Contains(c.Id))) await ServicoLembretes.PlanejarAsync(db, c, fuso, Agora, ct);
        return consultas.Count;
    }

    // ==================================================================== desfazer
    /// <summary>A consulta futura em que ninguém mexeu e que nenhuma mensagem citou.</summary>
    private IQueryable<Consulta> Intactas(long id)
    {
        var agora = Agora;
        return db.Consultas.Where(c => c.ImportacaoAgendaId == id && c.Estado == EstadoConsulta.Agendada && c.Inicio > agora && c.AtualizadoEm == c.CriadoEm
            && !db.Lembretes.Any(l => l.ConsultaId == c.Id && l.Estado != EstadoLembrete.Pendente && l.Estado != EstadoLembrete.Descartado)
            && !db.RespostasPaciente.Any(r => r.ConsultaId == c.Id) && !db.LinksRemarcacao.Any(k => k.ConsultaId == c.Id)
            && !db.RegistrosClinicos.Any(r => r.ConsultaId == c.Id) && !db.ListaEspera.Any(e => e.ConsultaId == c.Id)
            && !db.Vagas.Any(v => v.ConsultaOrigemId == c.Id || v.ConsultaId == c.Id)
            && !db.Consultas.Any(o => o.OrigemId == c.Id || o.RetornoDeId == c.Id));
    }

    public async Task<EfeitoNaAgenda> EfeitoAsync(long id, CancellationToken ct)
    {
        await AbertaAsync(id, ct);
        return (await EfeitoDeAsync(id, ct)).Efeito;
    }

    private async Task<(EfeitoNaAgenda Efeito, List<long> Consultas)> EfeitoDeAsync(long id, CancellationToken ct)
    {
        var agora = Agora;
        var saem = await Intactas(id).Select(c => c.Id).ToListAsync(ct);
        var ficam = db.Consultas.Where(c => c.ImportacaoAgendaId == id && !saem.Contains(c.Id));
        var passadas = await ficam.CountAsync(c => c.Inicio <= agora, ct);
        var mexidas = await ficam.CountAsync(ct) - passadas;
        var motivos = new List<string>();
        if (passadas > 0) motivos.Add(passadas == 1 ? "1 já aconteceu" : $"{passadas} já aconteceram");
        if (mexidas > 0) motivos.Add(mexidas == 1 ? "1 já foi alterada ou teve mensagem enviada" : $"{mexidas} já foram alteradas ou tiveram mensagem enviada");
        // O mesmo critério de apagar cadastro, como se as consultas que saem já não existissem.
        var pacientes = await db.Pacientes.CountAsync(p => p.ImportacaoAgendaId == id && p.AtualizadoEm == p.CriadoEm
            && !db.Consultas.Any(c => c.PacienteId == p.Id && !saem.Contains(c.Id)) && !db.ListaEspera.Any(e => e.PacienteId == p.Id)
            && !db.RegistrosClinicos.Any(r => r.PacienteId == p.Id) && !db.DocumentosClinicos.Any(d => d.PacienteId == p.Id)
            && !db.SolicitacoesTitular.Any(s => s.PacienteId == p.Id), ct);
        return (new EfeitoNaAgenda(saem.Count, passadas + mexidas, pacientes, motivos), saem);
    }

    public async Task<EfeitoNaAgenda> DesfazerAsync(long id, CancellationToken ct)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await ServicoContatos.TravarAsync(db, contexto.ClinicaId, ct);
            var importacao = await AbertaAsync(id, ct);
            var profissionais = await db.Consultas.Where(c => c.ImportacaoAgendaId == id).Select(c => c.ProfissionalId).Distinct().OrderBy(p => p).ToListAsync(ct);
            foreach (var p in profissionais) await ServicoConsultas.TravarAgendaAsync(db, p, ct);
            var (efeito, saem) = await EfeitoDeAsync(id, ct);
            if (efeito.Apagar == 0) throw new RegraDeNegocioException("Não há o que desfazer: todas as consultas desta importação já estão em uso.", conflito: true);
            // Lembrete que começou a sair neste instante fica de fora do DELETE, e o banco recusa apagar a consulta dele.
            await db.Lembretes.Where(l => saem.Contains(l.ConsultaId) && (l.Estado == EstadoLembrete.Pendente || l.Estado == EstadoLembrete.Descartado)).ExecuteDeleteAsync(ct);
            await db.ConsultasEventos.Where(e => saem.Contains(e.ConsultaId)).ExecuteDeleteAsync(ct);
            var apagadas = await db.Consultas.Where(c => saem.Contains(c.Id) && c.Estado == EstadoConsulta.Agendada && c.AtualizadoEm == c.CriadoEm).ExecuteDeleteAsync(ct);
            if (apagadas != saem.Count) throw MudouAgora();
            var pacientes = await ServicoContatos.SemUso(db, db.Pacientes.Where(p => p.ImportacaoAgendaId == id)).ExecuteDeleteAsync(ct);
            importacao.DesfeitaEm = Agora;
            importacao.DesfeitaPor = contexto.UsuarioId;
            importacao.Apagadas = apagadas;
            if (importacao.LiberadaEm is null)
            {
                // As que ficam são as que alguém da clínica já mexeu, uma a uma: viram consulta comum, com lembrete.
                importacao.LiberadaEm = importacao.DesfeitaEm;
                importacao.LiberadaPor = contexto.UsuarioId;
                await db.SaveChangesAsync(ct);
                await SoltarLembretesAsync(id, ct);
            }
            Trilha(AcoesTrilha.AgendaImportadaDesfeita, $"importacao:{id}:{apagadas}");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            await AvisarAsync(profissionais);
            return efeito with { PacientesQueSaem = pacientes };
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation) { throw MudouAgora(); }
    }

    private static RegraDeNegocioException MudouAgora() => new("Uma destas consultas acabou de ser usada. Nada foi desfeito; tente de novo.", conflito: true);

    private async Task<ImportacaoAgenda> AbertaAsync(long id, CancellationToken ct)
    {
        var i = await db.ImportacoesAgenda.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NaoEncontradoException("Importação não encontrada.");
        return i.DesfeitaEm is null ? i : throw new RegraDeNegocioException("Esta importação já foi desfeita.", conflito: true);
    }

    // ==================================================================== a tela
    public async Task<TelaDeAgenda> TelaAsync(CancellationToken ct)
    {
        var fuso = await leitor.FusoAsync(ct);
        var feitas = await (
                from i in db.ImportacoesAgenda
                join u in db.Usuarios on i.CriadoPor equals u.Id
                from l in db.Usuarios.Where(l => l.Id == i.LiberadaPor).DefaultIfEmpty()
                from d in db.Usuarios.Where(d => d.Id == i.DesfeitaPor).DefaultIfEmpty()
                orderby i.Id descending
                select new { i, Por = u.Nome, LiberadaPor = l == null ? null : l.Nome, DesfeitaPor = d == null ? null : d.Nome })
            .AsNoTracking().Take(50).ToListAsync(ct);
        return new TelaDeAgenda(await ServicoContatos.DddSugeridoAsync(db, ct), MaxConsultas,
            await db.Profissionais.AsNoTracking().Where(p => p.Ativo).OrderBy(p => p.Nome).Select(p => new OpcaoDaAgenda(p.Id, p.Nome)).ToListAsync(ct),
            await db.TiposConsulta.AsNoTracking().Where(t => t.Ativo).OrderBy(t => t.Nome).Select(t => new OpcaoDaAgenda(t.Id, t.Nome)).ToListAsync(ct),
            feitas.Select(x => new ImportacaoDeAgendaFeita(x.i.Id, x.i.DesfeitaEm is not null ? "desfeita" : x.i.LiberadaEm is not null ? "liberada" : "aguardando",
                Local(x.i.CriadoEm, fuso), x.Por, x.i.Fonte, x.i.Consultas, x.i.Pacientes,
                x.i.LiberadaEm is { } le ? Local(le, fuso) : null, x.LiberadaPor, x.i.DesfeitaEm is { } de ? Local(de, fuso) : null, x.DesfeitaPor, x.i.Apagadas)).ToList());
    }

    // ==================================================================== apoio
    private async Task AvisarAsync(IEnumerable<long> profissionais)
    {
        foreach (var p in profissionais.Distinct()) await avisos.AgendaMudouAsync(contexto.ClinicaId, p);
    }

    private void Trilha(string acao, string alvo) => ServicoTrilha.Registrar(db, relogio, contexto.ClinicaId, contexto.UsuarioId, acao, alvo);
    private DateTime Agora => relogio.GetUtcNow().UtcDateTime;
    private static string? Vazio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Cortado(string s, int max) => s.Length > max ? s[..max] : s;
    private static string Hora(IntervaloLocal i) => $"{i.Inicio:HH:mm} às {i.Fim:HH:mm}";
    private static string Dia(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Local(DateTime utc, string fuso) => HorarioDaClinica.ParaLocal(utc, fuso).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
}
