using Shekinah.Application.Abstractions;
using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Identity.GetCurrentUser;

[AllowedBeforePasswordChange]
public sealed record GetCurrentUserQuery : IQuery<CurrentUserResponse>;

/// <summary><paramref name="ExtraRoles"/> (2026-10, "un usuario puede tener múltiples roles"): el
/// frontend la necesita para decidir si mostrar accesos de Profesor (menú "Materias", filtros de
/// guardia de ruta) a alguien cuyo rol principal no es Teacher — ver AuthStore/roleGuard.</summary>
public sealed record CurrentUserResponse(
    string Id, int EnrollmentNumber, UserRole Role, string FullName, string Email,
    string? RegionName, Modality? Modality, int? CurrentTerm, bool MustChangePassword, IReadOnlyList<UserRole> ExtraRoles,
    string? RegionId = null);

public sealed class GetCurrentUserQueryHandler(Domain.Identity.IUserRepository users, ICurrentUser currentUser)
    : IQueryHandler<GetCurrentUserQuery, CurrentUserResponse>
{
    public async Task<Result<CurrentUserResponse>> HandleAsync(GetCurrentUserQuery query, CancellationToken ct)
    {
        if (currentUser.UserId is null)
        {
            return Result.Failure<CurrentUserResponse>(Error.Unauthorized("Auth.Required", "Se requiere autenticación."));
        }

        var user = await users.GetByIdAsync(currentUser.UserId, ct);
        if (user is null)
        {
            return Result.Failure<CurrentUserResponse>(Error.NotFound("User.NotFound", "Usuario no encontrado."));
        }

        return Result.Success(new CurrentUserResponse(
            user.Id, user.EnrollmentNumber.Value, user.Role, user.Profile.FullName.FullName, user.Profile.Email?.Value ?? string.Empty,
            user.Region?.Name, user.Modality, user.Academic?.CurrentTerm.Value, user.Credentials.MustChangePassword, user.ExtraRoles, user.Region?.Id));
    }
}
