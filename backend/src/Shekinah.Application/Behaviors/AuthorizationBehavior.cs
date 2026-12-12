using Shekinah.Application.Abstractions;
using Shekinah.Domain.Common;

namespace Shekinah.Application.Behaviors;

/// <summary>
/// RN-08/RN-12: todo caso de uso es [Authorize] por defecto salvo <see cref="AllowAnonymousUseCaseAttribute"/>
/// (corrige hallazgo de auditoría #1: rutas POST sensibles sin autenticación en el legado).
/// </summary>
public sealed class AuthorizationBehavior<TRequest, TResponse>(ICurrentUser currentUser, IStudentPortalSettings studentPortal)
    : IPipelineBehavior<TRequest, TResponse>
{
    internal static readonly Error PasswordChangeRequired =
        Error.Forbidden("Auth.PasswordChangeRequired", "Debes cambiar tu contraseña temporal antes de continuar.");

    public Task<Result<TResponse>> HandleAsync(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        var type = typeof(TRequest);
        var allowAnonymous = Attribute.IsDefined(type, typeof(AllowAnonymousUseCaseAttribute));

        if (!allowAnonymous)
        {
            if (!currentUser.IsAuthenticated)
            {
                return Task.FromResult(Result.Failure<TResponse>(Error.Unauthorized("Auth.Required", "Se requiere autenticación.")));
            }

            // ADR-033: un token de alumno emitido antes de apagar el acceso deja de servir de inmediato.
            if (currentUser.Role == Domain.SharedKernel.UserRole.Student && !studentPortal.StudentPortalEnabled)
            {
                return Task.FromResult(Result.Failure<TResponse>(StudentPortal.Disabled));
            }

            // ADR-038: a regional administrator without a region in their token would otherwise
            // fall through RegionScopeResolver as "no restriction" — deny instead of widening scope.
            if (currentUser.Role is Domain.SharedKernel.UserRole.RegionalCoordinator or Domain.SharedKernel.UserRole.RegionalSecretary
                && string.IsNullOrWhiteSpace(currentUser.RegionId))
            {
                return Task.FromResult(Result.Failure<TResponse>(Error.Forbidden("Auth.RegionMissing", "Tu usuario regional no tiene una región asignada.")));
            }

            // ADR-040 (RN-24): with a temporary password the API itself refuses everything except
            // reading the current user and changing the password — the Angular guard is only UX.
            if (currentUser.MustChangePassword && !Attribute.IsDefined(type, typeof(AllowedBeforePasswordChangeAttribute)))
            {
                return Task.FromResult(Result.Failure<TResponse>(PasswordChangeRequired));
            }

            var requireRole = (RequireRoleAttribute?)Attribute.GetCustomAttribute(type, typeof(RequireRoleAttribute));
            if (requireRole is not null)
            {
                // "Un usuario puede tener múltiples roles" (2026-10): el rol principal sigue siendo
                // el camino normal, pero ExtraRoles (ver ICurrentUser.ExtraRoles) también cuenta —
                // así un Administrador que además es Profesor sigue pasando [RequireRole(Teacher,
                // Administrator)] por su rol principal (como siempre), Y alguien cuyo rol principal
                // NO es Teacher pero tiene Teacher como rol adicional también pasa ese mismo check.
                var hasPrimaryRole = currentUser.Role is not null && requireRole.Roles.Contains(currentUser.Role.Value);
                var hasExtraRole = requireRole.Roles.Any(currentUser.ExtraRoles.Contains);

                if (!hasPrimaryRole && !hasExtraRole)
                {
                    return Task.FromResult(Result.Failure<TResponse>(Error.Forbidden("Auth.Forbidden", "No tiene permisos para esta operación.")));
                }
            }
        }

        return next();
    }
}
