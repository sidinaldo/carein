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
    public int CadastroPorHora { get; set; } = 3;    // criação de clínica, por IP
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
            o.AddPolicy(PolCadastro, ctx => Fixa($"cadastro:{Ip(ctx)}", op.CadastroPorHora, TimeSpan.FromHours(1)));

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

    /// <summary>IP real. Atrás do proxy já vem corrigido pelo ForwardedHeaders (só quando
    /// ConfiarProxyReverso = true); em dev é o do socket.</summary>
    public static string Ip(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "sem-ip";
}
