using FluentValidation;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Academics;
using Shekinah.Domain.Academics;
using Shekinah.Domain.Academics.ReportCards;
using Shekinah.Domain.Catalog;
using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Identity.ChangeStudentPlan;

/// <summary>Qué cambió al corregir el plan de un alumno (para mostrarlo/registrarlo tal cual).</summary>
public sealed record ChangeStudentPlanResponse(
    string StudentId, StudyPlan PreviousPlan, StudyPlan NewPlan, int CurrentTerm,
    int EnrollmentsRemoved, int GradedEnrollmentsKept, int EmptyOfferingsDeleted, int EnrollmentsCreated);

/// <summary>
/// RN-34 (ADR-024): corrige el plan (Cuatrimestral ⇄ Semestral) de un alumno dado de alta con el
/// plan equivocado, conservando su cuatrimestre/semestre en curso. Además: (1) lo retira de las
/// materias del plan anterior que aún no tienen calificación (las calificadas se conservan como
/// historial); (2) borra la oferta "pendiente" (sin profesor) que quede vacía por eso; (3) lo inscribe
/// en el currículo del plan nuevo para su término actual (RN-31). No procede si ya tiene boletas
/// congeladas ni si es egresado (ver <see cref="User.ChangeStudentPlan"/>).
/// </summary>
[RequireRole(UserRole.Administrator)]
public sealed record ChangeStudentPlanCommand(string StudentId, StudyPlan Plan) : ICommand<ChangeStudentPlanResponse>, ITransactionalCommand;

public sealed class ChangeStudentPlanCommandValidator : AbstractValidator<ChangeStudentPlanCommand>
{
    public ChangeStudentPlanCommandValidator()
    {
        RuleFor(x => x.StudentId).NotEmpty();
        RuleFor(x => x.Plan).IsInEnum();
    }
}

public sealed class ChangeStudentPlanCommandHandler(
    IUserRepository users, ITermReportCardRepository reportCards, ISubjectRepository subjects, ICourseOfferingRepository offerings,
    CurriculumEnrollmentService curriculum)
    : ICommandHandler<ChangeStudentPlanCommand, ChangeStudentPlanResponse>
{
    public async Task<Result<ChangeStudentPlanResponse>> HandleAsync(ChangeStudentPlanCommand command, CancellationToken ct)
    {
        var student = await users.GetByIdAsync(command.StudentId, ct);
        if (student is null || student.Role != UserRole.Student)
        {
            return Result.Failure<ChangeStudentPlanResponse>(Error.NotFound("User.NotFound", "Alumno no encontrado."));
        }

        var previousPlan = student.Academic?.Plan ?? StudyPlan.Quarterly;
        var cards = await reportCards.GetByStudentAsync(student.Id, ct);
        var changed = student.ChangeStudentPlan(command.Plan, hasFrozenReportCards: cards.Count > 0);
        if (changed.IsFailure)
        {
            return Result.Failure<ChangeStudentPlanResponse>(changed.Error);
        }

        await users.UpdateAsync(student, ct);

        // (1)+(2) Retiro de las materias del plan anterior que aún no tienen calificación.
        var oldPlanSubjectIds = (await subjects.GetByPlanAsync(previousPlan, ct)).Select(s => s.Id).ToHashSet();
        int removed = 0, kept = 0, deleted = 0;
        foreach (var offering in await offerings.GetByStudentAsync(student.Id, ct))
        {
            if (!oldPlanSubjectIds.Contains(offering.Subject.Id))
            {
                continue;
            }

            var result = offering.RemoveUngradedEnrollment(student.Id);
            if (result.IsFailure)
            {
                kept++;
                continue;
            }

            if (!result.Value)
            {
                continue;
            }

            removed++;
            if (offering.EnrollmentCount == 0 && offering.Teacher is null)
            {
                await offerings.DeleteAsync(offering.Id, ct);
                deleted++;
            }
            else
            {
                await offerings.UpdateAsync(offering, ct);
            }
        }

        // (3) RN-31: currículo del plan nuevo para su término actual.
        var enrolled = await curriculum.EnsureStudentAsync(student, ct);
        if (enrolled.IsFailure)
        {
            return Result.Failure<ChangeStudentPlanResponse>(enrolled.Error);
        }

        return Result.Success(new ChangeStudentPlanResponse(
            student.Id, previousPlan, command.Plan, student.Academic!.CurrentTerm.Value, removed, kept, deleted, enrolled.Value.EnrollmentsCreated));
    }
}
