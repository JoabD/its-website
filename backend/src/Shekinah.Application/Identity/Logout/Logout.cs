using Shekinah.Application.Abstractions;
using Shekinah.Application.Identity.RefreshToken;
using Shekinah.Domain.Common;

namespace Shekinah.Application.Identity.Logout;

/// <summary>
/// Security audit 2026-12: POST /auth/logout used to return 204 without touching anything, so a
/// refresh token copied from the browser kept working for up to 7 days after "Cerrar sesión".
/// Logging out now revokes the refresh token the client presents. Anonymous on purpose: revoking a
/// token you already hold grants nothing, and the access token may already be expired when the
/// user logs out.
/// </summary>
[AllowAnonymousUseCase]
public sealed record LogoutCommand(string? RefreshToken) : ICommand<Unit>;

public sealed class LogoutCommandHandler(IRefreshTokenStore store) : ICommandHandler<LogoutCommand, Unit>
{
    public async Task<Result<Unit>> HandleAsync(LogoutCommand command, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(command.RefreshToken))
        {
            await store.RevokeAsync(command.RefreshToken, null, ct);
        }

        return Result.Success(Unit.Value);
    }
}
