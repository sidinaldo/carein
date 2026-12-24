using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Core.Whatsapp;
using CareIn.Core.Planos;
using CareIn.Infra;
using CareIn.Infra.CloudApi;
using CareIn.Infra.Evolution;
using CareIn.Infra.Midia;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

// ===================== DADOS DE TESTE (SÓ DEV) =====================
//
// Cria UMA clínica de demonstração, cheia, para testar as telas: equipe com login, especialidades,
// profissionais, tipos de consulta, grade, feriados, bloqueios, pacientes, agenda (passado, hoje e
// próximas semanas), sala de espera e lista de espera.
//
// O que pode passar pela regra de negócio passa pelos SERVIÇOS de verdade (cadastro, grade, marcação,
// confirmação, check-in), com a clínica assumida no contexto. Só o PASSADO é gravado direto pelo EF,
// porque a regra recusa marcar consulta em horário que já passou.
//
// Não apaga nada: se o endereço (slug) já existe, recusa. Rode de novo com outro --slug.
//
//   dotnet run --project tools/CareIn.DadosDeTeste -- --conexao "Host=localhost;Database=carein_dev;Username=postgres;Password=..."
//   (ou a variável CAREIN_CONN, a mesma do README)
// ======================================================================

var opcoes = Opcoes.Ler(args);
if (opcoes is null) return 1;

var banco = new NpgsqlConnectionStringBuilder(opcoes.Conexao).Database ?? "";
if (!opcoes.Forcar && (banco.Equals("carein", StringComparison.OrdinalIgnoreCase) || banco.Contains("prod", StringComparison.OrdinalIgnoreCase)))
{
    Console.Error.WriteLine($"Recuso popular o banco '{banco}': parece produção. Use um banco de dev, ou --forcar se tiver certeza.");
    return 1;
}

var contexto = new ContextoSemente();
var services = new ServiceCollection();
services.AddLogging();
services.AddSingleton<IContextoClinica>(contexto);
services.AddSingleton<IEsquecerSessao, SemSessoes>();
services.AdicionarInfra(opcoes.Conexao);
// O canal WhatsApp entra DESLIGADO (opções vazias): alguns serviços dependem dele, mas a semente não
// manda mensagem nenhuma. Cobrança também desligada (o gateway recusa).
services.AdicionarWhatsapp(new OpcoesEvolution(), new OpcoesMeta(), new MetaWhatsAppSettings());
services.AdicionarMidia(new OpcoesMidia());
services.AddSingleton(new OpcoesCobranca());
services.AddSingleton(new OpcoesAsaas());
await using var raiz = services.BuildServiceProvider();

using (var escopo = raiz.CreateScope())
{
    var db = escopo.ServiceProvider.GetRequiredService<CareInDbContext>();
    Console.WriteLine($"Banco {banco}: aplicando migrations pendentes...");
    await db.Database.MigrateAsync();
    if (opcoes.Rotular is { } demo) return await RotularExemplos.RodarAsync(db, demo, opcoes.Aplicar);
    if (opcoes.DoUsuario is null && await db.Clinicas.IgnoreQueryFilters().AnyAsync(c => c.Slug == opcoes.Slug))
    {
        Console.Error.WriteLine($"Já existe a clínica '{opcoes.Slug}'. Nada foi mudado. Use --slug outro-endereco.");
        return 1;
    }
}

var semente = new Semente(raiz, contexto, opcoes);
try
{
    await semente.RodarAsync();
}
catch (RegraDeNegocioException e)
{
    Console.Error.WriteLine($"Parou numa regra de negócio: {e.Message}");
    return 2;
}
return 0;

// ---------------------------------------------------------------------------------------------

sealed record Opcoes(string Conexao, string Slug, string Senha, bool Forcar, int DiasPassados, int DiasFuturos, int Semente, string? DoUsuario,
    string? Rotular = null, bool Aplicar = false, int Conversas = 0, bool SoConversas = false, string Nome = "Clínica Bem Viver")
{
    public static Opcoes? Ler(string[] args)
    {
        string? Valor(string nome)
        {
            var i = Array.IndexOf(args, nome);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        if (args.Contains("--ajuda") || args.Contains("-h"))
        {
            Console.WriteLine("""
                Popula uma clínica de demonstração.
                  --conexao "<connection string>"   (ou variável CAREIN_CONN)
                  --slug clinica-demo               endereço da clínica (precisa ser novo)
                  --nome "Clínica Bem Viver"        nome da clínica criada
                  --senha demo-carein-123           senha de todos os logins (mín. 10)
                  --dias-passados 30                histórico de consultas
                  --dias-futuros 21                 agenda à frente
                  --semente 42                      mesma semente = mesmos dados
                  --clinica-do-usuario dona@x.local  em vez de criar clínica, ENCHE a clínica deste dono
                                                    (não apaga nem muda o que já existe)
                  --rotular-exemplos clinica-demo   aplica as migrations e troca os nomes deixados por testes por nomes
                                                    de exemplo (só mostra; com --aplicar, troca)
                  --conversas 1000                  conversas fictícias de WhatsApp (só gravadas, nada é enviado),
                                                    com telefones (84) 9000x-xxxx, que não existem
                  --so-conversas                    com --clinica-do-usuario: só as conversas e os contatos
                  --forcar                          aceita banco com nome de produção
                """);
            return null;
        }

        var conexao = Valor("--conexao") ?? Environment.GetEnvironmentVariable("CAREIN_CONN");
        if (string.IsNullOrWhiteSpace(conexao))
        {
            Console.Error.WriteLine("Informe a conexão: --conexao \"Host=...;Database=carein_dev;...\" ou a variável CAREIN_CONN.");
            return null;
        }
        return new Opcoes(conexao, Valor("--slug") ?? "clinica-demo", Valor("--senha") ?? "demo-carein-123", args.Contains("--forcar"),
            int.Parse(Valor("--dias-passados") ?? "30"), int.Parse(Valor("--dias-futuros") ?? "21"), int.Parse(Valor("--semente") ?? "42"),
            Valor("--clinica-do-usuario")?.Trim().ToLowerInvariant(),
            Valor("--rotular-exemplos"), args.Contains("--aplicar"),
            int.Parse(Valor("--conversas") ?? "0"), args.Contains("--so-conversas"), Valor("--nome") ?? "Clínica Bem Viver");
    }
}

/// <summary>A clínica (e quem age por ela) que a semente assumiu: o mesmo papel do token numa requisição.</summary>
sealed class ContextoSemente : IContextoClinica
{
    public long ClinicaId { get; set; }
    public long UsuarioId { get; set; }
    public PapelUsuario? Papel { get; set; }
}

sealed class SemSessoes : IEsquecerSessao
{
    public void Esquecer(long usuarioId) { }
    public void Encerrar(long usuarioId, int versaoAtual) { }
}

sealed class Semente(IServiceProvider raiz, ContextoSemente contexto, Opcoes opcoes)
{
    private readonly Random sorte = new(opcoes.Semente);
    private readonly Random sorteCadastro = new(opcoes.Semente + 1); // à parte: a agenda de cada semente não muda
    private string fuso = Clinica.FusoPadrao;
    private string dominio = "";
    private readonly List<long> pacientes = [];
    private readonly List<(long Id, string Nome, long Especialidade, int Duracao)> profissionais = [];
    private readonly Dictionary<string, (long Id, int Duracao)> tipos = [];
    private readonly Dictionary<string, long> especialidades = [];
    private readonly Dictionary<string, long> usuarios = [];
    private int passadas, futuras;
    private string? nomeClinica, slugClinica;
    private readonly List<long> novosProfissionais = [];

    private T Servico<T>(IServiceScope escopo) where T : notnull => escopo.ServiceProvider.GetRequiredService<T>();
    private DateTime AgoraLocal => HorarioDaClinica.ParaLocal(DateTime.UtcNow, fuso);
    private DateOnly Hoje => DateOnly.FromDateTime(AgoraLocal);
    private long Recepcao => usuarios.GetValueOrDefault("recepcao", usuarios["dono"]);
    private (long Id, string Nome, long Especialidade, int Duracao) Prof(int i) => profissionais[i % profissionais.Count];

    public async Task RodarAsync()
    {
        if (opcoes.SoConversas)
        {
            if (opcoes.DoUsuario is null) throw new RegraDeNegocioException("--so-conversas precisa de --clinica-do-usuario.");
            await AssumirExistenteAsync(opcoes.DoUsuario);
            await ConversasAsync(Math.Max(opcoes.Conversas, 1));
            return;
        }
        if (opcoes.DoUsuario is { } email)
        {
            await AssumirExistenteAsync(email);
            await CadastrosExistenteAsync();
            await GradeExistenteAsync();
        }
        else
        {
            await ClinicaEEquipeAsync();
            await CadastrosAsync();
            await GradeAsync();
        }
        await PacientesAsync();
        await PassadoAsync();
        await HojeEFuturoAsync();
        await ListaDeEsperaAsync();
        if (opcoes.Conversas > 0) await ConversasAsync(opcoes.Conversas);
        Resumo();
    }

    // ----- conversas de WhatsApp: só GRAVADAS, como se já tivessem acontecido -----
    // Nenhuma passa pelo envio: a saída já nasce "enviada e lida" (envio_iniciado_em/enviada_em
    // preenchidos), e nada no CareIn reenvia mensagem gravada. Os telefones são (84) 9000x-xxxx:
    // celular brasileiro começa com 9 seguido de 6 a 9, então 90 não é número de ninguém.
    private static readonly string[] PrimeirosNomes =
    [
        "Ana", "Bruna", "Carlos", "Daniela", "Eduardo", "Fabiana", "Gilberto", "Heloísa", "Igor", "Jéssica",
        "Kátia", "Luiz", "Mônica", "Nelson", "Olívia", "Paulo", "Quitéria", "Raimundo", "Simone", "Tiago",
        "Úrsula", "Valter", "Wesley", "Yasmin", "Zélia", "Alice", "Benedito", "Cecília", "Danilo", "Elaine",
        "Francisco", "Graça", "Hugo", "Ivone", "Josué", "Lúcia", "Mauro", "Neide", "Otávio", "Regina"
    ];
    private static readonly string[] Sobrenomes =
    [
        "Silva", "Santos", "Oliveira", "Souza", "Lima", "Pereira", "Costa", "Ferreira", "Rodrigues", "Almeida",
        "Nascimento", "Araújo", "Medeiros", "Dantas", "Bezerra", "Cavalcanti", "Fernandes", "Gomes", "Macedo", "Queiroz"
    ];

    // Roteiros curtos: (true = paciente escreveu, false = recepção respondeu).
    private static readonly (bool Entrada, string Texto)[][] Roteiros =
    [
        [(true, "Bom dia! Gostaria de marcar uma consulta."), (false, "Bom dia! Claro. Com qual profissional e qual período fica melhor para você?"),
         (true, "Clínica geral, de manhã se possível."), (false, "Tenho quinta às 9h. Posso marcar?"), (true, "Pode sim, obrigada!")],
        [(true, "Oi, qual o valor da consulta?"), (false, "Olá! A consulta particular é R$ 250,00 e o retorno em até 30 dias não é cobrado."), (true, "Aceitam cartão?"),
         (false, "Aceitamos cartão de débito, crédito e Pix.")],
        [(true, "Vocês atendem por convênio?"), (false, "No momento atendemos só particular, mas emitimos recibo para reembolso."), (true, "Entendi, vou ver com meu plano.")],
        [(true, "Boa tarde, preciso remarcar minha consulta de amanhã."), (false, "Boa tarde! Sem problema. Prefere qual dia?"), (true, "Segunda à tarde."),
         (false, "Remarcado para segunda às 15h. Até lá!")],
        [(true, "Qual o endereço da clínica?"), (false, "Av. Prudente de Morais, 1200, Tirol. Temos estacionamento no subsolo."), (true, "Obrigado!")],
        [(true, "Preciso levar algum exame?"), (false, "Se tiver exames dos últimos 6 meses, traga sim. Não precisa de jejum."), (true, "Ok 👍")],
        [(true, "O doutor Bruno atende sábado?"), (false, "Atende sim, aos sábados das 8h às 12h."), (true, "Tem horário neste sábado?")],
        [(true, "Oi, estou chegando uns 10 minutos atrasado."), (false, "Tudo bem, avisamos aqui. Até já!")],
        [(true, "Confirmo minha consulta de amanhã."), (false, "Obrigado por confirmar! Até amanhã.")],
        [(true, "Bom dia, a pediatra atende bebê de 6 meses?"), (false, "Bom dia! O Dr. Diego atende desde recém-nascidos."), (true, "Que ótimo. Quais os horários?"),
         (false, "De segunda a sexta, das 7h30 às 11h30."), (true, "Vou ver aqui e já retorno.")],
        [(true, "Vocês emitem nota fiscal?"), (false, "Emitimos sim, é só pedir na recepção no dia."), (true, "Perfeito.")],
        [(true, "Olá"), (true, "Alguém pode me ajudar?")],
        [(true, "Preciso de um atestado da consulta de ontem, como faço?"), (false, "Vou pedir para a doutora e te envio aqui ainda hoje."), (true, "Muito obrigada!")],
        [(true, "Tem vaga para dermatologista esta semana?"), (false, "Esta semana está cheia. Posso te colocar na lista de espera e aviso se abrir uma vaga?"), (true, "Pode sim, por favor.")],
        [(true, "Quero cancelar a consulta de sexta, não vou poder ir.")],
        [(true, "Bom dia, o resultado do meu exame já chegou?")]
    ];

    private async Task ConversasAsync(int quantidade)
    {
        using var escopo = raiz.CreateScope();
        var db = Servico<CareInDbContext>(escopo);
        var pacientesServ = Servico<IServicoPacientes>(escopo);
        var conexao = await db.Conexoes.AsNoTracking().OrderBy(c => c.Id).Select(c => new { c.Id, c.InstanceName }).FirstOrDefaultAsync()
                      ?? throw new RegraDeNegocioException("A clínica não tem número de WhatsApp cadastrado: cadastre um na tela Conexão antes das conversas.");

        // Continua a numeração das rodadas anteriores (o telefone é único por conexão).
        var usados = (await db.Conversas.Where(c => c.TelefoneChave.StartsWith("55849000")).Select(c => c.TelefoneChave).ToListAsync()).ToHashSet();
        var agora = DateTime.UtcNow;
        int numero = 0, criadas = 0, comoPaciente = 0;
        while (criadas < quantidade)
        {
            var lote = new List<(Conversa Conversa, (bool Entrada, string Texto)[] Roteiro, DateTime Inicio)>();
            for (var i = 0; i < 100 && criadas < quantidade; numero++)
            {
                if (numero > 99_999) throw new RegraDeNegocioException("Acabaram os números fictícios (84) 9000x-xxxx.");
                var fone = $"849000{numero:00000}";
                var chave = CanonicalizadorTelefone.Chave(fone);
                if (usados.Contains(chave)) continue;

                var nome = $"{Sortear(PrimeirosNomes)} {Sortear(Sobrenomes)}";
                // Metade vira contato cadastrado (paciente sem consulta: nenhum lembrete sai para ele).
                if (sorte.NextDouble() < 0.5)
                {
                    try
                    {
                        await pacientesServ.CriarAsync(new DadosPaciente(nome, CanonicalizadorTelefone.Formatar(fone), null, null, null, null), default);
                        comoPaciente++;
                    }
                    catch (RegraDeNegocioException) { }
                }

                var roteiro = Sortear(Roteiros);
                // Mais conversas recentes que antigas: até 90 dias atrás, concentradas nos últimos dias.
                var diasAtras = Math.Pow(sorte.NextDouble(), 2.5) * 90;
                var inicio = agora.AddDays(-diasAtras).AddMinutes(-roteiro.Length * 6);
                var c = new Conversa
                {
                    ClinicaId = contexto.ClinicaId, ConexaoId = conexao.Id, TelefoneChave = chave, Telefone = CanonicalizadorTelefone.Canonicalizar(fone),
                    NomePerfil = sorte.NextDouble() < 0.85 ? nome : null, CriadoEm = inicio, UltimaMensagemEm = inicio
                };
                db.Conversas.Add(c);
                lote.Add((c, roteiro, inicio));
                usados.Add(chave);
                criadas++;
                i++;
            }
            await db.SaveChangesAsync();

            foreach (var (c, roteiro, inicio) in lote)
            {
                var quando = inicio;
                DateTime? aguardando = null;
                var naoLidas = 0;
                foreach (var (entrada, texto) in roteiro)
                {
                    quando = quando.AddMinutes(sorte.Next(1, 12));
                    var m = new Mensagem
                    {
                        ClinicaId = contexto.ClinicaId, ConversaId = c.Id, ConexaoId = conexao.Id, InstanceName = conexao.InstanceName,
                        Direcao = entrada ? DirecaoMensagem.Entrada : DirecaoMensagem.Saida, Texto = texto, CriadoEm = quando, GravadaEm = quando
                    };
                    if (entrada)
                    {
                        aguardando ??= quando;
                        naoLidas++;
                        c.UltimaEntradaEm = quando;
                    }
                    else
                    {
                        m.Origem = OrigemMensagem.Manual;
                        m.EnviadaPor = Recepcao;
                        m.EnvioIniciadoEm = quando;
                        m.EnviadaEm = quando;
                        m.Tentativas = 1;
                        m.Ack = 3; // lida
                        m.AckEm = quando.AddMinutes(1);
                        aguardando = null;
                        naoLidas = 0;
                    }
                    db.Mensagens.Add(m);
                }
                c.UltimaMensagemEm = quando;
                c.UltimaMensagemDirecao = roteiro[^1].Entrada ? DirecaoMensagem.Entrada : DirecaoMensagem.Saida;
                c.UltimaMensagemPrevia = roteiro[^1].Texto.Length > 200 ? roteiro[^1].Texto[..200] : roteiro[^1].Texto;
                // Conversa antiga sem resposta já foi vista pela recepção; as recentes ficam por ler.
                var recente = quando > agora.AddDays(-3);
                c.NaoLidas = recente ? naoLidas : 0;
                c.AguardandoDesde = recente ? aguardando : null;
            }
            await db.SaveChangesAsync();
            Console.WriteLine($"{criadas} conversas...");
        }
        Console.WriteLine($"Pronto: {criadas} conversas novas no número {conexao.InstanceName}, {comoPaciente} delas com contato cadastrado como paciente.");
    }

    // ----- clínica, dono e equipe -----
    private async Task ClinicaEEquipeAsync()
    {
        dominio = opcoes.Slug.Replace("-", "") + ".local";
        using var escopo = raiz.CreateScope();
        var criada = await Servico<IServicoCadastro>(escopo).CriarClinicaAsync(
            new NovaClinica(opcoes.Nome, opcoes.Slug, Clinica.FusoPadrao, "Ana Souza", $"dono@{dominio}", opcoes.Senha), null, default);
        contexto.ClinicaId = criada.ClinicaId;
        contexto.UsuarioId = criada.DonoId;
        contexto.Papel = PapelUsuario.Dono;
        usuarios["dono"] = criada.DonoId;
        await Servico<IServicoOperador>(escopo).MarcarDemonstracaoAsync(criada.ClinicaId, true, null, default);
        Console.WriteLine($"Clínica {criada.ClinicaId} criada ({opcoes.Slug}).");

        await Servico<IServicoClinica>(escopo).AlterarAsync(new AlteracaoClinica(
            opcoes.Nome, Clinica.FusoPadrao, "(84) 3222-4455", $"contato@{dominio}",
            "Av. Prudente de Morais, 1200, Tirol, Natal/RN", 60, PortalAtivo: true, PortalExigeAprovacao: false, PortalDiasAFrente: 30), default);

        var equipe = Servico<IServicoEquipe>(escopo);
        foreach (var (chave, nome, papel) in new[]
                 {
                     ("recepcao", "Paula Ferreira", Papeis.Recepcionista),
                     ("recepcao2", "Marcos Oliveira", Papeis.Recepcionista),
                     ("bruno", "Bruno Lima", Papeis.Medico),
                     ("carla", "Carla Mendes", Papeis.Medico),
                     ("diego", "Diego Rocha", Papeis.Medico)
                 })
        {
            var m = await equipe.CriarAsync(new NovoMembro(nome, $"{chave}@{dominio}", papel, opcoes.Senha), default);
            usuarios[chave] = m.Id;
        }
        // Uma pessoa convidada que ainda não aceitou, para a tela de equipe mostrar o estado.
        await equipe.ConvidarAsync(new NovoConvite("Elisa Prado", $"elisa@{dominio}", Papeis.Recepcionista), default);
    }

    // ----- especialidades, profissionais e tipos de consulta -----
    private async Task CadastrosAsync()
    {
        using var escopo = raiz.CreateScope();
        var cad = Servico<IServicoCadastrosClinicos>(escopo);
        foreach (var nome in new[] { "Clínica geral", "Cardiologia", "Dermatologia", "Pediatria", "Nutrição" })
            especialidades[nome] = (await cad.CriarEspecialidadeAsync(new NovaEspecialidade(nome), default)).Id;

        foreach (var (nome, registro, duracao, esp, usuario) in new[]
                 {
                     ("Dra. Ana Souza", "CRM-RN 1234", 30, "Clínica geral", "dono"),
                     ("Dr. Bruno Lima", "CRM-RN 2345", 30, "Cardiologia", "bruno"),
                     ("Dra. Carla Mendes", "CRM-RN 3456", 20, "Dermatologia", "carla"),
                     ("Dr. Diego Rocha", "CRM-RN 4567", 30, "Pediatria", "diego")
                 })
        {
            var p = await cad.CriarProfissionalAsync(new NovoProfissional(nome, registro, duracao, null,
                [especialidades[esp]], usuarios[usuario]), default);
            profissionais.Add((p.Id, p.Nome, especialidades[esp], duracao));
        }

        foreach (var (nome, duracao, preco) in new (string, int, decimal?)[]
                 {
                     ("Consulta", 30, 250m), ("Primeira consulta", 60, 300m), ("Retorno", 30, null), ("Procedimento", 60, 450m)
                 })
            tipos[nome] = ((await cad.CriarTipoConsultaAsync(new NovoTipoConsulta(nome, duracao, preco), default)).Id, duracao);

        // Um tipo desativado, para a tela mostrar o filtro.
        var antigo = await cad.CriarTipoConsultaAsync(new NovoTipoConsulta("Teleconsulta (antiga)", 30, 150m), default);
        await cad.AlterarTipoConsultaAsync(antigo.Id, new AlteracaoTipoConsulta(antigo.Nome, 30, 150m, false), default);
    }

    // ----- modo "clínica que já existe": acrescenta, não muda nem apaga -----
    private async Task AssumirExistenteAsync(string email)
    {
        using var escopo = raiz.CreateScope();
        var db = Servico<CareInDbContext>(escopo);
        var u = await db.Usuarios.IgnoreQueryFilters().Where(x => x.Email == email)
                    .Select(x => new { x.Id, x.ClinicaId, x.Papel, x.Clinica.Nome, x.Clinica.Slug, x.Clinica.FusoHorario }).FirstOrDefaultAsync()
                ?? throw new RegraDeNegocioException($"Não achei o usuário {email} neste banco.");
        if (u.Papel != PapelUsuario.Dono) throw new RegraDeNegocioException($"{email} não é dono: use o e-mail do dono da clínica.");
        contexto.ClinicaId = u.ClinicaId;
        contexto.UsuarioId = u.Id;
        contexto.Papel = PapelUsuario.Dono;
        usuarios["dono"] = u.Id;
        fuso = u.FusoHorario;
        var recepcao = await db.Usuarios.Where(x => x.Papel == PapelUsuario.Recepcionista && x.Ativo && x.SenhaHash != null)
            .Select(x => (long?)x.Id).FirstOrDefaultAsync();
        if (recepcao is { } r) usuarios["recepcao"] = r;
        nomeClinica = u.Nome;
        slugClinica = u.Slug;
        Console.WriteLine($"Enchendo a clínica {u.ClinicaId} ({u.Nome}, {u.Slug}) do dono {email}.");
    }

    private async Task CadastrosExistenteAsync()
    {
        using var escopo = raiz.CreateScope();
        var cad = Servico<IServicoCadastrosClinicos>(escopo);
        foreach (var e in await cad.EspecialidadesAsync(true, default)) especialidades[e.Nome] = e.Id;
        foreach (var nome in new[] { "Clínica geral", "Cardiologia", "Dermatologia", "Pediatria", "Nutrição" })
            if (!especialidades.Keys.Any(k => k.Equals(nome, StringComparison.OrdinalIgnoreCase)))
                especialidades[nome] = (await cad.CriarEspecialidadeAsync(new NovaEspecialidade(nome), default)).Id;
        long Esp(string nome) => especialidades.First(k => k.Key.Equals(nome, StringComparison.OrdinalIgnoreCase)).Value;

        foreach (var t in await cad.TiposConsultaAsync(false, default)) tipos[t.Nome] = (t.Id, t.DuracaoMinutos);
        foreach (var (nome, duracao, preco) in new (string, int, decimal?)[]
                 {
                     ("Consulta", 30, 250m), ("Primeira consulta", 60, 300m), ("Retorno", 30, null), ("Procedimento", 60, 450m)
                 })
        {
            var achado = tipos.Keys.FirstOrDefault(k => k.Equals(nome, StringComparison.OrdinalIgnoreCase));
            if (achado is not null) { tipos[nome] = tipos[achado]; continue; }
            try { tipos[nome] = ((await cad.CriarTipoConsultaAsync(new NovoTipoConsulta(nome, duracao, preco), default)).Id, duracao); }
            catch (RegraDeNegocioException) { } // existe inativo com o mesmo nome
        }
        tipos.TryAdd("Consulta", tipos.Values.First());
        tipos.TryAdd("Retorno", tipos["Consulta"]);
        tipos.TryAdd("Primeira consulta", tipos["Consulta"]);

        var atuais = await cad.ProfissionaisAsync(false, default);
        foreach (var p in atuais)
            profissionais.Add((p.Id, p.Nome, p.Especialidades.Count > 0 ? p.Especialidades[0].Id : Esp("Clínica geral"), p.DuracaoPadraoMinutos));

        // Acrescenta quem falta até o limite do plano (sem login: a equipe da clínica fica como está).
        foreach (var (nome, registro, duracao, esp) in new[]
                 {
                     ("Dr. Bruno Lima", "CRM-RN 2345", 30, "Cardiologia"),
                     ("Dra. Carla Mendes", "CRM-RN 3456", 20, "Dermatologia"),
                     ("Dr. Diego Rocha", "CRM-RN 4567", 30, "Pediatria")
                 })
        {
            if (atuais.Any(p => p.Nome.Equals(nome, StringComparison.OrdinalIgnoreCase))) continue;
            try
            {
                var p = await cad.CriarProfissionalAsync(new NovoProfissional(nome, registro, duracao, null, [Esp(esp)], null), default);
                profissionais.Add((p.Id, p.Nome, Esp(esp), duracao));
                novosProfissionais.Add(p.Id);
            }
            catch (RegraDeNegocioException e)
            {
                Console.WriteLine($"Profissional {nome} não entrou: {e.Message}");
                break;
            }
        }
        if (profissionais.Count == 0) throw new RegraDeNegocioException("A clínica não tem profissional ativo, e o plano não deixou criar.");
    }

    private async Task GradeExistenteAsync()
    {
        using var escopo = raiz.CreateScope();
        var grade = Servico<IServicoGrade>(escopo);
        string[][] modelos =
        [
            ["08:00", "12:00", "14:00", "18:00"], ["13:00", "18:00"], ["08:00", "12:00", "14:00", "17:00"], ["07:30", "11:30"]
        ];
        for (var i = 0; i < profissionais.Count; i++)
        {
            var atual = await grade.GradeAsync(profissionais[i].Id, default);
            if (atual.Turnos.Count > 0) continue; // quem já tem grade fica com a dele
            var m = modelos[i % modelos.Length];
            var turnos = new[] { 1, 2, 3, 4, 5 }.SelectMany(d => Enumerable.Range(0, m.Length / 2)
                .Select(k => new TurnoSemanal(d, m[2 * k], m[2 * k + 1]))).ToArray();
            await grade.AlterarGradeAsync(profissionais[i].Id, new AlteracaoGrade(turnos), default);
        }
        await grade.ImportarFeriadosAsync(Hoje.Year, default);
        await grade.ImportarFeriadosAsync(Hoje.Year + 1, default);
    }

    // ----- grade, feriados e bloqueios -----
    private async Task GradeAsync()
    {
        using var escopo = raiz.CreateScope();
        var grade = Servico<IServicoGrade>(escopo);
        TurnoSemanal[] Dias(IEnumerable<int> dias, params (string, string)[] turnos) =>
            dias.SelectMany(d => turnos.Select(t => new TurnoSemanal(d, t.Item1, t.Item2))).ToArray();

        var uteis = new[] { 1, 2, 3, 4, 5 };
        await grade.AlterarGradeAsync(profissionais[0].Id, new AlteracaoGrade(
            Dias(uteis, ("08:00", "12:00"), ("14:00", "18:00"))), default);
        await grade.AlterarGradeAsync(profissionais[1].Id, new AlteracaoGrade(
            Dias([1, 2, 3, 4], ("13:00", "18:00")).Concat(Dias([6], ("08:00", "12:00"))).ToArray()), default);
        await grade.AlterarGradeAsync(profissionais[2].Id, new AlteracaoGrade(
            Dias([1, 3, 5], ("08:00", "12:00"), ("14:00", "17:00"))), default);
        await grade.AlterarGradeAsync(profissionais[3].Id, new AlteracaoGrade(
            Dias(uteis, ("07:30", "11:30"))), default);

        await grade.ImportarFeriadosAsync(Hoje.Year, default);
        await grade.ImportarFeriadosAsync(Hoje.Year + 1, default);

        // Reunião semanal do Bruno, e uma tarde da clínica inteira fechada daqui a ~2 semanas.
        var proximaTerca = ProximoDia(Hoje, DayOfWeek.Tuesday);
        await grade.CriarBloqueioAsync(new NovoBloqueio(profissionais[1].Id, "outro",
            $"{proximaTerca:yyyy-MM-dd}T13:00", $"{proximaTerca:yyyy-MM-dd}T14:00", "Reunião da equipe de cardiologia", "semanal", null), default);
        var dedetizacao = ProximoDia(Hoje.AddDays(12), DayOfWeek.Friday);
        await grade.CriarBloqueioAsync(new NovoBloqueio(null, "sala",
            $"{dedetizacao:yyyy-MM-dd}T14:00", $"{dedetizacao:yyyy-MM-dd}T18:00", "Dedetização", "nenhuma", null), default);

        // Férias do Dr. Diego no fim do período.
        var ferias = Hoje.AddDays(18);
        await grade.CriarBloqueioAsync(new NovoBloqueio(profissionais[3].Id, "ferias",
            $"{ferias:yyyy-MM-dd}T00:00", $"{ferias.AddDays(5):yyyy-MM-dd}T00:00", "Férias", "nenhuma", null), default);

        // A Dra. Carla atende só de manhã numa quarta à frente (exceção na grade).
        var quarta = ProximoDia(Hoje.AddDays(7), DayOfWeek.Wednesday);
        await grade.DefinirExcecaoAsync(profissionais[2].Id, $"{quarta:yyyy-MM-dd}",
            new DefinicaoExcecao("Congresso à tarde", [new Horario("08:00", "12:00")]), default);
    }

    // ----- pacientes -----
    private static readonly string[] Nomes =
    [
        "Júlia Souza", "Pedro Henrique Alves", "Maria Eduarda Costa", "João Pedro Santos", "Ana Clara Ribeiro",
        "Lucas Gabriel Martins", "Beatriz Carvalho", "Gabriel Araújo", "Larissa Gomes", "Rafael Barbosa",
        "Fernanda Lima", "Mateus Pereira", "Camila Rocha", "Thiago Nascimento", "Isabela Freitas",
        "Felipe Cardoso", "Letícia Moreira", "Gustavo Teixeira", "Mariana Dias", "Bruno Cavalcanti",
        "Amanda Correia", "Rodrigo Pinto", "Patrícia Fernandes", "Leonardo Castro", "Vanessa Monteiro",
        "Diego Campos", "Aline Nunes", "Marcelo Duarte", "Juliana Batista", "Eduardo Lopes",
        "Carolina Vieira", "André Medeiros", "Renata Farias", "Fábio Queiroz", "Tatiane Bezerra",
        "Vinícius Macedo", "Priscila Sales", "Leandro Fonseca", "Débora Guedes", "Ricardo Tavares",
        "Sofia Albuquerque", "Davi Holanda", "Helena Dantas", "Miguel Saraiva", "Laura Peixoto"
    ];

    private static readonly string[] Observacoes =
        ["Prefere horário da manhã.", "Vem com acompanhante.", "Avisar com antecedência se atrasar.", "Prefere contato pelo WhatsApp."];

    private async Task PacientesAsync()
    {
        using var escopo = raiz.CreateScope();
        var servico = Servico<IServicoPacientes>(escopo);
        for (var i = 0; i < Nomes.Length; i++)
        {
            var nome = Nomes[i];
            var nascimento = new DateOnly(1950, 1, 1).AddDays(sorte.Next(0, 365 * 70));
            if (i % 9 == 0) nascimento = Hoje.AddYears(-sorte.Next(1, 12)).AddDays(-sorte.Next(0, 300)); // crianças (pediatria)
            var fone = $"(84) 9{sorte.Next(8100, 9999)}-{sorte.Next(1000, 9999)}";
            var email = i % 3 == 0 ? null : $"{Simples(nome)}@exemplo.com.br";
            var cpf = i % 4 == 3 ? null : Cpf();
            var obs = i % 5 == 0 ? Observacoes[sorte.Next(Observacoes.Length)] : null;
            try
            {
                var p = await servico.CriarAsync(new DadosPaciente(nome, fone, email, nascimento.ToString("yyyy-MM-dd"), cpf, obs), default);
                pacientes.Add(p.Id);
            }
            catch (RegraDeNegocioException) { /* já existe (rodada anterior): segue */ }
        }
        // Cadastro mais antigo que o histórico de consultas: ninguém tem consulta antes de existir na clínica.
        var bd = Servico<CareInDbContext>(escopo);
        foreach (var p in await bd.Pacientes.Where(p => pacientes.Contains(p.Id)).ToListAsync())
            p.CriadoEm = DateTime.UtcNow.AddDays(-opcoes.DiasPassados - sorteCadastro.Next(5, 600));
        await bd.SaveChangesAsync();
        // Um paciente inativo, para o filtro da busca.
        try
        {
            var inativo = await servico.CriarAsync(new DadosPaciente("Otávio Brandão", "(84) 98111-0000", null, "1971-05-20", null, "Mudou de cidade."), default);
            await servico.AlterarAsync(inativo.Id, new DadosPaciente("Otávio Brandão", "(84) 98111-0000", null, "1971-05-20", null, "Mudou de cidade.", false), default);
        }
        catch (RegraDeNegocioException) { }
        // Na clínica que já existe, os pacientes dela também entram no sorteio da agenda.
        var db = Servico<CareInDbContext>(escopo);
        pacientes.AddRange(await db.Pacientes.Where(p => p.Ativo && !pacientes.Contains(p.Id)).Select(p => p.Id).ToListAsync());
    }

    // ----- o passado: gravado direto (a regra não marca no passado) -----
    private async Task PassadoAsync()
    {
        using var escopo = raiz.CreateScope();
        var db = Servico<CareInDbContext>(escopo);
        var grade = Servico<IServicoGrade>(escopo);
        var agora = AgoraLocal;
        var desde = HorarioDaClinica.ParaUtc(Hoje.AddDays(-opcoes.DiasPassados).ToDateTime(TimeOnly.MinValue), fuso);
        var ocupa = TextosConsulta.Ocupam;
        var jaExistem = (await db.Consultas.AsNoTracking()
                .Where(c => c.Fim > desde && !c.Encaixe && ocupa.Contains(c.Estado))
                .Select(c => new { c.ProfissionalId, c.Inicio, c.Fim }).ToListAsync())
            .ToLookup(c => c.ProfissionalId);

        for (var data = Hoje.AddDays(-opcoes.DiasPassados); data <= Hoje; data = data.AddDays(1))
        {
            foreach (var prof in profissionais)
            {
                var disp = await grade.DisponibilidadeAsync(prof.Id, data.ToString("yyyy-MM-dd"), default);
                foreach (var inicio in Fatiar(data, disp.Livre, prof.Duracao).Where(h => h.AddMinutes(prof.Duracao) <= agora))
                {
                    if (sorte.NextDouble() > 0.65) continue;
                    var ini = HorarioDaClinica.ParaUtc(inicio, fuso);
                    var fim = ini.AddMinutes(prof.Duracao);
                    if (jaExistem[prof.Id].Any(c => c.Inicio < fim && ini < c.Fim)) continue; // já tem consulta ali
                    var hojeMesmo = data == Hoje;
                    var estado = sorte.NextDouble() switch
                    {
                        < 0.10 => EstadoConsulta.Cancelada,
                        < 0.22 => EstadoConsulta.Faltou,
                        _ => EstadoConsulta.Atendida
                    };
                    // Hoje, uma das que já passaram ainda está "agendada": a sala de espera mostra o atraso.
                    if (hojeMesmo && passadas % 7 == 0) estado = EstadoConsulta.Agendada;
                    await GravarPassadaAsync(db, prof, inicio, estado);
                    passadas++;
                }
            }
            await db.SaveChangesAsync();
        }
        Console.WriteLine($"{passadas} consultas no passado.");
    }

    private async Task GravarPassadaAsync(CareInDbContext db, (long Id, string Nome, long Especialidade, int Duracao) prof, DateTime inicioLocal, EstadoConsulta final)
    {
        var inicio = HorarioDaClinica.ParaUtc(inicioLocal, fuso);
        var criada = inicio.AddDays(-sorte.Next(2, 20)).AddHours(-sorte.Next(0, 8));
        var tipo = sorte.NextDouble() < 0.2 ? tipos["Retorno"] : tipos["Consulta"];
        var c = new Consulta
        {
            ClinicaId = contexto.ClinicaId, ProfissionalId = prof.Id, PacienteId = Sortear(pacientes), TipoConsultaId = tipo.Id,
            Inicio = inicio, Fim = inicio.AddMinutes(prof.Duracao), Estado = final,
            CriadoEm = criada, CriadoPor = Recepcao, AtualizadoEm = inicio
        };
        if (final == EstadoConsulta.Atendida)
        {
            c.ChegouEm = inicio.AddMinutes(-sorte.Next(0, 20));
            c.ChamadoEm = inicio.AddMinutes(sorte.Next(0, 15));
            if (sorte.NextDouble() < 0.15) c.RetornoAte = DateOnly.FromDateTime(inicioLocal).AddDays(30);
        }
        db.Consultas.Add(c);
        await db.SaveChangesAsync(); // o histórico aponta para o id

        void Evento(EstadoConsulta? de, EstadoConsulta para, DateTime quando, CanalEvento canal = CanalEvento.Recepcao, string? motivo = null) =>
            db.ConsultasEventos.Add(new ConsultaEvento
            {
                ClinicaId = contexto.ClinicaId, ConsultaId = c.Id, De = de, Para = para, Motivo = motivo, Canal = canal, Quando = quando,
                UsuarioId = canal == CanalEvento.Recepcao ? Recepcao : null
            });

        Evento(null, EstadoConsulta.Agendada, criada);
        var antes = EstadoConsulta.Agendada;
        if (final != EstadoConsulta.Agendada && sorte.NextDouble() < 0.6)
        {
            Evento(antes, EstadoConsulta.Confirmada, inicio.AddDays(-1), sorte.NextDouble() < 0.7 ? CanalEvento.Whatsapp : CanalEvento.Recepcao);
            antes = EstadoConsulta.Confirmada;
        }
        switch (final)
        {
            case EstadoConsulta.Cancelada:
                Evento(antes, final, inicio.AddHours(-sorte.Next(3, 30)), motivo: "Paciente pediu para cancelar");
                break;
            case EstadoConsulta.Faltou:
                Evento(antes, final, inicio.AddMinutes(40));
                break;
            case EstadoConsulta.Atendida:
                Evento(antes, EstadoConsulta.Aguardando, c.ChegouEm!.Value);
                Evento(EstadoConsulta.Aguardando, EstadoConsulta.EmAtendimento, c.ChamadoEm!.Value);
                Evento(EstadoConsulta.EmAtendimento, EstadoConsulta.Atendida, c.ChamadoEm!.Value.AddMinutes(prof.Duracao));
                break;
        }
    }

    // ----- hoje (o que ainda vem) e as próximas semanas: pelos serviços -----
    private async Task HojeEFuturoAsync()
    {
        var marcadas = new List<(long Id, DateTime Inicio, long Prof)>();
        foreach (var prof in profissionais)
        {
            using var escopo = raiz.CreateScope();
            var horarios = Servico<IServicoHorarios>(escopo);
            var consultas = Servico<IServicoConsultas>(escopo);
            var oferta = await horarios.HorariosAsync(prof.Id, tipos["Consulta"].Id,
                Hoje.ToString("yyyy-MM-dd"), Hoje.AddDays(Math.Min(opcoes.DiasFuturos, 30)).ToString("yyyy-MM-dd"), default);
            foreach (var dia in oferta.Dias)
            {
                var data = DateOnly.ParseExact(dia.Data, "yyyy-MM-dd");
                var ocupacao = (data.DayNumber - Hoje.DayNumber) switch { <= 2 => 0.75, <= 7 => 0.55, _ => 0.3 };
                foreach (var h in dia.Horarios)
                {
                    if (sorte.NextDouble() > ocupacao) continue;
                    var inicio = Hora(data, h.Inicio);
                    var tipo = sorte.NextDouble() switch { < 0.15 => "Primeira consulta", < 0.3 => "Retorno", _ => "Consulta" };
                    var c = await TentarMarcarAsync(consultas, prof.Id, inicio, tipo) ?? await TentarMarcarAsync(consultas, prof.Id, inicio, "Consulta");
                    if (c is null) continue;
                    marcadas.Add((c.Id, inicio, prof.Id));
                    futuras++;
                }
            }
        }

        using (var escopo = raiz.CreateScope())
        {
            var consultas = Servico<IServicoConsultas>(escopo);
            foreach (var (id, inicio, _) in marcadas)
            {
                var dias = DateOnly.FromDateTime(inicio).DayNumber - Hoje.DayNumber;
                var r = sorte.NextDouble();
                if (r < 0.05)
                    await consultas.MudarEstadoAsync(id, new MudancaDeEstado("cancelada", "Paciente avisou que viaja"), default);
                else if (r < (dias <= 2 ? 0.6 : 0.2))
                    await consultas.MudarEstadoAsync(id, new MudancaDeEstado("confirmada", null), default);
            }

            // Hoje: quem já chegou fica na sala; um está sendo atendido.
            var deHoje = marcadas.Where(m => DateOnly.FromDateTime(m.Inicio) == Hoje && m.Inicio <= AgoraLocal.AddHours(2)).OrderBy(m => m.Inicio).ToList();
            foreach (var (m, i) in deHoje.Take(4).Select((m, i) => (m, i)))
            {
                try
                {
                    await consultas.CheckInAsync(m.Id, default);
                    if (i == 0) await consultas.ChamarAsync(m.Id, default);
                }
                catch (RegraDeNegocioException) { /* cancelada no sorteio acima: segue */ }
            }

            // Duas remarcações (a antiga fica "remarcada", ligada à nova).
            foreach (var m in marcadas.Where(m => DateOnly.FromDateTime(m.Inicio) > Hoje.AddDays(3)).Take(2))
            {
                var outro = m.Inicio.AddDays(7);
                try
                {
                    await consultas.RemarcarAsync(m.Id, new Remarcacao(outro.ToString("yyyy-MM-ddTHH:mm"), null, null, "Paciente pediu outra semana", false), default);
                }
                catch (RegraDeNegocioException) { }
            }
        }
        Console.WriteLine($"{futuras} consultas de hoje em diante.");
    }

    private Task<ConsultaDto?> TentarMarcarAsync(IServicoConsultas consultas, long prof, DateTime inicio, string tipo) =>
        TentarComTipoAsync(consultas, prof, inicio, tipo, Sortear(pacientes));

    private async Task<ConsultaDto?> TentarComTipoAsync(IServicoConsultas consultas, long prof, DateTime inicio, string tipo, long paciente)
    {
        try
        {
            var obs = sorte.NextDouble() < 0.1 ? "Trazer exames anteriores." : null;
            return await consultas.MarcarAsync(
                new NovaConsulta(prof, paciente, null, tipos[tipo].Id, inicio.ToString("yyyy-MM-ddTHH:mm"), obs, false, null), default);
        }
        catch (RegraDeNegocioException)
        {
            return null; // não coube (conflito, fora da grade): o sorteio segue
        }
    }

    // ----- lista de espera -----
    private async Task ListaDeEsperaAsync()
    {
        using var escopo = raiz.CreateScope();
        var db = Servico<CareInDbContext>(escopo);
        var agora = DateTime.UtcNow;
        var escolhidos = pacientes.OrderBy(_ => sorte.Next()).Take(6).ToList();
        var dados = new (long? Prof, long? Esp, int Dias, TurnoPreferido Turno, string? Obs)[]
        {
            (Prof(1).Id, null, EntradaListaEspera.TodosOsDias, TurnoPreferido.Tarde, "Quer antecipar o retorno."),
            (null, especialidades["Dermatologia"], 0b0101010, TurnoPreferido.Manha, null),
            (Prof(0).Id, null, 0b0111110, TurnoPreferido.Qualquer, "Pode vir com 1 hora de aviso."),
            (null, especialidades["Pediatria"], EntradaListaEspera.TodosOsDias, TurnoPreferido.Manha, null),
            (Prof(2).Id, null, 0b0100010, TurnoPreferido.Qualquer, null),
            (null, especialidades["Clínica geral"], EntradaListaEspera.TodosOsDias, TurnoPreferido.Tarde, null)
        };
        for (var i = 0; i < dados.Length; i++)
        {
            var d = dados[i];
            db.ListaEspera.Add(new EntradaListaEspera
            {
                ClinicaId = contexto.ClinicaId, PacienteId = escolhidos[i], ProfissionalId = d.Prof, EspecialidadeId = d.Esp,
                DiasSemana = d.Dias, Turno = d.Turno, Observacao = d.Obs, CriadoPor = Recepcao,
                CriadoEm = agora.AddDays(-(dados.Length - i) * 2), AtualizadoEm = agora.AddDays(-(dados.Length - i) * 2)
            });
        }
        await db.SaveChangesAsync();
    }

    private void Resumo()
    {
        if (opcoes.DoUsuario is not null)
        {
            Console.WriteLine($"""

                Pronto. Clínica "{nomeClinica}" ({slugClinica}) recebeu: {pacientes.Count} pacientes no sorteio,
                {novosProfissionais.Count} profissionais novos (de {profissionais.Count}), {passadas} consultas passadas,
                {futuras} de hoje em diante e 6 entradas na lista de espera. Entre com {opcoes.DoUsuario}.
                """);
            return;
        }
        Console.WriteLine($"""

            Pronto. Clínica "{opcoes.Nome}" ({opcoes.Slug}), fuso {fuso}.
            {pacientes.Count + 1} pacientes, {profissionais.Count} profissionais, {passadas} consultas passadas, {futuras} de hoje em diante.

            Logins (senha de todos: {opcoes.Senha}):
              dono@{dominio}       dona, ligada à Dra. Ana Souza (abre o prontuário)
              recepcao@{dominio}   recepcionista
              recepcao2@{dominio}  recepcionista
              bruno@{dominio}      médico (Dr. Bruno Lima)
              carla@{dominio}      médica (Dra. Carla Mendes)
              diego@{dominio}      médico (Dr. Diego Rocha)
              elisa@{dominio}      convite pendente (sem senha)

            Portal público: /agendar/{opcoes.Slug}
            """);
    }

    // ----- ajudas -----
    private T Sortear<T>(IReadOnlyList<T> lista) => lista[sorte.Next(lista.Count)];

    private static DateOnly ProximoDia(DateOnly de, DayOfWeek dia)
    {
        var d = de.AddDays(1);
        while (d.DayOfWeek != dia) d = d.AddDays(1);
        return d;
    }

    private static DateTime Hora(DateOnly data, string texto) =>
        texto.Contains('T') ? DateTime.ParseExact(texto, "yyyy-MM-ddTHH:mm", null) : data.ToDateTime(TimeOnly.ParseExact(texto, "HH:mm"));

    private static IEnumerable<DateTime> Fatiar(DateOnly data, IReadOnlyList<Horario> livres, int duracao)
    {
        foreach (var l in livres)
        {
            var fim = Hora(data, l.Fim);
            for (var h = Hora(data, l.Inicio); h.AddMinutes(duracao) <= fim; h = h.AddMinutes(duracao))
                yield return h;
        }
    }

    private static string Simples(string nome) =>
        new string(nome.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD)
            .Where(ch => ch is >= 'a' and <= 'z' or ' ').ToArray()).Replace(' ', '.');

    private string Cpf()
    {
        var n = Enumerable.Range(0, 9).Select(_ => sorte.Next(10)).ToList();
        for (var t = 0; t < 2; t++)
        {
            var soma = n.Select((d, i) => d * (n.Count + 1 - i)).Sum();
            var resto = soma % 11;
            n.Add(resto < 2 ? 0 : 11 - resto);
        }
        return string.Concat(n);
    }
}
