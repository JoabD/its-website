using Shekinah.Application.Abstractions;
using Shekinah.Application.Academics.Grading;
using Shekinah.Domain.Academics;
using Shekinah.Domain.Academics.Policies;
using Shekinah.Domain.Academics.ReportCards;
using Shekinah.Domain.Catalog;
using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Academics.Promotion;

public sealed record PromotionPreviewStudent(
    string StudentId, string FullName, string? Matricula, int EnrollmentNumber, string? RegionName,
    decimal? Average, IReadOnlyList<string> NotPresentedSubjects, bool WillGraduate);

public sealed record PromotionPreviewResponse(
    string PeriodName, string TermLabel, string NextTermLabel, int SubjectsCount,
    IReadOnlyList<PromotionPreviewStudent> Students, int TotalNotPresented, int StudentsInOtherPlan);

/// <summary>
/// "Promover", paso 1 (ADR-021): vista previa del grupo filtrado (o de todas las regiones si
/// <see cref="RegionId"/> es null) — alumnos, promedio resultante (RN-28) y qué materias se
/// registrarán como 7 "no presentó" (RN-27). No escribe nada.
/// </summary>
[RequireRole(UserRole.Administrator, UserRole.RegionalCoordinator)]
public sealed record PreviewPromotionQuery(Modality Modality, string? RegionId, int Term, StudyPlan Plan = StudyPlan.Quarterly) : IQuery<PromotionPreviewResponse>;

public sealed class PreviewPromotionQueryHandler(GradeGroupResolver resolver, ICourseOfferingRepository offerings)
    : IQueryHandler<PreviewPromotionQuery, PromotionPreviewResponse>
{
    public async Task<Result<PromotionPreviewResponse>> HandleAsync(PreviewPromotionQuery query, CancellationToken ct)
    {
        var groupResult = await resolver.ResolveAsync(query.Modality, query.RegionId, query.Plan, query.Term, requireRegion: false, ct);
        if (groupResult.IsFailure)
        {
            return Result.Failure<PromotionPreviewResponse>(groupResult.Error);
        }

        var group = groupResult.Value;
        var book = await GradeBook.LoadAsync(group, offerings, new OfferingWorkset(offerings), ct);

        var students = group.Students.Select(student =>
        {
            var grades = new List<decimal>();
            var notPresented = new List<string>();
            foreach (var subject in group.Subjects)
            {
                var grade = book.Find(student.Id, subject.Id)?.Enrollment.Grade;
                if (grade is null)
                {
                    notPresented.Add(subject.Name);
                    grades.Add(Grade.Floor);
                }
                else
                {
                    grades.Add(grade.Value);
                }
            }

            return new PromotionPreviewStudent(
                student.Id, student.Profile.FullName.FullName, student.Matricula, student.EnrollmentNumber.Value, student.Region?.Name,
                GradeAveragePolicy.Average(grades), notPresented, group.Term == 6);
        }).ToList();

        var next = group.Term == 6 ? "Egresado" : AcademicLabels.Term(group.Plan, group.Term + 1);
        return Result.Success(new PromotionPreviewResponse(
            group.Period.Name, group.TermLabel, next, group.Subjects.Count, students,
            students.Sum(s => s.NotPresentedSubjects.Count), group.StudentsInOtherPlan));
    }
}

public sealed record PromoteGroupResponse(
    int Promoted, int Graduated, int ReportCardsCreated, int NotPresentedMarked, int EnrollmentsCreated);

/// <summary>
/// "Promover", paso 2 (ADR-021) — la ÚNICA vía para subir de cuatrimestre/semestre (RN-32). Para
/// cada alumno activo del grupo: (1) toda materia del término sin calificación se registra como 7
/// + "no presentó" (RN-27); (2) se congela su <see cref="TermReportCard"/> (RN-29); (3) se promueve
/// (6 ⇒ Egresado); (4) se inscribe en las materias del término siguiente (RN-31).
///
/// Reanudable: si se corta a la mitad, volver a ejecutarlo solo toma a quien sigue en el término (los
/// ya promovidos ya no pertenecen al grupo) y reutiliza una boleta ya congelada en vez de duplicarla.
/// </summary>
[RequireRole(UserRole.Administrator, UserRole.RegionalCoordinator)]
public sealed record PromoteGroupCommand(Modality Modality, string? RegionId, int Term, StudyPlan Plan = StudyPlan.Quarterly)
    : ICommand<PromoteGroupResponse>, ITransactionalCommand;

public sealed class PromoteGroupCommandHandler(
    GradeGroupResolver resolver, ICourseOfferingRepository offerings, ITermReportCardRepository reportCards,
    IUserRepository users, CurriculumEnrollmentService curriculum, ICurrentUser currentUser, IClock clock)
    : ICommandHandler<PromoteGroupCommand, PromoteGroupResponse>
{
    public async Task<Result<PromoteGroupResponse>> HandleAsync(PromoteGroupCommand command, CancellationToken ct)
    {
        var groupResult = await resolver.ResolveAsync(command.Modality, command.RegionId, command.Plan, command.Term, requireRegion: false, ct);
        if (groupResult.IsFailure)
        {
            return Result.Failure<PromoteGroupResponse>(groupResult.Error);
        }

        var group = groupResult.Value;
        if (group.Students.Count == 0)
        {
            return Result.Success(new PromoteGroupResponse(0, 0, 0, 0, 0));
        }

        if (group.Subjects.Count == 0)
        {
            return Result.Failure<PromoteGroupResponse>(Error.Validation(
                "Promotion.NoSubjects", "Este cuatrimestre/semestre no tiene materias activas: no hay boleta que emitir."));
        }

        var by = currentUser.UserId ?? "system";
        var workset = new OfferingWorkset(offerings);
        var book = await GradeBook.LoadAsync(group, offerings, workset, ct);
        int promoted = 0, graduated = 0, cards = 0, notPresented = 0, enrollments = 0;
        var promotedStudents = new List<User>();

        foreach (var student in group.Students)
        {
            // (1) RN-27: toda materia sin calificación ⇒ 7 + "no presentó".
            var lines = new List<ReportCardLine>();
            foreach (var subject in group.Subjects)
            {
                var location = book.Find(student.Id, subject.Id);
                if (location is null)
                {
                    var ensured = await curriculum.EnsureEnrollmentAsync(student, subject, group.Period, workset, ct);
                    if (ensured.IsFailure)
                    {
                        return Result.Failure<PromoteGroupResponse>(ensured.Error);
                    }

                    location = new GradeEntryLocation(ensured.Value.Offering, ensured.Value.Offering.Enrollments.First(e => e.StudentId == student.Id));
                    book.Set(student.Id, subject.Id, location);
                }

                if (location.Enrollment.Grade is null)
                {
                    var marked = location.Offering.MarkNotPresented(student.Id, by, clock);
                    if (marked.IsFailure)
                    {
                        return Result.Failure<PromoteGroupResponse>(marked.Error);
                    }

                    workset.MarkDirty(location.Offering);
                    notPresented++;
                }

                lines.Add(new ReportCardLine(subject.Id, subject.Name, subject.DisplayOrder, location.Enrollment.Grade!.Value, location.Enrollment.NotPresented, location.Enrollment.Grade!.CapturedValue));
            }

            // (2) RN-29: boleta congelada (se reutiliza si ya existía por una ejecución interrumpida).
            var existing = await reportCards.GetByStudentAndTermAsync(student.Id, group.Term, ct);
            if (existing is null)
            {
                var card = TermReportCard.Freeze(
                    EntityId.NewId(), DocumentFolio.New(DocumentType.ReportCard, clock.UtcNow), Snapshot(student, group.Plan),
                    group.Period.Id, group.Period.Name, group.Term, lines, by, clock);
                if (card.IsFailure)
                {
                    return Result.Failure<PromoteGroupResponse>(card.Error);
                }

                await reportCards.AddAsync(card.Value, ct);
                cards++;
            }

            // (3) RN-32: promoción (6 ⇒ Egresado).
            var promotion = student.PromoteTerm(clock);
            if (promotion.IsFailure)
            {
                return Result.Failure<PromoteGroupResponse>(promotion.Error);
            }

            await users.UpdateAsync(student, ct);
            promoted++;
            if (student.Academic!.IsGraduated)
            {
                graduated++;
            }
            else
            {
                promotedStudents.Add(student);
            }
        }

        // Las calificaciones "no presentó" se guardan antes de inscribir en el término siguiente.
        await workset.SaveAsync(ct);

        // (4) RN-31: inscripción al término siguiente.
        foreach (var student in promotedStudents)
        {
            var enrolled = await curriculum.EnsureStudentAsync(student, group.Period, workset, ct);
            if (enrolled.IsFailure)
            {
                return Result.Failure<PromoteGroupResponse>(enrolled.Error);
            }

            enrollments += enrolled.Value;
        }

        await workset.SaveAsync(ct);
        return Result.Success(new PromoteGroupResponse(promoted, graduated, cards, notPresented, enrollments));
    }

    internal static ReportCardStudentSnapshot Snapshot(User student, StudyPlan plan) => new(
        student.Id, student.EnrollmentNumber.Value, student.Matricula, student.Profile.FullName.FullName,
        student.Modality, student.Region?.Id, student.Region?.Name, plan);
}
