using Shekinah.Domain.Academics;
using Shekinah.Domain.Academics.Policies;
using Shekinah.Domain.Catalog;
using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Academics.Grading;

/// <summary>
/// Un "grupo" de la pantalla de Calificaciones (ADR-021, ADR-026): modalidad + región (o todas) +
/// plan + cuatrimestre/semestre, en el periodo activo. El plan es una dimensión propia — NO se
/// deriva de la modalidad: todo alumno de nuevo ingreso entra Cuatrimestral (RN-05) sea cual sea su
/// modalidad, y el Semestral existe para altas manuales de alumnos que ya venían cursando. Solo
/// Virtual y Presencial; los diplomados quedan fuera de alcance.
/// <see cref="StudentsInOtherPlan"/> es solo un aviso: cuántos alumnos de la misma modalidad,
/// región y término están en el OTRO plan (para que el usuario cambie el filtro si los busca).
/// ADR-027: en Virtual la región es opcional — sin región, el grupo son TODOS los alumnos virtuales
/// del plan y término (la pantalla ya no pide "Región Virtual"). Presencial sigue exigiéndola donde
/// el caso de uso la pide (<c>requireRegion</c>).
/// </summary>
public sealed record GradeGroup(
    Modality Modality, StudyPlan Plan, int Term, Region? Region, AcademicPeriod Period,
    IReadOnlyList<Subject> Subjects, IReadOnlyList<User> Students, int StudentsInOtherPlan)
{
    public string TermLabel => AcademicLabels.Term(Plan, Term);

    /// <summary>Id de la región filtrada, o vacío si el grupo abarca todas las regiones de la modalidad.</summary>
    public string RegionKey => Region?.Id ?? string.Empty;

    public string RegionLabel => Region?.Name ?? (Modality == Modality.Online ? "Virtual" : "Todas las regiones");
}

/// <remarks>ADR-038: every grade/promotion/report-card use case resolves its group here, so this is the
/// single place where a regional administrator is pinned to their own region (requesting another
/// region is Forbidden; requesting none means "mine").</remarks>
public sealed class GradeGroupResolver(
    IUserRepository users, ISubjectRepository subjects, IRegionRepository regions, IAcademicPeriodRepository periods,
    Abstractions.IRegionScopeResolver? regionScope = null)
{
    public async Task<Result<GradeGroup>> ResolveAsync(
        Modality modality, string? regionId, StudyPlan plan, int term, bool requireRegion, CancellationToken ct)
    {
        if (modality is not (Modality.Online or Modality.Onsite))
        {
            return Result.Failure<GradeGroup>(Error.Validation("Grades.UnsupportedModality", "Solo se califican grupos Virtuales o Presenciales."));
        }

        if (!Enum.IsDefined(plan))
        {
            return Result.Failure<GradeGroup>(Error.Validation("Grades.InvalidPlan", "El plan debe ser Cuatrimestral o Semestral."));
        }

        var termResult = TermNumber.Create(term);
        if (termResult.IsFailure || termResult.Value.IsGraduated)
        {
            return Result.Failure<GradeGroup>(Error.Validation("Grades.InvalidTerm", "El cuatrimestre/semestre debe estar entre 1 y 6."));
        }

        var scoped = Abstractions.RegionScope.Restrict(regionScope, regionId);
        if (scoped.IsFailure)
        {
            return Result.Failure<GradeGroup>(scoped.Error);
        }

        regionId = scoped.Value;

        if (requireRegion && modality == Modality.Onsite && string.IsNullOrWhiteSpace(regionId))
        {
            return Result.Failure<GradeGroup>(Error.Validation("Grades.RegionRequired", "Selecciona una región."));
        }

        Region? region = null;
        if (!string.IsNullOrWhiteSpace(regionId))
        {
            region = await regions.GetByIdAsync(regionId, ct);
            if (region is null)
            {
                return Result.Failure<GradeGroup>(Error.NotFound("Region.NotFound", "Región no encontrada."));
            }

            if (!region.ModalityScope.Contains(modality))
            {
                return Result.Failure<GradeGroup>(Error.Validation("Grades.RegionDoesNotServeModality", $"La región {region.Name} no ofrece la modalidad {AcademicLabels.ModalityName(modality)}."));
            }
        }

        var period = await periods.GetActiveAsync(ct);
        if (period is null)
        {
            return Result.Failure<GradeGroup>(Error.Conflict("Grades.NoActivePeriod", "No hay un periodo activo."));
        }

        var groupSubjects = (await subjects.GetByTermAndPlanAsync(termResult.Value, plan, ct))
            .Where(s => s.IsActive && s.ProgramType == ProgramType.Quarterly)
            .OrderBy(s => s.DisplayOrder).ThenBy(s => s.Name, StringComparer.Ordinal)
            .ToList();

        var otherPlan = plan == StudyPlan.Quarterly ? StudyPlan.Semester : StudyPlan.Quarterly;
        IReadOnlyList<User> candidates = region is not null
            ? await users.GetActiveStudentsInRegionAsync(region.Id, termResult.Value, ct)
            : [
                .. await users.GetActiveStudentsByPlanAndTermAsync(plan, termResult.Value, ct),
                .. await users.GetActiveStudentsByPlanAndTermAsync(otherPlan, termResult.Value, ct),
            ];

        var sameModality = candidates
            .Where(s => s.Role == UserRole.Student && s.Modality == modality && s.Academic is { IsGraduated: false } && s.Region is not null)
            .ToList();
        var students = sameModality.Where(s => s.Academic!.Plan == plan)
            .OrderBy(s => s.Profile.FullName.FullName, StringComparer.CurrentCulture)
            .ToList();

        return Result.Success(new GradeGroup(
            modality, plan, term, region, period, groupSubjects, students, sameModality.Count - students.Count));
    }
}

/// <summary>Calificación vigente de un alumno en una materia, y dónde vive (oferta + inscripción).</summary>
public sealed record GradeEntryLocation(CourseOffering Offering, Enrollment Enrollment);

/// <summary>
/// Índice (alumno, materia) → inscripción, sobre un <see cref="OfferingWorkset"/>. Si un alumno
/// tiene la misma materia en varios periodos, gana la del periodo activo; si no existe ahí, la más
/// recientemente calificada (alumnos que no se promovieron antes de abrir el periodo nuevo).
/// </summary>
public sealed class GradeBook
{
    private readonly Dictionary<(string StudentId, string SubjectId), GradeEntryLocation> _entries = [];

    private GradeBook() { }

    public static async Task<GradeBook> LoadAsync(
        GradeGroup group, ICourseOfferingRepository repository, OfferingWorkset workset, CancellationToken ct)
    {
        var book = new GradeBook();
        if (group.Subjects.Count == 0 || group.Students.Count == 0)
        {
            return book;
        }

        var subjectIds = group.Subjects.Select(s => s.Id).ToList();
        foreach (var regionId in group.Students.Select(s => s.Region!.Id).Distinct())
        {
            workset.Track(await repository.GetBySubjectsAndRegionAsync(subjectIds, regionId, ct));
        }

        var studentIds = group.Students.Select(s => s.Id).ToHashSet();
        var subjectIdSet = subjectIds.ToHashSet();
        foreach (var offering in workset.Tracked.Where(o => subjectIdSet.Contains(o.Subject.Id)))
        {
            foreach (var enrollment in offering.Enrollments.Where(e => studentIds.Contains(e.StudentId) && e.Status == EnrollmentStatus.Active))
            {
                book.Consider(offering, enrollment, group.Period.Id);
            }
        }

        return book;
    }

    public GradeEntryLocation? Find(string studentId, string subjectId) =>
        _entries.TryGetValue((studentId, subjectId), out var location) ? location : null;

    public void Set(string studentId, string subjectId, GradeEntryLocation location) => _entries[(studentId, subjectId)] = location;

    private void Consider(CourseOffering offering, Enrollment enrollment, string activePeriodId)
    {
        var key = (enrollment.StudentId, offering.Subject.Id);
        if (!_entries.TryGetValue(key, out var current))
        {
            _entries[key] = new GradeEntryLocation(offering, enrollment);
            return;
        }

        var currentIsActive = current.Offering.Period.Id == activePeriodId;
        var candidateIsActive = offering.Period.Id == activePeriodId;
        if (currentIsActive && !candidateIsActive)
        {
            // La del periodo activo gana… salvo que esté vacía y la otra tenga calificación.
            if (current.Enrollment.Grade is null && enrollment.Grade is not null)
            {
                _entries[key] = new GradeEntryLocation(offering, enrollment);
            }

            return;
        }

        if (candidateIsActive && !(current.Enrollment.Grade is not null && enrollment.Grade is null))
        {
            _entries[key] = new GradeEntryLocation(offering, enrollment);
            return;
        }

        if ((enrollment.GradedAtUtc ?? DateTime.MinValue) > (current.Enrollment.GradedAtUtc ?? DateTime.MinValue))
        {
            _entries[key] = new GradeEntryLocation(offering, enrollment);
        }
    }
}
