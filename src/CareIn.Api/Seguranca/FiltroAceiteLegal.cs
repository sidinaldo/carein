using CareIn.Core;
using CareIn.Infra.Persistencia;
using CareIn.Infra.Servicos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Caching.Memory;

namespace CareIn.Api.Seguranca;

/// <summary>Marca a rota que vale SEM o aceite em dia: quem eu sou, ler e aceitar os documentos.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SemAceiteLegalAttribute : Attribute;

/// <summary>===================== SEM ACEITE, SEM SISTEMA =====================
///
/// Pessoa logada com versão vigente de termos/privacidade (ou, se dono, do contrato) ainda não aceita
/// recebe 403 em toda rota, exceto as marcadas com <see cref="SemAceiteLegalAttribute"/>. A tela lê
/// as pendências e mostra o aceite. "Sem pendência" fica 30 s em memória; quem aceita limpa na hora.
/// ======================================================================</summary>
public sealed class FiltroAceiteLegal(CareInDbContext db, IContextoClinica contexto, IMemoryCache cache) : IAsyncActionFilter
{
    public const string Mensagem = "Aceite os termos atualizados para continuar usando o CareIn.";
    private static readonly TimeSpan Guarda = TimeSpan.FromSeconds(30);

    public static string Chave(long usuarioId) => $"carein.legal:{usuarioId}";

    public async Task OnActionExecutionAsync(ActionExecutingContext ctx, ActionExecutionDelegate proximo)
    {
        var user = ctx.HttpContext.User;
        var isento = ctx.ActionDescriptor.EndpointMetadata.OfType<SemAceiteLegalAttribute>().Any();
        if (isento || user.Identity?.IsAuthenticated != true || contexto.UsuarioId == 0)
        {
            await proximo();
            return;
        }
        if (!cache.TryGetValue(Chave(contexto.UsuarioId), out bool pendente))
        {
            pendente = (await ServicoLegal.PendentesAsync(db, contexto.UsuarioId, contexto.Papel, ctx.HttpContext.RequestAborted)).Count > 0;
            // Só o "em dia" fica guardado: quem tem pendência é conferido a cada vez, para o aceite valer na hora.
            if (!pendente) cache.Set(Chave(contexto.UsuarioId), false, Guarda);
        }
        if (pendente)
        {
            ctx.Result = new ObjectResult(new { erro = Mensagem, aceitePendente = true }) { StatusCode = StatusCodes.Status403Forbidden };
            return;
        }
        await proximo();
    }
}
