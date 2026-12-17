using CareIn.Core.Servicos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CareIn.Api;

/// <summary>Traduz exceções esperadas para HTTP num lugar só (padrão do Nexora): os serviços do
/// Core lançam sem conhecer HTTP e os controllers ficam sem try/catch. Toda recusa sai como
/// `{ "erro": "frase para gente" }`.
///
/// ⚠️ `IsolamentoVioladoException` NÃO está aqui de propósito: é bug, sai como 500 e vai para o log.</summary>
public sealed class FiltroRegraDeNegocio(ILogger<FiltroRegraDeNegocio> log) : IExceptionFilter
{
    public const string FeitoAoMesmoTempo =
        "Isto já foi feito — por um clique duplo ou por outra pessoa ao mesmo tempo. Atualize a tela e confira.";

    public void OnException(ExceptionContext ctx)
    {
        switch (ctx.Exception)
        {
            case ConflitoDeAgendaException ex:
                log.LogInformation("Conflito de agenda: {Mensagem}", ex.Message);
                ctx.Result = new ObjectResult(new { erro = ex.Message, conflitos = ex.Conflitos }) { StatusCode = StatusCodes.Status409Conflict };
                ctx.ExceptionHandled = true;
                break;

            case RegraDeNegocioException ex:
                log.LogInformation("Regra de negócio: {Mensagem}", ex.Message);
                Responder(ctx, ex.Conflito ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest, ex.Message);
                break;

            // O WhatsApp (Evolution ou Meta) falhou ou recusou: 502, o upstream falhou, não nós. A frase
            // já é para gente; o detalhe técnico ficou no log do cliente HTTP.
            case IntegracaoWhatsAppException ex:
                log.LogWarning("Integração WhatsApp: {Mensagem}", ex.Message);
                Responder(ctx, StatusCodes.Status502BadGateway, ex.Message);
                break;

            case RecursoNaoLiberadoException ex:
                Responder(ctx, StatusCodes.Status403Forbidden, ex.Message);
                break;

            case NaoEncontradoException ex:
                Responder(ctx, StatusCodes.Status404NotFound, ex.Message);
                break;

            case DbUpdateConcurrencyException:
                Responder(ctx, StatusCodes.Status409Conflict,
                    "Outra pessoa alterou isto ao mesmo tempo. Atualize a tela e confira.");
                break;

            case DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }:
            case PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }:
                Responder(ctx, StatusCodes.Status409Conflict, FeitoAoMesmoTempo);
                break;
        }
    }

    private static void Responder(ExceptionContext ctx, int status, string mensagem)
    {
        ctx.Result = new ObjectResult(new { erro = mensagem }) { StatusCode = status };
        ctx.ExceptionHandled = true;
    }
}
