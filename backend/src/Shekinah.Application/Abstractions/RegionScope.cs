using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;


namespace Shekinah.Application.Abstractions;

/// <summary>
/// ADR-038: region-scoped administrators ("Administrador regional" = <see cref="UserRole.RegionalCoordinator"/>)
/// only see and change data of their own region (Región 1, Región 2, …, Virtual). These helpers are
/// the single way handlers apply that rule, always on the server and never trusting the region the
/// client sends: a global Administrator gets what was requested; a regional one gets their own region,
/// or Forbidden if they asked for another.
/// </summary>
public static class RegionScope
{
    public static readonly Error OutOfScope =
        Error.Forbidden("Region.OutOfScope", "Solo puedes consultar y modificar la información de tu región.");

    /// <summary>The region a query must use: the requested one, or the caller's mandatory region.</summary>
    public static Result<string?> Restrict(this IRegionScopeResolver? scope, string? requestedRegionId)
    {
        var mandatory = scope?.ResolveMandatoryRegionId();
        if (mandatory is null)
        {
            return Result.Success(requestedRegionId);
        }

        return string.IsNullOrWhiteSpace(requestedRegionId) || requestedRegionId == mandatory
            ? Result.Success<string?>(mandatory)
            : Result.Failure<string?>(OutOfScope);
    }

    /// <summary>True if the caller may act on something that belongs to <paramref name="regionId"/>.</summary>
    public static bool Allows(this IRegionScopeResolver? scope, string? regionId)
    {
        var mandatory = scope?.ResolveMandatoryRegionId();
        return mandatory is null || mandatory == regionId;
    }

    /// <summary>True if the caller may act on this user (a regional admin only on users of their region).</summary>
    public static bool Allows(this IRegionScopeResolver? scope, User user) => scope.Allows(user.Region?.Id);
}
