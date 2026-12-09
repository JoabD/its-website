namespace Shekinah.Domain.Academics.Policies;

/// <summary>
/// RN-30 (ADR-021): el Kardex oficial completo solo se emite cuando el alumno tiene boleta
/// congelada (<see cref="ReportCards.TermReportCard"/>) de TODOS los cuatrimestres/semestres de su
/// plan, o ya es Egresado. Mientras tanto, lo que procede es una "Constancia de estudios".
/// </summary>
public static class OfficialKardexPolicy
{
    /// <summary>Ambos planes (Cuatrimestral y Semestral) tienen 6 periodos.</summary>
    public const int TermsPerPlan = 6;

    /// <summary>Cuatrimestres/semestres sin boleta congelada (vacío si el Kardex ya procede).</summary>
    public static IReadOnlyList<int> MissingTerms(IEnumerable<int> frozenTerms, bool isGraduated)
    {
        if (isGraduated)
        {
            return [];
        }

        var frozen = frozenTerms.ToHashSet();
        return Enumerable.Range(1, TermsPerPlan).Where(t => !frozen.Contains(t)).ToList();
    }

    public static bool IsAvailable(IEnumerable<int> frozenTerms, bool isGraduated) => MissingTerms(frozenTerms, isGraduated).Count == 0;
}
