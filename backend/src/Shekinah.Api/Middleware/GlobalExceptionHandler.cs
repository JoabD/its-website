using Microsoft.AspNetCore.Diagnostics;

namespace Shekinah.Api.Middleware;

/// <summary>
/// Corrige el hallazgo de auditoría #3 (dd($e-&gt;getMessage()) en producción): captura toda excepción
/// no manejada, la registra con Serilog (con traceId) y responde ProblemDetails genérico — NUNCA
/// exception.Message al cliente.
/// </summary>
public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // ADR-040: two simultaneous requests that both passed a "does it already exist?" check
        // collide on a unique index — that is a duplicate, not a server fault: 409, not 500.
        if (Shekinah.Infrastructure.Persistence.MongoErrors.IsDuplicateKey(exception))
        {
            logger.LogWarning("Registro duplicado rechazado por índice único en {Path}", httpContext.Request.Path);
            httpContext.Response.StatusCode = StatusCodes.Status409Conflict;
            await httpContext.Response.WriteAsJsonAsync(new
            {
                type = "https://its-shekinah.edu.mx/problems/duplicate",
                title = "Conflict.Duplicate",
                status = 409,
                detail = "Ese registro ya existe (probablemente se envió dos veces). Actualiza la página para ver el estado actual.",
                traceId = httpContext.TraceIdentifier,
            }, cancellationToken);
            return true;
        }

        logger.LogError(exception, "Excepción no controlada procesando {Path}", httpContext.Request.Path);

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsJsonAsync(new
        {
            type = "https://its-shekinah.edu.mx/problems/internal-error",
            title = "Failure.Unexpected",
            status = 500,
            detail = "Ocurrió un error inesperado. Intente de nuevo más tarde.",
            traceId = httpContext.TraceIdentifier,
        }, cancellationToken);

        return true;
    }
}
