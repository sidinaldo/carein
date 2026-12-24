using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace CareIn.Api.Seguranca;

/// <summary>Limites por política, na seção "RateLimit" do appsettings (tunável sem recompilar).</summary>
public sealed class OpcoesRateLimit
{
    /// <summary>true em PRODUÇÃO atrás do Cloudflare Tunnel: o IP real vem do cabecalho abaixo.
    /// ⚠️ Deixe false em dev — senão qualquer cliente forja o cabeçalho e vira qualquer IP.</summary>
    public bool ConfiarProxyReverso { get; set; }

    /// <summary>Atrás do Cloudflare, `CF-Connecting-IP` (a borda sempre o reescreve). Vazio =
    /// `X-Forwarded-For`.</summary>
    public string? CabecalhoIpReal { get; set; }

    public int GeralPorMinuto { get; set; } = 100;   // autenticadas, por usuário
    public int LoginPorMinuto { get; set; } = 5;     // POST /api/auth/login, por IP
    public int ConvitePorMinuto { get; set; } = 10;  // api/convite (consultar + aceitar), por IP, balde próprio
    public int CadastroPorHora { get; set; } = 3;    // criação de clínica, por IP
    public int AdminPorHora { get; set; } = 60;      // rotas do operador (X-Chave-Admin) que não criam clínica, por IP
    public int AdminLeituraPorHora { get; set; } = 120; // leituras da tela do operador (lista e detalhe), por IP, balde próprio
    public int WebhookPorMinuto { get; set; } = 300; // webhooks sem o segredo da Evolution (a Meta), por IP
    public int PortalPorMinuto { get; set; } = 60;   // portal público: dados e horários, por IP
    public int PortalMarcarPorHora { get; set; } = 10; // portal público: marcações, por IP
    public int TvPorMinuto { get; set; } = 60;       // painel de TV (relê a cada 10 s), por IP: cabem várias TVs num IP

    /// <summary>A NOSSA Evolution, com o segredo certo: um balde só dela, alto. Ela chama de um IP só,
    /// por TODAS as clínicas — no balde por IP, 300 por minuto seriam estourados por uma tarde cheia, e
    /// cada recusa vira reentrega (bug medido no Nexora).</summary>
    public int WebhookEvolutionPorMinuto { get; set; } = 20_000;
}

/// <summary>Rate limiter nativo, EM MEMÓRIA: a API é instância única. Duas instâncias exigiriam
/// backplane distribuído — enquanto não houver, não suba duas achando que o limite vale.
///
/// ⚠️ Rota anônima não tem limite global (o balde geral é por usuário). TODA rota
/// `[AllowAnonymous]` precisa de `[EnableRateLimiting]` — o `RotasAnonimasTests` confere.</summary>
public static class RateLimitingConfig
{
    public const string PolLogin = "login";
    public const string PolCadastro = "cadastro";
    /// <summary>O link do convite, num balde SEPARADO do login: a clínica atrás de um IP só não pode
    /// ter o aceite barrado porque a equipe acabou de entrar (nem o contrário).</summary>
    public const string PolConvite = "convite";
    public const string PolWebhook = "webhook";
    public const string PolAdmin = "admin";
    /// <summary>As LEITURAS da tela /operador (decisão do Muse, bloco 6): 120 por hora por IP, num balde
    /// separado das ações (bloquear, convite, oficial), que continuam no `PolAdmin`.</summary>
    public const string PolAdminLeitura = "admin-leitura";
    /// <summary>Portal público (`/agendar/&lt;slug&gt;`): leitura folgada, marcação apertada — cada
    /// marcação segura um horário de verdade na agenda da clínica.</summary>
    public const string PolPortal = "portal";
    public const string PolPortalMarcar = "portal-marcar";
    /// <summary>O painel de TV: anônimo, com o token do painel, num balde próprio.</summary>
    public const string PolTv = "tv";

    public static IServiceCollection AdicionarRateLimit(this IServiceCollection services, OpcoesRateLimit op)
    {
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
            {
                if (ctx.User.Identity?.IsAuthenticated != true)
                    return RateLimitPartition.GetNoLimiter("anon");
                var id = ClaimsDoToken.UsuarioDe(ctx.User);
                return Janela($"user:{(id != 0 ? id.ToString() : Ip(ctx))}", op.GeralPorMinuto, TimeSpan.FromMinutes(1));
            });

            // Login por IP: cobre força bruta numa conta E várias contas do mesmo IP. O ataque
            // distribuído contra UMA conta é coberto pelo bloqueio persistente por conta.
            // ⚠️ Toda tentativa conta, certa ou errada.
            o.AddPolicy(PolLogin, ctx => Janela($"login:{Ip(ctx)}", op.LoginPorMinuto, TimeSpan.FromMinutes(1)));

            // Criação de clínica: manual, uma por reunião. Se a chave vazar, o estrago é 3/h.
            o.AddPolicy(PolConvite, ctx => Janela($"convite:{Ip(ctx)}", op.ConvitePorMinuto, TimeSpan.FromMinutes(1)));
            o.AddPolicy(PolCadastro, ctx => Fixa($"cadastro:{Ip(ctx)}", op.CadastroPorHora, TimeSpan.FromHours(1)));

            // Operador (X-Chave-Admin): balde próprio por IP, toda tentativa conta. Separado do cadastro
            // para ligar/desligar o oficial não gastar as 3 criações da hora — e vice-versa.
            o.AddPolicy(PolAdmin, ctx => Fixa($"admin:{Ip(ctx)}", op.AdminPorHora, TimeSpan.FromHours(1)));
            o.AddPolicy(PolAdminLeitura, ctx => Fixa($"admin-leitura:{Ip(ctx)}", op.AdminLeituraPorHora, TimeSpan.FromHours(1)));

            o.AddPolicy(PolPortal, ctx => Janela($"portal:{Ip(ctx)}", op.PortalPorMinuto, TimeSpan.FromMinutes(1)));
            o.AddPolicy(PolTv, ctx => Janela($"tv:{Ip(ctx)}", op.TvPorMinuto, TimeSpan.FromMinutes(1)));
            o.AddPolicy(PolPortalMarcar, ctx => Fixa($"portal-marcar:{Ip(ctx)}", op.PortalMarcarPorHora, TimeSpan.FromHours(1)));

            // Webhook: só anti-flood. Apertar faria a Evolution e a Meta reentregarem em laço — uma
            // conversa movimentada gera vários eventos por segundo (mensagem + status).
            o.AddPolicy(PolWebhook, ctx =>
                EhANossaEvolution(ctx.Request,
                        ctx.RequestServices.GetService<CareIn.Infra.Evolution.OpcoesEvolution>()?.SegredoWebhook)
                    ? Fixa("webhook:evolution", op.WebhookEvolutionPorMinuto, TimeSpan.FromMinutes(1))
                    : Fixa($"webhook:{Ip(ctx)}", op.WebhookPorMinuto, TimeSpan.FromMinutes(1)));

            o.OnRejected = async (ctx, ct) =>
            {
                var segundos = ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry)
                    ? Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds)) : 60;
                var resp = ctx.HttpContext.Response;
                resp.StatusCode = StatusCodes.Status429TooManyRequests;
                resp.Headers.RetryAfter = segundos.ToString();
                resp.ContentType = "application/json; charset=utf-8";

                ctx.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("RateLimit")
                    .LogWarning("Rate limit atingido: ip={Ip} path={Path}", Ip(ctx.HttpContext), ctx.HttpContext.Request.Path);

                // Mensagem idêntica em qualquer caso — nunca revela se o e-mail existe.
                await resp.WriteAsync(JsonSerializer.Serialize(new
                {
                    erro = $"Muitas tentativas. Aguarde {Espera(segundos)} e tente novamente."
                }), ct);
            };
        });
        return services;
    }

    public static string Espera(int segundos) =>
        segundos <= 1 ? "1 segundo" : segundos < 120 ? $"{segundos} segundos" : $"{(int)Math.Ceiling(segundos / 60.0)} minutos";

    private static RateLimitPartition<string> Fixa(string chave, int limite, TimeSpan janela) =>
        RateLimitPartition.GetFixedWindowLimiter(chave, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limite, Window = janela, QueueLimit = 0
        });

    private static RateLimitPartition<string> Janela(string chave, int limite, TimeSpan janela) =>
        RateLimitPartition.GetSlidingWindowLimiter(chave, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = limite, Window = janela, SegmentsPerWindow = 6, QueueLimit = 0
        });

    /// <summary>O webhook da Evolution com o segredo certo, comparado em tempo constante.</summary>
    public static bool EhANossaEvolution(HttpRequest req, string? segredo) =>
        req.Path.StartsWithSegments("/api/webhook/evolution", StringComparison.OrdinalIgnoreCase)
        && SegredoConfere(SegredoDoWebhook(req), segredo);

    /// <summary>O cabeçalho que a Evolution manda configurado no webhook. A query `?token=` também
    /// vale, para a versão que não manda cabeçalho — mas aparece em log de proxy; prefira o cabeçalho.</summary>
    public const string CabecalhoSegredo = "X-CareIn-Segredo";

    public static string? SegredoDoWebhook(HttpRequest req) =>
        req.Headers[CabecalhoSegredo].FirstOrDefault() is { Length: > 0 } h ? h : req.Query["token"].FirstOrDefault();

    /// <summary>Segredo vazio NUNCA confere (seria webhook aberto), e a comparação é em tempo
    /// constante: `!=` deixaria descobri-lo de fora, caractere por caractere, pelo tempo de resposta.</summary>
    public static bool SegredoConfere(string? recebido, string? esperado) =>
        !string.IsNullOrEmpty(esperado) && recebido != null
        && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(recebido), System.Text.Encoding.UTF8.GetBytes(esperado));

    /// <summary>IP real. Atrás do proxy já vem corrigido pelo ForwardedHeaders (só quando
    /// ConfiarProxyReverso = true); em dev é o do socket.</summary>
    public static string Ip(HttpContext ctx) => ctx.Connection.RemoteIpAddress is { } ip
        ? (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString() : "sem-ip";
}
