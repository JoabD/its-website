using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Identity;

/// <summary>
/// ADR-038: the roles Usuarios can assign today and how they are called in the UI and in emails.
/// "Administrador regional" is <see cref="UserRole.RegionalCoordinator"/> — it already carried a
/// mandatory region and the server-side region filter (RN-09), so no new role or migration is needed.
/// </summary>
public static class StaffRoles
{
    public static readonly IReadOnlyList<UserRole> Assignable = [UserRole.Administrator, UserRole.RegionalCoordinator];

    public static bool IsAssignable(UserRole role) => Assignable.Contains(role);

    public static string Label(UserRole role) => role switch
    {
        UserRole.Administrator => "Administrador general",
        UserRole.RegionalCoordinator => "Administrador regional",
        UserRole.RegionalSecretary => "Secretario regional",
        UserRole.Teacher => "Profesor",
        UserRole.Student => "Alumno",
        _ => role.ToString(),
    };
}
