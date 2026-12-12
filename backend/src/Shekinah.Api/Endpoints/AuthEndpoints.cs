using Shekinah.Api.Extensions;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Identity.ChangePassword;
using Shekinah.Application.Identity.GetCurrentUser;
using Shekinah.Application.Identity.Login;
using Shekinah.Application.Identity.Logout;
using Shekinah.Application.Identity.RefreshToken;

namespace Shekinah.Api.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/auth").WithTags("Auth");

        group.MapPost("/login", async (LoginCommand command, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(command, ct)).ToApiResult())
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth);

        group.MapPost("/refresh", async (RefreshTokenCommand command, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(command, ct)).ToApiResult())
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth);

        // Security audit 2026-12: logout revokes the refresh token sent in the body (see LogoutCommand).
        group.MapPost("/logout", async (LogoutRequest? request, IDispatcher dispatcher, CancellationToken ct) =>
        {
            await dispatcher.SendAsync(new LogoutCommand(request?.RefreshToken), ct);
            return Results.NoContent();
        })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth);

        group.MapPost("/change-password", async (ChangePasswordRequest request, ICurrentUser currentUser, IDispatcher dispatcher, CancellationToken ct) =>
        {
            // Defensivo (mismo patrón que GetCurrentUser/UpdateMyProfile): si por cualquier razón
            // faltara el claim del usuario, respondemos 401 controlado en vez de dejar que
            // ObjectId.Parse(null) reviente más abajo con un 500 genérico.
            if (currentUser.UserId is null)
            {
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Auth.Required", detail: "Se requiere autenticación.");
            }

            var command = new ChangePasswordCommand(currentUser.UserId, request.CurrentPassword, request.NewPassword);
            return (await dispatcher.SendAsync(command, ct)).ToApiResult();
        }).RequireAuthorization();

        // ADR-033: banderas públicas que el frontend necesita antes de iniciar sesión (menú/rutas de alumno).
        group.MapGet("/features", (IStudentPortalSettings studentPortal) =>
            Results.Ok(new FeaturesResponse(studentPortal.StudentPortalEnabled))).AllowAnonymous();

        group.MapGet("/me", async (IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetCurrentUserQuery(), ct)).ToApiResult()).RequireAuthorization();
    }

    public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

    public sealed record FeaturesResponse(bool StudentPortalEnabled);

    public sealed record LogoutRequest(string? RefreshToken);
}
