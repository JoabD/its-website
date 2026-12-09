using Microsoft.Extensions.Options;
using Shekinah.Application.Abstractions;

namespace Shekinah.Infrastructure.Features;

/// <summary>Sección <c>Features</c> de la configuración (ADR-033).</summary>
public sealed class FeatureSettings
{
    public const string SectionName = "Features";

    /// <summary>
    /// Acceso de los alumnos al sistema (login, Mis materias, Mi Kardex, Mi información). Apagado por
    /// omisión: el cliente decidió en 2026-12 que "por ahora" los alumnos no tienen usuario.
    /// </summary>
    public bool StudentPortalEnabled { get; set; }
}

/// <summary>Implementación de <see cref="IStudentPortalSettings"/> sobre <see cref="FeatureSettings"/>.</summary>
public sealed class FeatureStudentPortalSettings(IOptions<FeatureSettings> options) : IStudentPortalSettings
{
    public bool StudentPortalEnabled => options.Value.StudentPortalEnabled;
}
