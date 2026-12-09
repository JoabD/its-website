namespace Shekinah.Domain.Academics.Policies;

/// <summary>
/// RN-28 (ADR-021): promedio = media aritmética de las calificaciones, TRUNCADA (no redondeada) a
/// un decimal — 8.66 ⇒ 8.6, 9.99 ⇒ 9.9. Se usa igual para el promedio de un cuatrimestre/semestre
/// y para el promedio general. Función pura, sin estado.
/// </summary>
public static class GradeAveragePolicy
{
    /// <summary>Null si no hay ninguna calificación (nunca 0: "sin promedio" no es "promedio cero").</summary>
    public static decimal? Average(IEnumerable<decimal> grades)
    {
        var values = grades as IReadOnlyCollection<decimal> ?? grades.ToList();
        if (values.Count == 0)
        {
            return null;
        }

        return Truncate(values.Sum() / values.Count);
    }

    /// <summary>Trunca hacia abajo a un decimal (las calificaciones nunca son negativas).</summary>
    public static decimal Truncate(decimal value) => Math.Truncate(value * 10m) / 10m;
}
