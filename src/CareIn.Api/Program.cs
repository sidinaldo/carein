using System.Text.Json;
using System.Text.Json.Serialization;
using CareIn.Api;
using CareIn.Api.Seguranca;
using CareIn.Api.Servicos;
using CareIn.Core;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Infra;
using CareIn.Infra.CloudApi;
using CareIn.Infra.Evolution;
using CareIn.Infra.Persistencia;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

// ===================== LOG ESTRUTURADO =====================
// Fora do desenvolvimento, uma linha JSON por evento, com os campos (clínica, conexão, mensagem)
// separados — é o que o `docker logs` guarda e o que se filtra depois. NUNCA texto de mensagem,
// telefone ou segredo: só ids.
if (!builder.Environment.IsDevelopment())
{
    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole(o =>
    {
        o.IncludeScopes = true;
        o.UseUtcTimestamp = true;
        o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    });
}

// ===================== CONFIGURAÇÃO CONFERIDA NO BOOT =====================
// Segredos vêm do user-secrets em dev e do `.env` em produção — nunca do appsettings versionado:
//   dotnet user-secrets set "ConnectionStrings:CareIn" "Host=localhost;Database=carein_dev;Username=postgres;Password=..." --project src/CareIn.Api
//   dotnet user-secrets set "Jwt:Chave" "$(openssl rand -hex 32)" --project src/CareIn.Api
//   dotnet user-secrets set "Segredos:ChaveCifra" "$(openssl rand -base64 32)" --project src/CareIn.Api
// Faltando qualquer um, a API NÃO sobe — melhor do que subir fraca e descobrir em produção.
var conexao = cfg.GetConnectionString("CareIn")
    ?? throw new InvalidOperationException(
        "Falta a connection string 'CareIn'. Em dev: dotnet user-secrets set \"ConnectionStrings:CareIn\" \"...\" --project src/CareIn.Api");

var jwt = cfg.GetSection("Jwt").Get<OpcoesJwt>() ?? new OpcoesJwt();
if (jwt.Chave.Length < 32)
    throw new InvalidOperationException(
        "Jwt:Chave precisa de ao menos 32 caracteres. Em dev: dotnet user-secrets set \"Jwt:Chave\" \"...\" --project src/CareIn.Api");

var cifra = new CifraSegredos(cfg.GetSection("Segredos").Get<OpcoesCifra>() ?? new OpcoesCifra());
// O prontuário tem chave MESTRA própria (Fase 4, bloco 3), separada da de segredos. Falta = não sobe.
//   dotnet user-secrets set "Prontuario:ChaveMestra" "$(openssl rand -base64 32)" --project src/CareIn.Api
var opcoesProntuario = cfg.GetSection("Prontuario").Get<OpcoesProntuario>() ?? new OpcoesProntuario();
var cifraProntuario = new CifraProntuario(opcoesProntuario);

// Cobrança (Fase 4, bloco 5): DESLIGADA por padrão. Ligar exige o segredo do webhook do gateway
// (user-secrets/.env, nunca no código) — senão a API não sobe, para não "ligar" sem conferir nada.
var opcoesCobranca = cfg.GetSection("Cobranca").Get<CareIn.Core.Planos.OpcoesCobranca>() ?? new CareIn.Core.Planos.OpcoesCobranca();
var opcoesAsaas = cfg.GetSection("Asaas").Get<CareIn.Core.Planos.OpcoesAsaas>() ?? new CareIn.Core.Planos.OpcoesAsaas();
if (opcoesCobranca.Ligada && (opcoesCobranca.SegredoWebhook?.Length ?? 0) < 32)
    throw new InvalidOperationException("Cobranca:Ligada exige Cobranca:SegredoWebhook (o token do webhook do Asaas) com 32 caracteres ou mais.");
if (opcoesCobranca.Ligada && string.IsNullOrWhiteSpace(opcoesAsaas.ChaveApi))
    throw new InvalidOperationException("Cobranca:Ligada exige Asaas:ChaveApi.");
if (!Uri.TryCreate(opcoesAsaas.UrlBase, UriKind.Absolute, out var urlAsaas) || urlAsaas.Scheme != Uri.UriSchemeHttps)
    throw new InvalidOperationException("Asaas:UrlBase precisa ser https.");
var rateLimit = cfg.GetSection("RateLimit").Get<OpcoesRateLimit>() ?? new OpcoesRateLimit();

// ===================== API =====================
builder.Services.AddControllers(o =>
    {
        o.Filters.Add<FiltroRegraDeNegocio>();
        // LGPD (Fase 4): sem o aceite da versão vigente, só se lê e se aceita.
        o.Filters.Add<CareIn.Api.Seguranca.FiltroAceiteLegal>();
    })
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
    })
    // O 400 automático sai no mesmo formato de toda recusa da API: { erro }.
    .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = _ =>
        new BadRequestObjectResult(new
        {
            erro = "Algum campo veio num formato que o sistema não entende. Confira os dados e tente de novo."
        }));
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

// ===================== AUTENTICAÇÃO =====================
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<GeradorToken>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        // Os claims chegam com o nome que o GeradorToken escreveu. Ver `ClaimsDoToken`.
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwt.Emissor,
            ValidAudience = jwt.Audiencia,
            IssuerSigningKey = GeradorToken.Chave(jwt),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            NameClaimType = ClaimsDoToken.Nome,
            RoleClaimType = ClaimsDoToken.Papel,
            ClockSkew = TimeSpan.FromMinutes(1)
        };
        o.Events = new JwtBearerEvents
        {
            OnTokenValidated = ConferenciaDeSessao.AoValidarTokenAsync,
            // O 401 diz por que a sessão acabou, para a tela de login avisar.
            OnChallenge = ConferenciaDeSessao.AoRecusarAsync,
            // O SignalR (Fase 2: recepção e painel) não manda Authorization no WebSocket — o token
            // vem na query string. Fica pronto aqui porque é a parte que se esquece.
            OnMessageReceived = ctx =>
            {
                var token = ctx.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hub"))
                    ctx.Token = token;
                return Task.CompletedTask;
            }
        };
    });
builder.Services.AddAuthorization(Politicas.Registrar);
builder.Services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, AvaliadorDeGesto>();
builder.Services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, AvaliadorDeUmDosGestos>();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<GuardaDeSessoes>();
builder.Services.AddSingleton<CareIn.Api.AoVivo.RegistroDeConexoes>();
builder.Services.AddScoped<ConferenciaDeSessao>();
builder.Services.AddScoped<IEsquecerSessao>(sp => sp.GetRequiredService<ConferenciaDeSessao>());

// ===================== CONTEXTO DE CLÍNICA =====================
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ContextoDeFundo>();
builder.Services.AddScoped<IContextoClinica, ContextoClinicaHttp>();

// Ao vivo (Fase 2, bloco 7): o SignalR troca o polling de 15 s. Registrado ANTES da infra, que só
// põe o aviso nulo quando ninguém registrou outro.
builder.Services.AddSignalR();
builder.Services.AddSingleton<CareIn.Api.AoVivo.RegistroTv>();
builder.Services.AddSingleton<CareIn.Core.IAvisosAoVivo, CareIn.Api.AoVivo.AvisosSignalR>();
builder.Services.AdicionarInfra(conexao);

// O canal WhatsApp: a Evolution e o app da Meta DO CAREIN. Vazios, o canal fica desligado (o código
// sobe mesmo assim), e a subida avisa no log — nada do Nexora é lido daqui.
var evolution = cfg.GetSection("Evolution").Get<OpcoesEvolution>() ?? new OpcoesEvolution();
var meta = cfg.GetSection("Meta").Get<OpcoesMeta>() ?? new OpcoesMeta();
var liberacaoMeta = cfg.GetSection("MetaWhatsApp").Get<MetaWhatsAppSettings>() ?? new MetaWhatsAppSettings();
builder.Services.AdicionarWhatsapp(evolution, meta, liberacaoMeta);
var opcoesMidia = cfg.GetSection("Midia").Get<CareIn.Infra.Midia.OpcoesMidia>() ?? new CareIn.Infra.Midia.OpcoesMidia();
builder.Services.AdicionarMidia(opcoesMidia);
builder.Services.AddSingleton(cifra);
builder.Services.AddSingleton(opcoesProntuario);
builder.Services.AddSingleton(cifraProntuario);
builder.Services.AddSingleton(opcoesCobranca);
builder.Services.AddSingleton(opcoesAsaas);
// O Asaas só entra com a cobrança ligada; desligada, fica o `GatewayNaoConfigurado` (recusa).
if (opcoesCobranca.Ligada)
    builder.Services.AddHttpClient<CareIn.Core.Planos.IGatewayCobranca, CareIn.Infra.Servicos.GatewayAsaas>(http =>
        {
            http.BaseAddress = new Uri(opcoesAsaas.UrlBase.TrimEnd('/') + "/");
            http.DefaultRequestHeaders.Add("access_token", opcoesAsaas.ChaveApi);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("CareIn/1.0");
            http.Timeout = TimeSpan.FromSeconds(20);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton(cfg.GetSection("Cadastro").Get<OpcoesCadastro>() ?? new OpcoesCadastro());

// ===================== FILA, LIMITES, SAÚDE, CORS =====================
builder.Services.AddSingleton<FilaSegundoPlano>();
builder.Services.AddSingleton<IFilaSegundoPlano>(sp => sp.GetRequiredService<FilaSegundoPlano>());
builder.Services.AddHostedService<ProcessadorSegundoPlano>();
builder.Services.AddHostedService<CareIn.Api.Servicos.AgendadorWebhooksMeta>();
if (opcoesMidia.BaixadorLigado) builder.Services.AddHostedService<CareIn.Api.Servicos.AgendadorMidias>();
var opcoesLembretes = cfg.GetSection("Lembretes").Get<CareIn.Api.Servicos.OpcoesLembretes>() ?? new CareIn.Api.Servicos.OpcoesLembretes();
builder.Services.AddSingleton(opcoesLembretes);
builder.Services.AddSingleton(cfg.GetSection("Painel").Get<CareIn.Infra.Servicos.OpcoesPainel>() ?? new CareIn.Infra.Servicos.OpcoesPainel());
if (opcoesLembretes.RodadaLigada) builder.Services.AddHostedService<CareIn.Api.Servicos.AgendadorLembretes>();

builder.Services.AdicionarRateLimit(rateLimit);
builder.Services.AddHealthChecks()
    .AddDbContextCheck<CareInDbContext>("banco")
    .AddCheck<SaudeDaEvolution>("evolution")
    .AddCheck<SaudeDaMidia>("midia");

var origens = cfg.GetSection("Cors:Origens").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origens).AllowAnyHeader().AllowAnyMethod()));

if (rateLimit.ConfiarProxyReverso)
{
    // ⚠️ Só com o Tunnel como ÚNICA entrada (nenhuma porta publicada). Ver deploy/docker-compose.yml.
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        if (!string.IsNullOrWhiteSpace(rateLimit.CabecalhoIpReal))
            o.ForwardedForHeaderName = rateLimit.CabecalhoIpReal;
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
    });
}

var app = builder.Build();

if (rateLimit.ConfiarProxyReverso) app.UseForwardedHeaders();
if (app.Environment.IsDevelopment()) app.MapOpenApi();

// O canal que não está configurado sobe desligado, e quem subiu precisa saber disso pelo log.
var logCanal = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("CareIn.Whatsapp");
if (!evolution.Configurada)
    logCanal.LogWarning("Evolution sem Evolution:BaseUrl/Evolution:ApiKey: o WhatsApp por QR está desligado.");
else if (string.IsNullOrWhiteSpace(evolution.SegredoWebhook))
    logCanal.LogWarning("Evolution sem Evolution:SegredoWebhook: o webhook do QR recusará toda entrega.");
foreach (var aviso in ServicoEstadoMeta.Avisos(ServicoEstadoMeta.Configuracao(meta, liberacaoMeta)))
    logCanal.LogWarning("{Aviso}", aviso);

app.UseExceptionHandler();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapHub<CareIn.Api.AoVivo.HubClinica>(CareIn.Api.AoVivo.HubClinica.Caminho);
// A TV: anônima, com o limite por IP dela (atributos do HubTv); o token vai no corpo de `Entrar`.
app.MapHub<CareIn.Api.AoVivo.HubTv>(CareIn.Api.AoVivo.HubTv.Caminho);
app.MapHealthChecks("/health").AllowAnonymous();

app.Run();

/// <summary>Visível para o `WebApplicationFactory` dos testes.</summary>
public partial class Program;
