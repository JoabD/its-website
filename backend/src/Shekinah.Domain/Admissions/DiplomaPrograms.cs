namespace Shekinah.Domain.Admissions;

/// <summary>
/// Catalog of diploma programs ("Diplomados") an applicant can choose when the modality is
/// <see cref="SharedKernel.Modality.Diploma"/>. Hardcoded on purpose (client request, 2026-12):
/// for now there is a single program. If it grows or must be editable from Settings, move it to a
/// Mongo-backed catalog like <see cref="ChecklistItemDefinition"/> (see ADR-018).
/// The frontend keeps the same list in <c>DIPLOMA_PROGRAMS</c> (domain/models.ts); keep both in sync.
/// </summary>
public static class DiplomaPrograms
{
    public const string PastoralCounselingAndPsychology = "Consejería y Psicología Pastoral";

    public static IReadOnlyList<string> All { get; } = [PastoralCounselingAndPsychology];

    /// <summary>Returns the canonical name if <paramref name="value"/> matches a known program
    /// (case-insensitive, surrounding whitespace ignored); otherwise null.</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return All.FirstOrDefault(p => string.Equals(p, trimmed, StringComparison.OrdinalIgnoreCase));
    }
}
