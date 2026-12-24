using CareIn.Core;
using CareIn.Core.Servicos;
using Microsoft.Extensions.DependencyInjection.Extensions;
using CareIn.Core.Whatsapp;
using CareIn.Infra.CloudApi;
using CareIn.Infra.Evolution;
using CareIn.Infra.Midia;
using CareIn.Infra.Persistencia;
using CareIn.Infra.Servicos;
using CareIn.Infra.Whatsapp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CareIn.Infra;

public static class ServicosInfra
{
    public static IServiceCollection AdicionarInfra(this IServiceCollection services, string conexao)
    {
        services.AddDbContext<CareInDbContext>(o => o.UseNpgsql(conexao));
        services.AddSingleton(TimeProvider.System);
        // A API troca pelo SignalR; sem ela (jobs, testes de unidade), ninguém escuta.
        services.TryAddSingleton<IAvisosAoVivo, AvisosNulos>();

        services.AddScoped<IServicoAutenticacao, ServicoAutenticacao>();
        services.AddScoped<IServicoEquipe, ServicoEquipe>();
        services.AddScoped<IServicoConvite, ServicoConvite>();
        services.AddScoped<IServicoNovaSenha, ServicoNovaSenha>();
        services.AddScoped<IServicoClinica, ServicoClinica>();
        services.AddScoped<IServicoImplantacao, ServicoImplantacao>();
        services.AddScoped<IServicoGuiaImplantacao, ServicoGuiaImplantacao>();
        services.AddScoped<IServicoQuemAtende, ServicoQuemAtende>();
        services.AddScoped<IServicoContatos, ServicoContatos>();
        services.AddScoped<IServicoAgendaImportada, ServicoAgendaImportada>();
        services.AddScoped<IServicoCadastro, ServicoCadastro>();
        services.AddScoped<IServicoCadastrosClinicos, ServicoCadastrosClinicos>();
        services.AddScoped<LeitorDeAgenda>();
        services.AddScoped<VerificadorDeConflitos>();
        services.AddScoped<ServicoConsultas>();
        services.AddScoped<IServicoConsultas>(sp => sp.GetRequiredService<ServicoConsultas>());
        services.AddScoped<IServicoPortal, ServicoPortal>();
        services.AddScoped<IServicoPacientes, ServicoPacientes>();
        services.AddScoped<IServicoGrade, ServicoGrade>();
        services.AddScoped<IServicoHorarios, ServicoHorarios>();
        services.AddScoped<IServicoTrilha, ServicoTrilha>();
        services.AddScoped<IServicoAcessos, ServicoAcessos>();
        return services;
    }

    /// <summary>===================== O CANAL WHATSAPP =====================
    ///
    /// Os dois clientes, com o roteador na frente: quem pede `IClienteWhatsApp` recebe o roteador, que
    /// escolhe o canal pela conexão. A Evolution e o app da Meta são OS DO CAREIN (seções `Evolution`,
    /// `Meta` e `MetaWhatsApp`), nunca os do Nexora.
    /// ==================================================================</summary>
    /// <summary>O armazenamento PRIVADO das mídias (seção `Midia`).</summary>
    public static IServiceCollection AdicionarMidia(this IServiceCollection services, OpcoesMidia opcoes)
    {
        services.AddSingleton(opcoes);
        services.AddSingleton<IArmazenamentoMidia, ArmazenamentoMidiaEmDisco>();
        return services;
    }

    public static IServiceCollection AdicionarWhatsapp(
        this IServiceCollection services, OpcoesEvolution evolution, OpcoesMeta meta, MetaWhatsAppSettings liberacao)
    {
        services.AddSingleton(evolution);
        services.AddSingleton(meta);
        services.AddSingleton<IOptions<MetaWhatsAppSettings>>(Options.Create(liberacao));

        // A saúde pergunta à Evolution com a mesma chave, mas por um cliente próprio e curto.
        // Sem Evolution configurada (dev, ou clínica só no oficial), o endereço é um marcador que NUNCA
        // sai daqui: o EvolutionDesligada responde a toda chamada com a recusa "não configurado". Antes,
        // `new Uri("/")` quebrava no Windows ao montar o cliente, e qualquer tela que dependesse do
        // roteador (conexões, agendadores) saía com 500.
        var baseEvolution = evolution.Configurada
            ? new Uri(evolution.BaseUrl.TrimEnd('/') + "/")
            : new Uri("http://evolution-nao-configurada.invalid/");
        services.AddHttpClient(SaudeDaEvolution.NomeDoCliente, http =>
        {
            http.BaseAddress = baseEvolution;
            http.DefaultRequestHeaders.Add("apikey", evolution.ApiKey);
            http.Timeout = TimeSpan.FromSeconds(5);
        });
        var clienteEvolution = services.AddHttpClient<ClienteEvolution>(http =>
        {
            http.BaseAddress = baseEvolution;
            http.DefaultRequestHeaders.Add("apikey", evolution.ApiKey);
            http.Timeout = TimeSpan.FromSeconds(30);
        });
        if (!evolution.Configurada) clienteEvolution.AddHttpMessageHandler(() => new EvolutionDesligada());
        // Sem redirecionamento automático (como no Nexora): o destino é validado por nós, não pelo
        // que a resposta mandar seguir — o token vai no cabeçalho e não pode ir para um terceiro.
        services.AddHttpClient<IClienteCloudApi, ClienteCloudApi>(http =>
            {
                http.BaseAddress = new Uri("https://graph.facebook.com/");
                http.Timeout = TimeSpan.FromSeconds(30);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false,
                MaxConnectionsPerServer = 8
            });

        services.AddScoped<IDireitoWhatsappOficial, DireitoWhatsappOficialDaClinica>();
        services.AddScoped<IClienteWhatsApp, RoteadorWhatsApp>();
        services.AddScoped<ISaidaDaAutomatica, SaidaDaAutomatica>();
        services.AddSingleton<IWhatsAppConnectionPolicy, WhatsAppConnectionPolicy>();

        services.AddSingleton<SinalWebhooksMeta>();
        services.AddScoped<IRecepcaoWebhookMeta, RecepcaoWebhookMeta>();
        services.AddScoped<SincronizadorModelos>();
        services.AddScoped<ServicoEstadoMeta>();

        // Os webhooks (bloco 3): a Evolution processa na hora; a Meta passa pela fila persistida.
        services.AddScoped<IProcessadorWebhookEvolution, ProcessadorEventoEvolution>();
        services.AddScoped<EventosDaConta>();
        services.AddScoped<IProcessadorWebhookMeta, ProcessadorWebhookCloudApi>();
        services.AddScoped<MotorWebhooksMeta>();
        services.AddScoped<ImportacaoDoApp>();

        // Onboarding do número (bloco 4).
        services.AddScoped<IServicoConexoes, ServicoConexoes>();
        services.AddScoped<AlertasWhatsappDoOperador>();

        // Envio, conversas, templates e mídia (bloco 5).
        services.AddScoped<IDadosEnvio, DadosEnvio>();
        services.AddScoped<EnviadorMensagem>();
        services.AddScoped<IServicoConversas, ServicoConversas>();
        services.AddScoped<IServicoModelos, ServicoModelos>();
        services.AddScoped<IServicoMidias, ServicoMidias>();
        services.AddScoped<BaixadorMidias>();

        // Lembretes D-1 e H-2 (Fase 3, bloco 2).
        services.AddScoped<IServicoLembretes, ServicoLembretes>();
        services.AddScoped<ProcessadorLembretes>();
        // Resposta do paciente ao lembrete (bloco 3).
        services.AddScoped<ServicoRespostas>();
        services.AddScoped<ProcessadorRespostas>();
        // Lista de espera (bloco 4).
        services.AddScoped<ServicoListaEspera>();
        services.AddScoped<IServicoListaEspera>(sp => sp.GetRequiredService<ServicoListaEspera>());
        services.AddScoped<ProcessadorListaEspera>();
        // Painel da recepção (bloco 5).
        services.AddScoped<IServicoPainel, ServicoPainel>();
        // Sala de espera (Fase 4, bloco 1).
        services.AddScoped<IServicoSalaDeEspera, ServicoSalaDeEspera>();
        services.AddScoped<IServicoContadoresDoMenu, ServicoContadoresDoMenu>();
        // Painel de TV (Fase 4, bloco 2).
        services.AddScoped<IServicoPaineisTv, ServicoPaineisTv>();
        services.AddScoped<IServicoTv, ServicoTv>();
        // LGPD mínima (Fase 4, bloco 4).
        services.AddScoped<IServicoLegal, ServicoLegal>();
        services.AddScoped<IServicoPrivacidade, ServicoPrivacidade>();
        services.AddScoped<IServicoOperador, ServicoOperador>();
        services.AddScoped<IServicoProntuario, ServicoProntuario>();
        services.AddScoped<IServicoPlanos, ServicoPlanos>();
        services.TryAddSingleton<CareIn.Core.Planos.IGatewayCobranca, GatewayNaoConfigurado>();
        services.AddScoped<ChavesDoProntuario>();
        services.AddSingleton<ArmazenamentoProntuario>();
        return services;
    }
}
