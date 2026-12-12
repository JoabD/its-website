using FluentValidation;
using Shekinah.Application.Abstractions;
using Shekinah.Domain.Common;

namespace Shekinah.Application.Identity.ChangePassword;

/// <summary>RN-24: obligatorio en el primer login o tras un reseteo. Ningún otro caso de uso responde hasta que
/// ocurra (ADR-040: AuthorizationBehavior + claim "pwdChange" del token). Devuelve un par de tokens nuevo, sin esa
/// marca, porque el cambio revoca todas las sesiones — incluida la actual.</summary>
[AllowedBeforePasswordChange]
public sealed record ChangePasswordCommand(string UserId, string CurrentPassword, string NewPassword) : ICommand<ChangePasswordResponse>;

public sealed record ChangePasswordResponse(string AccessToken, DateTime AccessTokenExpiresAtUtc, string RefreshToken);

public sealed class ChangePasswordCommandValidator : AbstractValidator<ChangePasswordCommand>
{
    public ChangePasswordCommandValidator()
    {
        // Ajustado a pedido explícito del cliente (era MinimumLength(12) — considerado excesivo para
        // el usuario final). 8 caracteres + alfanumérico sigue siendo razonable y es el mínimo que
        // ya validaba el frontend (change-password.component.ts), así que ahora ambos coinciden —
        // antes un password de 8-11 caracteres pasaba la validación del cliente y luego el backend
        // lo rechazaba, una inconsistencia silenciosa que el usuario nunca podía explicarse.
        RuleFor(x => x.NewPassword).MinimumLength(8).WithMessage("La nueva contraseña debe tener al menos 8 caracteres.");
        RuleFor(x => x.NewPassword).Matches("[A-Za-z]").Matches("[0-9]").WithMessage("La nueva contraseña debe ser alfanumérica.");
    }
}

public sealed class ChangePasswordCommandHandler(
    Domain.Identity.IUserRepository users, IPasswordHasher passwordHasher, Domain.Common.IClock clock,
    ITokenService tokenService, RefreshToken.IRefreshTokenStore refreshTokens)
    : ICommandHandler<ChangePasswordCommand, ChangePasswordResponse>
{
    public async Task<Result<ChangePasswordResponse>> HandleAsync(ChangePasswordCommand command, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(command.UserId, ct);
        if (user is null)
        {
            return Result.Failure<ChangePasswordResponse>(Error.NotFound("User.NotFound", "Usuario no encontrado."));
        }

        if (!passwordHasher.Verify(command.CurrentPassword, user.Credentials.PasswordHash))
        {
            return Result.Failure<ChangePasswordResponse>(Error.Validation("ChangePassword.WrongCurrent", "La contraseña actual no es correcta."));
        }

        var result = user.ChangePassword(passwordHasher.Hash(command.NewPassword), clock);
        if (result.IsFailure)
        {
            return Result.Failure<ChangePasswordResponse>(result.Error);
        }

        await users.UpdateAsync(user, ct);

        // Security audit 2026-12: a new password ends every other session (stolen refresh tokens stop working).
        await refreshTokens.RevokeAllForUserAsync(user.Id, ct);

        var (accessToken, expiresAt) = tokenService.CreateAccessToken(
            user.Id, user.EnrollmentNumber.Value, user.Role, user.Region?.Id, user.ExtraRoles, user.Credentials.MustChangePassword);
        var (refreshToken, refreshExpiresAt) = tokenService.CreateRefreshToken();
        await refreshTokens.StoreAsync(user.Id, refreshToken, refreshExpiresAt, ct);

        return Result.Success(new ChangePasswordResponse(accessToken, expiresAt, refreshToken));
    }
}
