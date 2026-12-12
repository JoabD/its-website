using FluentValidation;
using Shekinah.Application.Abstractions;
using Shekinah.Domain.Academics;
using Shekinah.Domain.Academics.Policies;
using Shekinah.Domain.Academics.ReportCards;
using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Academics.Grading;

public sealed record GradeMatrixSubject(string Id, string Code, string Name, int DisplayOrder);

public sealed record GradeMatrixCell(string SubjectId, decimal? Grade, decimal? CapturedValue, bool IsAdjusted, bool NotPresented);

public sealed record GradeMatrixRow(
    string StudentId, int EnrollmentNumber, string? Matricula, string FullName, string? RegionName,
    IReadOnlyList<GradeMatrixCell> Cells, decimal? Average, int GradedCount, string? ReportCardId = null);

public sealed record GradeMatrixResponse(
    string PeriodId, string PeriodName, Modality Modality, StudyPlan Plan, string? RegionId, string RegionName, int Term, string TermLabel,
    IReadOnlyList<GradeMatrixSubject> Subjects, IReadOnlyList<GradeMatrixRow> Rows, int StudentsInOtherPlan);

/// <summary>
/// Calificaciones → matriz tipo hoja de cálculo (ADR-021): un renglón por alumno, una columna por
/// materia del cuatrimestre/semestre filtrado y el promedio (RN-28). Sustituye a
/// <c>grading-roster</c> y a las vistas "por oferta"/"por alumno". Solo Administrador (ADR-022).
/// </summary>
[RequireRole(UserRole.Administrator, UserRole.RegionalCoordinator)]
public sealed record GetGradeMatrixQuery(Modality Modality, string? RegionId, int Term, StudyPlan Plan = StudyPlan.Quarterly) : IQuery<GradeMatrixResponse>;

/// <remarks>ADR-028/ADR-029: <see cref="GradeMatrixRow.ReportCardId"/> es la boleta congelada del alumno
/// para ese término, si existe: «Descargar boleta» la baja aunque falten calificaciones en la matriz.</remarks>
public sealed class GetGradeMatrixQueryHandler(GradeGroupResolver resolver, ICourseOfferingRepository offerings, ITermReportCardRepository reportCards)
    : IQueryHandler<GetGradeMatrixQuery, GradeMatrixResponse>
{
    public async Task<Result<GradeMatrixResponse>> HandleAsync(GetGradeMatrixQuery query, CancellationToken ct)
    {
        var groupResult = await resolver.ResolveAsync(query.Modality, query.RegionId, query.Plan, query.Term, requireRegion: true, ct);
        if (groupResult.IsFailure)
        {
            return Result.Failure<GradeMatrixResponse>(groupResult.Error);
        }

        var group = groupResult.Value;
        var book = await GradeBook.LoadAsync(group, offerings, new OfferingWorkset(offerings), ct);
        var frozen = (await reportCards.GetByTermAsync(group.Term, group.Modality, group.Plan, group.Region?.Id, ct))
            .GroupBy(c => c.Student.StudentId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.CreatedAtUtc).First().Id);

        var rows = group.Students.Select(student =>
        {
            var cells = group.Subjects.Select(subject =>
            {
                var grade = book.Find(student.Id, subject.Id)?.Enrollment;
                return new GradeMatrixCell(
                    subject.Id, grade?.Grade?.Value, grade?.Grade?.CapturedValue, grade?.Grade?.IsAdjusted ?? false, grade?.NotPresented ?? false);
            }).ToList();

            var graded = cells.Where(c => c.Grade is not null).Select(c => c.Grade!.Value).ToList();
            return new GradeMatrixRow(
                student.Id, student.EnrollmentNumber.Value, student.Matricula, student.Profile.FullName.FullName, student.Region?.Name,
                cells, GradeAveragePolicy.Average(graded), graded.Count, frozen.GetValueOrDefault(student.Id));
        }).ToList();

        return Result.Success(new GradeMatrixResponse(
            group.Period.Id, group.Period.Name, group.Modality, group.Plan, group.Region?.Id, group.RegionLabel, group.Term, group.TermLabel,
            group.Subjects.Select(s => new GradeMatrixSubject(s.Id, s.Code, s.Name, s.DisplayOrder)).ToList(),
            rows, group.StudentsInOtherPlan));
    }
}

public sealed record GradeMatrixEntry(string StudentId, string SubjectId, decimal Grade);

public sealed record GradeMatrixEntryError(string StudentId, string SubjectId, string Code, string Message);

public sealed record SaveGradeMatrixResponse(int Saved, int Adjusted, int Unchanged, IReadOnlyList<GradeMatrixEntryError> Errors);

/// <summary>
/// "Guardar cambios" de la matriz y confirmación de la importación por Excel (un solo camino de
/// escritura, ADR-021). Cada entrada es (alumno, materia, calificación); las que no cambian se
/// cuentan aparte. RN-25: decimales con un dígito, &lt; 7 se guarda como 7. Si el alumno todavía no
/// tenía la inscripción, se crea aquí (RN-31). Una entrada inválida no tumba a las demás.
/// </summary>
[RequireRole(UserRole.Administrator, UserRole.RegionalCoordinator)]
public sealed record SaveGradeMatrixCommand(
    Modality Modality, string? RegionId, int Term, IReadOnlyList<GradeMatrixEntry> Entries, StudyPlan Plan = StudyPlan.Quarterly)
    : ICommand<SaveGradeMatrixResponse>, ITransactionalCommand;

public sealed class SaveGradeMatrixCommandValidator : AbstractValidator<SaveGradeMatrixCommand>
{
    public SaveGradeMatrixCommandValidator()
    {
        RuleFor(x => x.RegionId).NotEmpty().When(x => x.Modality == Modality.Onsite).WithMessage("Selecciona una región.");
        RuleFor(x => x.Entries).NotNull();
        RuleFor(x => x.Entries.Count).LessThanOrEqualTo(5000).WithMessage("Demasiadas calificaciones en un solo guardado.");
    }
}

public sealed class SaveGradeMatrixCommandHandler(
    GradeGroupResolver resolver, ICourseOfferingRepository offerings, CurriculumEnrollmentService curriculum, ICurrentUser currentUser, IClock clock)
    : ICommandHandler<SaveGradeMatrixCommand, SaveGradeMatrixResponse>
{
    public async Task<Result<SaveGradeMatrixResponse>> HandleAsync(SaveGradeMatrixCommand command, CancellationToken ct)
    {
        var groupResult = await resolver.ResolveAsync(command.Modality, command.RegionId, command.Plan, command.Term, requireRegion: true, ct);
        if (groupResult.IsFailure)
        {
            return Result.Failure<SaveGradeMatrixResponse>(groupResult.Error);
        }

        var group = groupResult.Value;
        var workset = new OfferingWorkset(offerings);
        var book = await GradeBook.LoadAsync(group, offerings, workset, ct);
        var students = group.Students.ToDictionary(s => s.Id);
        var subjects = group.Subjects.ToDictionary(s => s.Id);
        var gradedBy = currentUser.UserId ?? "system";

        var errors = new List<GradeMatrixEntryError>();
        int saved = 0, adjusted = 0, unchanged = 0;

        foreach (var entry in command.Entries)
        {
            if (!students.TryGetValue(entry.StudentId, out var student))
            {
                errors.Add(new GradeMatrixEntryError(entry.StudentId, entry.SubjectId, "STUDENT_NOT_IN_GROUP", "El alumno no pertenece a este grupo."));
                continue;
            }

            if (!subjects.TryGetValue(entry.SubjectId, out var subject))
            {
                errors.Add(new GradeMatrixEntryError(entry.StudentId, entry.SubjectId, "SUBJECT_NOT_IN_GROUP", "La materia no pertenece a este cuatrimestre/semestre."));
                continue;
            }

            var gradeResult = Grade.Create(entry.Grade);
            if (gradeResult.IsFailure)
            {
                errors.Add(new GradeMatrixEntryError(entry.StudentId, entry.SubjectId, "INVALID_GRADE", gradeResult.Error.Message));
                continue;
            }

            var location = book.Find(student.Id, subject.Id);
            if (location is null)
            {
                var ensured = await curriculum.EnsureEnrollmentAsync(student, subject, group.Period, workset, ct);
                if (ensured.IsFailure)
                {
                    errors.Add(new GradeMatrixEntryError(entry.StudentId, entry.SubjectId, "ENROLLMENT_FAILED", ensured.Error.Message));
                    continue;
                }

                location = new GradeEntryLocation(ensured.Value.Offering, ensured.Value.Offering.Enrollments.First(e => e.StudentId == student.Id));
                book.Set(student.Id, subject.Id, location);
            }

            var current = location.Enrollment.Grade;
            if (current is not null && current.Value == gradeResult.Value.Value && current.CapturedValue == gradeResult.Value.CapturedValue && !location.Enrollment.NotPresented)
            {
                unchanged++;
                continue;
            }

            var record = location.Offering.RecordGrade(student.Id, gradeResult.Value, gradedBy, clock);
            if (record.IsFailure)
            {
                errors.Add(new GradeMatrixEntryError(entry.StudentId, entry.SubjectId, "RECORD_FAILED", record.Error.Message));
                continue;
            }

            workset.MarkDirty(location.Offering);
            saved++;
            if (gradeResult.Value.IsAdjusted)
            {
                adjusted++;
            }
        }

        await workset.SaveAsync(ct);
        return Result.Success(new SaveGradeMatrixResponse(saved, adjusted, unchanged, errors));
    }
}
