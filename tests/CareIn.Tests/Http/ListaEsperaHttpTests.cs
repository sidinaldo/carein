using System.Net;
using System.Net.Http.Json;
using System.Text;
using CareIn.Core.Entidades;
using CareIn.Infra.Servicos;
using CareIn.Tests.Infra;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CareIn.Tests.Http;

/// <summary>===================== FASE 3, BLOCO 4: A LISTA DE ESPERA =====================
///
/// O teste da fase: o paciente cancela pelo WhatsApp → a vaga abre → a lista recebe a oferta → o
/// aceite reserva sem conflito. E o resto: prazo vencido passa ao próximo (e o atrasado fica
/// sabendo), recusar mantém o lugar, sair tira, preferência de turno, horário ocupado no meio,
/// oferta manual com registro, mensagem que não sai vira "ligar", lista desligada não abre vaga, e
/// isolamento entre clínicas.
/// ==========================================================================================</summary>
[Collection("banco")]
public sealed class ListaEsperaHttpTests(ApiComWhatsappDeTeste api) : IClassFixture<ApiComWhatsappDeTeste>
{
    private sealed record Prof(long Id);
    private sealed record Pac(long Id);
    private sealed record Consulta(long Id, string Estado, string Inicio, long PacienteId, string Canal);
    private sealed record Entrada(long Id, int? Posicao, long PacienteId, string Paciente, string Turno, string Estado, List<int> Dias);
    private sealed record Oferta(long Id, long EntradaId, string Paciente, string Estado, string Origem, string? Motivo, string? Por);
    private sealed record VagaR(long Id, string Inicio, string Estado, long? ConsultaId, List<Oferta> Ofertas);
    private sealed record Lista(bool Ativa, List<Entrada> Entradas, List<VagaR> Vagas);
    private sealed record Recusa(string Erro);

    private static readonly string Dia = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3)).AddDays(7).ToString("yyyy-MM-dd");

    private sealed record Cenario(Semente.ClinicaSemeada Clinica, HttpClient Dono, long Prof, Conexao Qr);

    private async Task<Cenario> ClinicaAsync(string marca, bool listaLigada = true)
    {
        var c = await Semente.ClinicaAsync(marca);
        var dono = await api.ComoAsync(c.Dono.Email);
        var p = (await (await dono.PostAsJsonAsync("/api/profissionais", new { nome = "Dra. Lia", duracaoPadraoMinutos = 30 }))
            .Content.ReadFromJsonAsync<Prof>())!;
        (await dono.PutAsJsonAsync($"/api/profissionais/{p.Id}/grade", new
        {
            turnos = Enumerable.Range(0, 7).Select(d => new { diaSemana = d, inicio = "08:00", fim = "18:00" })
        })).EnsureSuccessStatusCode();
        (await dono.PutAsJsonAsync("/api/clinica", new
        {
            nome = $"Clínica {marca}", fusoHorario = "America/Fortaleza", portalAtivo = true, portalExigeAprovacao = false
        })).EnsureSuccessStatusCode();
        var qr = new Conexao
        {
            ClinicaId = c.Id, Nome = "Recepção", Canal = CanalWhatsapp.Evolution, InstanceName = $"carein-{Guid.NewGuid():N}",
            Status = StatusConexao.Conectado
        };
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel()))
        {
            db.Conexoes.Add(qr);
            await db.SaveChangesAsync();
        }
        if (listaLigada) await ConfigurarAsync(dono, true);
        return new Cenario(c, dono, p.Id, qr);
    }

    private static async Task ConfigurarAsync(HttpClient dono, bool ativo, int prazo = 60) =>
        (await dono.PutAsJsonAsync("/api/lista-espera/configuracao",
            new { ativo, prazoMinutos = prazo, conexaoId = (long?)null, modeloId = (long?)null })).EnsureSuccessStatusCode();

    private static async Task<long> PacienteAsync(HttpClient dono, string nome, string telefone) =>
        (await (await dono.PostAsJsonAsync("/api/pacientes", new { nome, telefone })).Content.ReadFromJsonAsync<Pac>())!.Id;

    private static async Task<Entrada> NaListaAsync(Cenario c, long pacienteId, string turno = "qualquer", int[]? dias = null)
    {
        var r = await c.Dono.PostAsJsonAsync("/api/lista-espera",
            new { pacienteId, profissionalId = c.Prof, especialidadeId = (long?)null, dias, turno, observacao = (string?)null });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<Entrada>())!;
    }

    private static async Task<Consulta> MarcarAsync(Cenario c, long pacienteId, string hora)
    {
        var r = await c.Dono.PostAsJsonAsync("/api/consultas", new { profissionalId = c.Prof, pacienteId, inicio = $"{Dia}T{hora}" });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<Consulta>())!;
    }

    private static async Task CancelarAsync(Cenario c, long consultaId) =>
        (await c.Dono.PostAsJsonAsync($"/api/consultas/{consultaId}/estado", new { estado = "cancelada" })).EnsureSuccessStatusCode();

    private async Task RodarListaAsync(Cenario c)
    {
        using var escopo = api.Services.CreateScope();
        await escopo.ServiceProvider.GetRequiredService<ProcessadorListaEspera>().ProcessarAsync(c.Clinica.Id, default);
    }

    private static async Task<Lista> ListaAsync(Cenario c) => (await c.Dono.GetFromJsonAsync<Lista>("/api/lista-espera"))!;

    private static string Jid(string digitos) => $"55{digitos}@s.whatsapp.net";

    private async Task EscreverAsync(Cenario c, string digitos, string texto)
    {
        var payload = PayloadEvolution.Mensagem(c.Qr.InstanceName, Jid(digitos), "R-" + Guid.NewGuid().ToString("N"), texto,
            timestamp: DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 1);
        var pedido = new HttpRequestMessage(HttpMethod.Post, "/api/webhook/evolution")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        pedido.Headers.Add("X-CareIn-Segredo", ApiDeTeste.SegredoEvolution);
        Assert.Equal(HttpStatusCode.OK, (await api.CreateClient().SendAsync(pedido)).StatusCode);
    }

    private static async Task<List<string>> SaidasParaAsync(Cenario c, string digitos)
    {
        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        return await db.Mensagens.Where(m => m.Direcao == DirecaoMensagem.Saida
                                             && db.Conversas.Any(x => x.Id == m.ConversaId && x.TelefoneChave.EndsWith(digitos)))
            .OrderBy(m => m.Id).Select(m => m.Texto!).ToListAsync();
    }

    /// <summary>Uma vaga às 09:00 (consulta de outro paciente cancelada pela recepção).</summary>
    private static async Task<long> VagaAsync(Cenario c, string hora = "09:00")
    {
        var outro = await PacienteAsync(c.Dono, "Ivo Neto " + hora.Replace(":", ""), "(84) 97777-" + hora.Replace(":", ""));
        var consulta = await MarcarAsync(c, outro, hora);
        await CancelarAsync(c, consulta.Id);
        return consulta.Id;
    }

    // ==================================================================== o teste da fase
    [Fact]
    public async Task FASE_CANCELOU_NO_WHATSAPP_A_LISTA_RECEBE_A_OFERTA_E_O_ACEITE_RESERVA_SEM_CONFLITO()
    {
        var c = await ClinicaAsync("ListaFase");
        (await c.Dono.PutAsJsonAsync("/api/lembretes/configuracao", new
        {
            ativo = true, vesperaAtivo = true, duasHorasAtivo = true, conexaoId = (long?)null, modeloVesperaId = (long?)null,
            modeloDuasHorasId = (long?)null, janelaInicio = "08:00", janelaFim = "20:00"
        })).EnsureSuccessStatusCode();

        // Marta marca pelo portal, recebe o lembrete e cancela respondendo "2".
        (await api.CreateClient().PostAsJsonAsync($"/api/portal/{c.Clinica.Slug}/marcar",
            new { profissionalId = c.Prof, inicio = $"{Dia}T09:00", nome = "Marta Lopes", whatsapp = "(84) 98888-7777" }))
            .EnsureSuccessStatusCode();
        long consultaMarta;
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
        {
            consultaMarta = await db.Consultas.Where(x => x.ProfissionalId == c.Prof).Select(x => x.Id).SingleAsync();
            await db.Lembretes.Where(l => l.ConsultaId == consultaMarta && l.Tipo == TipoLembrete.D1)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.ProximaTentativaEm, DateTime.UtcNow.AddMinutes(-1)));
        }
        // Paulo espera na lista pela Dra. Lia.
        var paulo = await PacienteAsync(c.Dono, "Paulo Reis", "(84) 98888-6666");
        await NaListaAsync(c, paulo);

        Assert.Equal(1, await api.RodarLembretesAsync(c.Clinica.Id));
        await EscreverAsync(c, "84988887777", "2");
        await api.RodarRespostasAsync(c.Clinica.Id);

        var lista = await ListaAsync(c);
        var vaga = Assert.Single(lista.Vagas);
        Assert.Equal("aberta", vaga.Estado);
        Assert.Equal($"{Dia}T09:00", vaga.Inicio);

        // A rodada oferece a Paulo.
        await RodarListaAsync(c);
        var oferta = (await SaidasParaAsync(c, "84988886666")).Single();
        Assert.Contains("Abriu um horário com Dra. Lia", oferta);
        Assert.Contains("Responda 1 para ficar com o horário", oferta);
        lista = await ListaAsync(c);
        Assert.Equal("ofertada", Assert.Single(lista.Vagas.Single().Ofertas).Estado);
        Assert.Equal("ofertada", lista.Entradas.Single().Estado);

        // Paulo aceita: reserva, sem conflito.
        await EscreverAsync(c, "84988886666", "1");
        Assert.Equal(1, await api.RodarRespostasAsync(c.Clinica.Id));

        lista = await ListaAsync(c);
        var v = lista.Vagas.Single();
        Assert.Equal("preenchida", v.Estado);
        Assert.Equal("aceita", v.Ofertas.Single().Estado);
        Assert.Equal("atendida", lista.Entradas.Single().Estado);
        var nova = (await c.Dono.GetFromJsonAsync<List<Consulta>>($"/api/consultas?de={Dia}"))!
            .Single(x => x.Estado == "agendada");
        Assert.Equal(paulo, nova.PacienteId);
        Assert.Equal($"{Dia}T09:00", nova.Inicio);
        Assert.Equal("lista", nova.Canal);
        Assert.Equal(v.ConsultaId, nova.Id);
        Assert.StartsWith("Pronto! Sua consulta ficou marcada", (await SaidasParaAsync(c, "84988886666")).Last());

        await using var db2 = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        var r = await db2.RespostasPaciente.OrderBy(x => x.Id).LastAsync();
        Assert.Equal("aceitar", r.Intencao);
        Assert.Equal(nova.Id, r.ConsultaId);
        Assert.NotNull(r.OfertaId);
        // A consulta nova ganha os lembretes como qualquer outra.
        Assert.True(await db2.Lembretes.AnyAsync(l => l.ConsultaId == nova.Id));
    }

    // ==================================================================== o prazo
    [Fact]
    public async Task PRAZO_VENCIDO_PASSA_AO_PROXIMO_E_O_ATRASADO_FICA_SABENDO()
    {
        var c = await ClinicaAsync("ListaPrazo");
        var paulo = await PacienteAsync(c.Dono, "Paulo Reis", "(84) 98888-6666");
        var rita = await PacienteAsync(c.Dono, "Rita Dias", "(84) 98888-5555");
        await NaListaAsync(c, paulo);
        await NaListaAsync(c, rita);
        await VagaAsync(c);
        await RodarListaAsync(c);
        Assert.Single(await SaidasParaAsync(c, "84988886666"));
        Assert.Empty(await SaidasParaAsync(c, "84988885555"));

        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
            await db.OfertasVaga.ExecuteUpdateAsync(s => s.SetProperty(o => o.PrazoAte, DateTime.UtcNow.AddMinutes(-1)));
        await RodarListaAsync(c);

        var lista = await ListaAsync(c);
        var ofertas = lista.Vagas.Single().Ofertas;
        Assert.Equal(["expirada", "ofertada"], ofertas.Select(o => o.Estado));
        Assert.Equal("Rita Dias", ofertas[1].Paciente);
        Assert.Single(await SaidasParaAsync(c, "84988885555"));
        // Paulo volta a esperar, no MESMO lugar (primeiro da fila).
        var ePaulo = lista.Entradas.Single(e => e.PacienteId == paulo);
        Assert.Equal("aguardando", ePaulo.Estado);
        Assert.Equal(1, ePaulo.Posicao);

        // Paulo responde atrasado: fica sabendo, e nada é marcado.
        await EscreverAsync(c, "84988886666", "sim, quero");
        await api.RodarRespostasAsync(c.Clinica.Id);
        Assert.Equal(ServicoListaEspera.PrazoPassou, (await SaidasParaAsync(c, "84988886666")).Last());
        Assert.Equal("ofertada", (await ListaAsync(c)).Vagas.Single().Ofertas[1].Estado);
    }

    // ==================================================================== recusar e sair
    [Fact]
    public async Task RECUSAR_MANTEM_O_LUGAR_E_SAIR_TIRA_DA_LISTA()
    {
        var c = await ClinicaAsync("ListaRecusa");
        var paulo = await PacienteAsync(c.Dono, "Paulo Reis", "(84) 98888-6666");
        var rita = await PacienteAsync(c.Dono, "Rita Dias", "(84) 98888-5555");
        await NaListaAsync(c, paulo);
        await NaListaAsync(c, rita);

        await VagaAsync(c, "09:00");
        await RodarListaAsync(c);
        await EscreverAsync(c, "84988886666", "2");
        await api.RodarRespostasAsync(c.Clinica.Id);
        Assert.StartsWith("Tudo bem! Você continua na lista", (await SaidasParaAsync(c, "84988886666")).Last());

        var lista = await ListaAsync(c);
        Assert.Equal("aguardando", lista.Entradas.Single(e => e.PacienteId == paulo).Estado);
        Assert.Equal(1, lista.Entradas.Single(e => e.PacienteId == paulo).Posicao);
        Assert.Equal("recusada", lista.Vagas.Single().Ofertas[0].Estado);

        // A vaga segue para Rita; a próxima vaga volta a Paulo (que manteve o lugar), e ele sai.
        await RodarListaAsync(c);
        Assert.Equal("Rita Dias", (await ListaAsync(c)).Vagas.Single().Ofertas[1].Paciente);
        await VagaAsync(c, "10:00");
        await RodarListaAsync(c);
        var segunda = (await ListaAsync(c)).Vagas.Single(v => v.Inicio.EndsWith("10:00"));
        Assert.Equal("Paulo Reis", segunda.Ofertas.Single().Paciente);

        await EscreverAsync(c, "84988886666", "3");
        await api.RodarRespostasAsync(c.Clinica.Id);
        lista = await ListaAsync(c);
        Assert.Equal("saiu", lista.Entradas.Single(e => e.PacienteId == paulo).Estado);
        Assert.Null(lista.Entradas.Single(e => e.PacienteId == paulo).Posicao);
        Assert.StartsWith("Pronto, você saiu da lista", (await SaidasParaAsync(c, "84988886666")).Last());
    }

    // ==================================================================== quem combina
    [Fact]
    public async Task SO_RECEBE_QUEM_COMBINA_COM_TURNO_E_DIA_E_NAO_O_DONO_DA_CONSULTA_CANCELADA()
    {
        var c = await ClinicaAsync("ListaTurno");
        var tarde = await PacienteAsync(c.Dono, "Tânia Tarde", "(84) 98888-1111");
        var outroDia = await PacienteAsync(c.Dono, "Diego Dia", "(84) 98888-2222");
        var dono = await PacienteAsync(c.Dono, "Olga Origem", "(84) 98888-3333");
        var manha = await PacienteAsync(c.Dono, "Mário Manhã", "(84) 98888-4444");
        var diaDaVaga = (int)DateOnly.Parse(Dia).DayOfWeek;
        await NaListaAsync(c, tarde, "tarde");
        await NaListaAsync(c, outroDia, "qualquer", [(diaDaVaga + 1) % 7]);
        await NaListaAsync(c, dono);
        await NaListaAsync(c, manha, "manha", [diaDaVaga]);

        var consulta = await MarcarAsync(c, dono, "09:00");
        await CancelarAsync(c, consulta.Id);
        await RodarListaAsync(c);

        Assert.Equal("Mário Manhã", (await ListaAsync(c)).Vagas.Single().Ofertas.Single().Paciente);
    }

    private sealed record VagaDaConsulta(bool Ativa, VagaR? Vaga, List<Entrada> Candidatos, string? Motivo);

    [Fact]
    public async Task AO_CANCELAR_O_PAINEL_VE_A_VAGA_E_SO_QUEM_COMBINA_NA_ORDEM_DA_FILA()
    {
        var c = await ClinicaAsync("ListaDaConsulta");
        var tarde = await PacienteAsync(c.Dono, "Tânia Tarde", "(84) 98888-1111");
        var dono = await PacienteAsync(c.Dono, "Olga Origem", "(84) 98888-3333");
        var manha = await PacienteAsync(c.Dono, "Mário Manhã", "(84) 98888-4444");
        var qualquer = await PacienteAsync(c.Dono, "Quitéria Qualquer", "(84) 98888-5555");
        await NaListaAsync(c, tarde, "tarde");
        await NaListaAsync(c, dono);
        await NaListaAsync(c, manha, "manha");
        await NaListaAsync(c, qualquer);

        var consulta = await MarcarAsync(c, dono, "09:00");
        await CancelarAsync(c, consulta.Id);
        var v = (await c.Dono.GetFromJsonAsync<VagaDaConsulta>($"/api/lista-espera/vagas/da-consulta/{consulta.Id}"))!;
        Assert.True(v.Ativa);
        Assert.NotNull(v.Vaga);
        Assert.Equal(["Mário Manhã", "Quitéria Qualquer"], v.Candidatos.Select(x => x.Paciente));
        Assert.Null(v.Motivo);

        // Consulta que não abriu vaga (não cancelada): o painel recebe o motivo, não um erro.
        var outra = await MarcarAsync(c, tarde, "15:00");
        var sem = (await c.Dono.GetFromJsonAsync<VagaDaConsulta>($"/api/lista-espera/vagas/da-consulta/{outra.Id}"))!;
        Assert.Null(sem.Vaga);
        Assert.NotNull(sem.Motivo);

        // Outra clínica: 404, igual a inexistente.
        var b = await ClinicaAsync("ListaDaConsultaB");
        Assert.Equal(HttpStatusCode.NotFound, (await b.Dono.GetAsync($"/api/lista-espera/vagas/da-consulta/{consulta.Id}")).StatusCode);
    }

    // ==================================================================== ocupado no meio
    [Fact]
    public async Task HORARIO_OCUPADO_ANTES_DO_ACEITE_AVISA_E_MANTEM_NA_LISTA()
    {
        var c = await ClinicaAsync("ListaOcupa");
        var paulo = await PacienteAsync(c.Dono, "Paulo Reis", "(84) 98888-6666");
        await NaListaAsync(c, paulo);
        await VagaAsync(c);
        await RodarListaAsync(c);

        // A recepção marca outra pessoa no horário enquanto a oferta está em aberto.
        var ana = await PacienteAsync(c.Dono, "Ana Balcão", "(84) 98888-9999");
        await MarcarAsync(c, ana, "09:00");

        await EscreverAsync(c, "84988886666", "1");
        await api.RodarRespostasAsync(c.Clinica.Id);

        Assert.StartsWith("Que pena: esse horário acabou de ser ocupado", (await SaidasParaAsync(c, "84988886666")).Last());
        var lista = await ListaAsync(c);
        Assert.Equal("perdida", lista.Vagas.Single().Estado);
        Assert.Equal("perdida", lista.Vagas.Single().Ofertas.Single().Estado);
        Assert.Equal("aguardando", lista.Entradas.Single().Estado);
        var consultas = (await c.Dono.GetFromJsonAsync<List<Consulta>>($"/api/consultas?de={Dia}"))!;
        Assert.Single(consultas, x => x.Estado == "agendada");
    }

    // ==================================================================== manual e "ligar"
    [Fact]
    public async Task OFERTA_MANUAL_FICA_REGISTRADA_E_NAO_PASSA_POR_CIMA_DE_OUTRA_EM_ABERTO()
    {
        var c = await ClinicaAsync("ListaManual");
        var paulo = await PacienteAsync(c.Dono, "Paulo Reis", "(84) 98888-6666");
        var rita = await PacienteAsync(c.Dono, "Rita Dias", "(84) 98888-5555");
        await NaListaAsync(c, paulo);
        var eRita = await NaListaAsync(c, rita);
        // Lista desligada na hora da oferta: a rodada não oferece; a recepção escolhe Rita.
        await VagaAsync(c);
        await ConfigurarAsync(c.Dono, false);
        await RodarListaAsync(c);
        var vaga = (await ListaAsync(c)).Vagas.Single();
        Assert.Empty(vaga.Ofertas);

        var r = await c.Dono.PostAsJsonAsync($"/api/lista-espera/vagas/{vaga.Id}/ofertar", new { entradaId = eRita.Id });
        r.EnsureSuccessStatusCode();
        var o = (await r.Content.ReadFromJsonAsync<VagaR>())!.Ofertas.Single();
        Assert.Equal(("manual", "ofertada", "Rita Dias"), (o.Origem, o.Estado, o.Paciente));
        Assert.NotNull(o.Por);
        Assert.Single(await SaidasParaAsync(c, "84988885555"));

        var outra = await c.Dono.PostAsJsonAsync($"/api/lista-espera/vagas/{vaga.Id}/ofertar",
            new { entradaId = (await ListaAsync(c)).Entradas.Single(e => e.PacienteId == paulo).Id });
        Assert.Equal(HttpStatusCode.Conflict, outra.StatusCode);

        await using var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id });
        Assert.True(await db.EventosAcesso.AnyAsync(e => e.Acao == AcoesTrilha.VagaOfertadaManual && e.UsuarioId == c.Clinica.Dono.Id));
    }

    [Fact]
    public async Task MENSAGEM_QUE_NAO_SAI_VIRA_LIGAR_E_A_VAGA_SEGUE_PARA_O_PROXIMO()
    {
        var c = await ClinicaAsync("ListaLigar");
        var paulo = await PacienteAsync(c.Dono, "Paulo Reis", "(84) 98888-6666");
        var rita = await PacienteAsync(c.Dono, "Rita Dias", "(84) 98888-5555");
        await NaListaAsync(c, paulo);
        await NaListaAsync(c, rita);
        await VagaAsync(c);
        // Paulo pediu para não receber automáticas (opt-out): a dele não sai.
        await using (var db = BancoTeste.NovoContexto(new ContextoMutavel { ClinicaId = c.Clinica.Id }))
        {
            db.NumerosListaNegra.Add(new NumeroListaNegra
            {
                ClinicaId = c.Clinica.Id, Telefone = "5584988886666",
                TelefoneChave = CareIn.Core.Whatsapp.CanonicalizadorTelefone.Chave("5584988886666"), CriadoEm = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }
        await RodarListaAsync(c);

        var ofertas = (await ListaAsync(c)).Vagas.Single().Ofertas;
        Assert.Equal(["nao_saiu", "ofertada"], ofertas.Select(o => o.Estado));
        Assert.NotNull(ofertas[0].Motivo);
        Assert.Equal("Rita Dias", ofertas[1].Paciente);
        Assert.Equal("aguardando", (await ListaAsync(c)).Entradas.Single(e => e.PacienteId == paulo).Estado);
    }

    // ==================================================================== desligada, regras, isolamento
    [Fact]
    public async Task LISTA_DESLIGADA_NAO_ABRE_VAGA()
    {
        var c = await ClinicaAsync("ListaOff", listaLigada: false);
        await NaListaAsync(c, await PacienteAsync(c.Dono, "Paulo Reis", "(84) 98888-6666"));
        await VagaAsync(c);
        var lista = await ListaAsync(c);
        Assert.False(lista.Ativa);
        Assert.Empty(lista.Vagas);
    }

    [Fact]
    public async Task ENTRADA_VALIDA_ALVO_TELEFONE_E_DUPLICADA()
    {
        var c = await ClinicaAsync("ListaRegras");
        var paulo = await PacienteAsync(c.Dono, "Paulo Reis", "(84) 98888-6666");
        var semFone = await PacienteAsync(c.Dono, "Sem Fone", "");

        var dois = await c.Dono.PostAsJsonAsync("/api/lista-espera", new { pacienteId = paulo, profissionalId = c.Prof, especialidadeId = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, dois.StatusCode);
        var fone = await c.Dono.PostAsJsonAsync("/api/lista-espera", new { pacienteId = semFone, profissionalId = c.Prof });
        Assert.Equal(HttpStatusCode.BadRequest, fone.StatusCode);
        Assert.Contains("telefone", (await fone.Content.ReadFromJsonAsync<Recusa>())!.Erro);

        await NaListaAsync(c, paulo);
        var repetida = await c.Dono.PostAsJsonAsync("/api/lista-espera", new { pacienteId = paulo, profissionalId = c.Prof });
        Assert.Equal(HttpStatusCode.Conflict, repetida.StatusCode);

        // O médico (sem o gesto de agendar) não vê a lista; a configuração é de quem configura.
        var medico = await api.ComoAsync(c.Clinica.Medico.Email);
        Assert.Equal(HttpStatusCode.Forbidden, (await medico.GetAsync("/api/lista-espera")).StatusCode);
        var recepcao = await api.ComoAsync(c.Clinica.Recepcionista.Email);
        Assert.Equal(HttpStatusCode.OK, (await recepcao.GetAsync("/api/lista-espera")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await recepcao.GetAsync("/api/lista-espera/configuracao")).StatusCode);
    }

    [Fact]
    public async Task OUTRA_CLINICA_NAO_VE_NEM_MEXE_NA_LISTA()
    {
        var a = await ClinicaAsync("ListaIsoA");
        var b = await ClinicaAsync("ListaIsoB");
        var paulo = await PacienteAsync(a.Dono, "Paulo Reis", "(84) 98888-6666");
        var e = await NaListaAsync(a, paulo);
        await VagaAsync(a);
        var vaga = (await ListaAsync(a)).Vagas.Single();

        Assert.Empty((await ListaAsync(b)).Entradas);
        Assert.Empty((await ListaAsync(b)).Vagas);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Dono.DeleteAsync($"/api/lista-espera/{e.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await b.Dono.PostAsJsonAsync($"/api/lista-espera/vagas/{vaga.Id}/ofertar", new { entradaId = e.Id })).StatusCode);
        // O paciente da A, na lista da B: não existe.
        Assert.Equal(HttpStatusCode.NotFound,
            (await b.Dono.PostAsJsonAsync("/api/lista-espera", new { pacienteId = paulo, profissionalId = b.Prof })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await a.Dono.DeleteAsync($"/api/lista-espera/{e.Id}")).StatusCode);
        Assert.Equal("saiu", (await ListaAsync(a)).Entradas.Single().Estado);
    }
}
