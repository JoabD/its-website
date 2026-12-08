using Shekinah.Domain.Academics.Policies;
using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Domain.Academics.ReportCards;

/// <summary>Datos del alumno congelados al emitir la boleta (no cambian si después se edita su perfil).</summary>
public sealed record ReportCardStudentSnapshot(
    string StudentId, int EnrollmentNumber, string? Matricula, string FullName,
    Modality? Modality, string? RegionId, string? RegionName, StudyPlan Plan);

/// <summary>Una materia de la boleta. <see cref="NotPresented"/> = RN-27 (se registró 7 automático).</summary>
public sealed record ReportCardLine(string SubjectId, string SubjectName, int DisplayOrder, decimal Grade, bool NotPresented);

/// <summary>Bitácora de una corrección posterior al congelamiento (RN-29).</summary>
public sealed record ReportCardCorrection(
    string SubjectId, string SubjectName, decimal PreviousGrade, bool PreviousNotPresented, decimal NewGrade,
    decimal NewCapturedValue, string Reason, DateTime CorrectedAtUtc, string CorrectedByUserId);

/// <summary>
/// RN-29 (ADR-021): boleta congelada de UN alumno en UN cuatrimestre/semestre, creada al promoverlo.
/// Es inmutable: lo único que puede cambiarla es <see cref="Correct"/>, un comando explícito que
/// deja rastro (<see cref="Corrections"/>) y sube la <see cref="Revision"/> — la boleta reimpresa
/// muestra la marca de corrección. Es la fuente del Kardex oficial (RN-30).
/// </summary>
public sealed class TermReportCard : AggregateRoot<string>
{
    private readonly List<ReportCardLine> _lines = [];
    private readonly List<ReportCardCorrection> _corrections = [];

    private TermReportCard() { }

    public string Folio { get; private set; } = string.Empty;

    public ReportCardStudentSnapshot Student { get; private set; } = null!;

    public string PeriodId { get; private set; } = string.Empty;

    public string PeriodName { get; private set; } = string.Empty;

    /// <summary>Cuatrimestre/semestre (1..6) que esta boleta cierra.</summary>
    public int Term { get; private set; }

    public IReadOnlyList<ReportCardLine> Lines => _lines.AsReadOnly();

    /// <summary>RN-28: media truncada a un decimal.</summary>
    public decimal Average { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public string CreatedByUserId { get; private set; } = string.Empty;

    public IReadOnlyList<ReportCardCorrection> Corrections => _corrections.AsReadOnly();

    /// <summary>1 = emisión original; cada corrección suma 1.</summary>
    public int Revision => _corrections.Count + 1;

    public bool HasNotPresentedSubjects => _lines.Any(l => l.NotPresented);

    public static Result<TermReportCard> Freeze(
        string id, string folio, ReportCardStudentSnapshot student, string periodId, string periodName, int term,
        IReadOnlyList<ReportCardLine> lines, string createdByUserId, IClock clock)
    {
        if (term is < 1 or > 6)
        {
            return Result.Failure<TermReportCard>(Error.Validation("TermReportCard.InvalidTerm", "La boleta debe corresponder a un cuatrimestre/semestre entre 1 y 6."));
        }

        if (lines.Count == 0)
        {
            return Result.Failure<TermReportCard>(Error.Validation("TermReportCard.NoSubjects", "No se puede emitir una boleta sin materias."));
        }

        if (lines.Select(l => l.SubjectId).Distinct().Count() != lines.Count)
        {
            return Result.Failure<TermReportCard>(Error.Validation("TermReportCard.DuplicatedSubject", "Una materia aparece dos veces en la boleta."));
        }

        if (lines.Any(l => l.Grade is < Grade.Floor or > Grade.Max))
        {
            return Result.Failure<TermReportCard>(Error.Validation("TermReportCard.InvalidGrade", "Toda materia de la boleta debe tener una calificación entre 7 y 10."));
        }

        if (string.IsNullOrWhiteSpace(folio) || string.IsNullOrWhiteSpace(periodId))
        {
            return Result.Failure<TermReportCard>(Error.Validation("TermReportCard.Incomplete", "Folio y periodo son requeridos."));
        }

        var card = new TermReportCard
        {
            Id = id,
            Folio = folio,
            Student = student,
            PeriodId = periodId,
            PeriodName = periodName,
            Term = term,
            CreatedAtUtc = clock.UtcNow,
            CreatedByUserId = createdByUserId,
        };
        card._lines.AddRange(lines.OrderBy(l => l.DisplayOrder).ThenBy(l => l.SubjectName, StringComparer.Ordinal));
        card.RecalculateAverage();
        return Result.Success(card);
    }

    public static TermReportCard Rehydrate(
        string id, string folio, ReportCardStudentSnapshot student, string periodId, string periodName, int term,
        IEnumerable<ReportCardLine> lines, decimal average, DateTime createdAtUtc, string createdByUserId,
        IEnumerable<ReportCardCorrection> corrections)
    {
        var card = new TermReportCard
        {
            Id = id,
            Folio = folio,
            Student = student,
            PeriodId = periodId,
            PeriodName = periodName,
            Term = term,
            Average = average,
            CreatedAtUtc = createdAtUtc,
            CreatedByUserId = createdByUserId,
        };
        card._lines.AddRange(lines);
        card._corrections.AddRange(corrections);
        return card;
    }

    /// <summary>
    /// RN-29: única vía para cambiar una boleta congelada. Exige un motivo, deja rastro de la
    /// calificación anterior y quita la marca "no presentó" de esa materia.
    /// </summary>
    public Result Correct(string subjectId, Grade newGrade, string reason, string correctedByUserId, IClock clock)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return Result.Failure(Error.Validation("TermReportCard.ReasonRequired", "Indica el motivo de la corrección."));
        }

        var index = _lines.FindIndex(l => l.SubjectId == subjectId);
        if (index < 0)
        {
            return Result.Failure(Error.NotFound("TermReportCard.SubjectNotFound", "La materia no forma parte de esta boleta."));
        }

        var line = _lines[index];
        if (line.Grade == newGrade.Value && !line.NotPresented)
        {
            return Result.Failure(Error.Conflict("TermReportCard.NoChange", "La calificación es la misma que ya tiene la boleta."));
        }

        _corrections.Add(new ReportCardCorrection(
            line.SubjectId, line.SubjectName, line.Grade, line.NotPresented, newGrade.Value, newGrade.CapturedValue,
            reason.Trim(), clock.UtcNow, correctedByUserId));
        _lines[index] = line with { Grade = newGrade.Value, NotPresented = false };
        RecalculateAverage();
        return Result.Success();
    }

    private void RecalculateAverage() => Average = GradeAveragePolicy.Average(_lines.Select(l => l.Grade)) ?? 0m;
}
