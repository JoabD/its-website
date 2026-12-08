using Shekinah.Domain.Academics;
using Shekinah.Domain.Academics.Policies;
using Shekinah.Domain.Catalog;
using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Academics;

public sealed record CurriculumSyncResult(int StudentsProcessed, int EnrollmentsCreated, int OfferingsCreated);

/// <summary>
/// RN-31 (ADR-021): inscripción automática al currículo, extraída de la antigua
/// <c>EnsureStudentOfferingsCommand</c> (que solo corría al abrir a un alumno en Calificaciones).
/// Crea, si falta, la oferta "pendiente" (sin profesor) de cada materia del plan + término + región
/// del alumno en el periodo activo, y lo inscribe. Se invoca al aprobar una solicitud, al dar de
/// alta un alumno (formulario o Excel), al promover (nuevo término), al crear/reactivar una materia
/// y desde "Sincronizar materias". Sin periodo activo no hace nada (no hay dónde inscribir): la
/// matriz y la promoción ya exigen periodo activo por su cuenta.
/// </summary>
public sealed class CurriculumEnrollmentService(
    ICourseOfferingRepository offerings, ISubjectRepository subjects, IAcademicPeriodRepository periods, IUserRepository users, IClock clock)
{
    /// <summary>Inscribe a UN alumno en todo su currículo actual y guarda.</summary>
    public async Task<Result<CurriculumSyncResult>> EnsureStudentAsync(User student, CancellationToken ct)
    {
        var period = await periods.GetActiveAsync(ct);
        if (period is null || !CurriculumEnrollmentPolicy.IsCandidate(student))
        {
            return Result.Success(new CurriculumSyncResult(0, 0, 0));
        }

        var workset = new OfferingWorkset(offerings);
        var result = await EnsureStudentAsync(student, period, workset, ct);
        if (result.IsFailure)
        {
            return Result.Failure<CurriculumSyncResult>(result.Error);
        }

        await workset.SaveAsync(ct);
        return Result.Success(new CurriculumSyncResult(1, result.Value, workset.CreatedCount));
    }

    /// <summary>Versión que trabaja sobre un <see cref="OfferingWorkset"/> compartido (no guarda).</summary>
    public async Task<Result<int>> EnsureStudentAsync(User student, AcademicPeriod period, OfferingWorkset workset, CancellationToken ct)
    {
        if (!CurriculumEnrollmentPolicy.IsCandidate(student))
        {
            return Result.Success(0);
        }

        var curriculum = await subjects.GetByTermAndPlanAsync(student.Academic!.CurrentTerm, student.Academic.Plan, ct);
        var created = 0;
        foreach (var subject in CurriculumEnrollmentPolicy.SubjectsFor(student, curriculum))
        {
            var enrollment = await EnsureEnrollmentAsync(student, subject, period, workset, ct);
            if (enrollment.IsFailure)
            {
                return Result.Failure<int>(enrollment.Error);
            }

            if (enrollment.Value.Created)
            {
                created++;
            }
        }

        return Result.Success(created);
    }

    /// <summary>Garantiza la oferta (periodo, materia, región del alumno) y la inscripción del alumno en ella.</summary>
    public async Task<Result<(CourseOffering Offering, bool Created)>> EnsureEnrollmentAsync(
        User student, Subject subject, AcademicPeriod period, OfferingWorkset workset, CancellationToken ct)
    {
        if (student.Region is null || student.Academic is null)
        {
            return Result.Failure<(CourseOffering, bool)>(Error.Validation("Curriculum.StudentWithoutRegion", "El alumno no tiene región o cuatrimestre/semestre asignado."));
        }

        var offering = await workset.FindAsync(period.Id, subject.Id, student.Region.Id, ct);
        if (offering is null)
        {
            var pending = CourseOffering.CreatePending(
                EntityId.NewId(),
                new PeriodRef(period.Id, period.Code.Value),
                new SubjectRef(subject.Id, subject.Name, subject.TermNumber?.Value),
                new RegionRefAcademics(student.Region.Id, student.Region.Code, student.Region.Name));
            if (pending.IsFailure)
            {
                return Result.Failure<(CourseOffering, bool)>(pending.Error);
            }

            offering = pending.Value;
            workset.AddNew(offering);
        }

        if (offering.Enrollments.Any(e => e.StudentId == student.Id))
        {
            return Result.Success((offering, false));
        }

        var enroll = offering.Enroll(student.Id, student.EnrollmentNumber.Value, student.Profile.FullName.FullName, student.Academic.CurrentTerm, clock);
        if (enroll.IsFailure)
        {
            return Result.Failure<(CourseOffering, bool)>(enroll.Error);
        }

        workset.MarkDirty(offering);
        return Result.Success((offering, true));
    }

    /// <summary>Materia nueva o reactivada: inscribe en ella a todos los alumnos activos de su plan + término.</summary>
    public async Task<Result<CurriculumSyncResult>> EnsureSubjectAsync(Subject subject, CancellationToken ct)
    {
        var period = await periods.GetActiveAsync(ct);
        if (period is null || !subject.IsActive || subject.ProgramType != ProgramType.Quarterly || subject.TermNumber is null)
        {
            return Result.Success(new CurriculumSyncResult(0, 0, 0));
        }

        var students = await users.GetActiveStudentsByPlanAndTermAsync(subject.Plan, subject.TermNumber, ct);
        var workset = new OfferingWorkset(offerings);
        var created = 0;
        var processed = 0;
        foreach (var student in students.Where(CurriculumEnrollmentPolicy.IsCandidate))
        {
            processed++;
            var result = await EnsureEnrollmentAsync(student, subject, period, workset, ct);
            if (result.IsFailure)
            {
                return Result.Failure<CurriculumSyncResult>(result.Error);
            }

            if (result.Value.Created)
            {
                created++;
            }
        }

        await workset.SaveAsync(ct);
        return Result.Success(new CurriculumSyncResult(processed, created, workset.CreatedCount));
    }

    /// <summary>"Sincronizar materias": aplica RN-31 a todos los alumnos activos (para los que ya existían antes de esta regla).</summary>
    public async Task<Result<CurriculumSyncResult>> SyncAllAsync(CancellationToken ct)
    {
        var period = await periods.GetActiveAsync(ct);
        if (period is null)
        {
            return Result.Failure<CurriculumSyncResult>(Error.Conflict("Curriculum.NoActivePeriod", "No hay un periodo activo: abre uno antes de sincronizar materias."));
        }

        var (students, _) = await users.SearchAsync(UserRole.Student, null, null, 1, 10_000, ct);
        var workset = new OfferingWorkset(offerings);
        var created = 0;
        var processed = 0;
        foreach (var student in students.Where(CurriculumEnrollmentPolicy.IsCandidate))
        {
            processed++;
            var result = await EnsureStudentAsync(student, period, workset, ct);
            if (result.IsFailure)
            {
                return Result.Failure<CurriculumSyncResult>(result.Error);
            }

            created += result.Value;
        }

        await workset.SaveAsync(ct);
        return Result.Success(new CurriculumSyncResult(processed, created, workset.CreatedCount));
    }
}
