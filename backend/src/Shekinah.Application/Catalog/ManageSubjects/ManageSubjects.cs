using FluentValidation;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Academics;
using Shekinah.Domain.Academics;
using Shekinah.Domain.Catalog;
using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Catalog.ManageSubjects;

/// <summary>
/// "Catálogo de materias" (2026-10, pedido explícito del cliente: "el admin debe también poder
/// agregar una materia nueva al plan que sea y del número de cuatrimestre o semestre que sea").
/// Ignora <paramref name="Plan"/> cuando <see cref="ProgramType"/> es Diploma (los diplomados
/// siempre son Cuatrimestral, ver <see cref="Subject.CreateDiploma"/>). Desde ADR-021 (RN-31), al
/// crear una materia cuatrimestral/semestral se inscribe en ella a los alumnos activos de ese plan +
/// término en el periodo activo.
/// </summary>
[RequireRole(UserRole.Administrator)]
public sealed record CreateSubjectCommand(string Code, string Name, ProgramType ProgramType, int? TermNumber, int DisplayOrder, StudyPlan Plan = StudyPlan.Quarterly)
    : ICommand<string>, ITransactionalCommand;

public sealed class CreateSubjectCommandHandler(ISubjectRepository subjects, CurriculumEnrollmentService curriculum) : ICommandHandler<CreateSubjectCommand, string>
{
    public async Task<Result<string>> HandleAsync(CreateSubjectCommand command, CancellationToken ct)
    {
        if (await subjects.GetByCodeAsync(command.Code.Trim(), ct) is not null)
        {
            return Result.Failure<string>(Error.Conflict("Subject.DuplicatedCode", "Ya existe una materia con esa clave."));
        }

        Result<Subject> result;

        if (command.ProgramType == ProgramType.Diploma)
        {
            result = Subject.CreateDiploma(EntityId.NewId(), command.Code, command.Name, command.DisplayOrder);
        }
        else
        {
            var termResult = TermNumber.Create(command.TermNumber ?? 0);
            if (termResult.IsFailure) return Result.Failure<string>(termResult.Error);
            result = Subject.CreateQuarterly(EntityId.NewId(), command.Code, command.Name, termResult.Value, command.DisplayOrder, plan: command.Plan);
        }

        if (result.IsFailure) return Result.Failure<string>(result.Error);

        await subjects.AddAsync(result.Value, ct);

        var enrolled = await curriculum.EnsureSubjectAsync(result.Value, ct);
        if (enrolled.IsFailure) return Result.Failure<string>(enrolled.Error);

        return Result.Success(result.Value.Id);
    }
}

public sealed record SubjectAdminItem(
    string Id, string Code, string Name, string ProgramType, StudyPlan Plan, int? TermNumber, int DisplayOrder,
    bool IsActive, bool HasSyllabus, string? SyllabusPdfUrl);

/// <summary>Módulo "Materias" (ADR-021): todas las materias, activas e inactivas, para administrarlas.</summary>
[RequireRole(UserRole.Administrator)]
public sealed record GetSubjectsAdminQuery : IQuery<IReadOnlyList<SubjectAdminItem>>;

public sealed class GetSubjectsAdminQueryHandler(ISubjectRepository subjects) : IQueryHandler<GetSubjectsAdminQuery, IReadOnlyList<SubjectAdminItem>>
{
    public async Task<Result<IReadOnlyList<SubjectAdminItem>>> HandleAsync(GetSubjectsAdminQuery query, CancellationToken ct)
    {
        var all = await subjects.GetAllAsync(ct);
        IReadOnlyList<SubjectAdminItem> items = all
            .OrderBy(s => s.ProgramType).ThenBy(s => s.Plan).ThenBy(s => s.TermNumber?.Value ?? 0).ThenBy(s => s.DisplayOrder).ThenBy(s => s.Name, StringComparer.CurrentCulture)
            .Select(s => new SubjectAdminItem(
                s.Id, s.Code, s.Name, s.ProgramType.ToString(), s.Plan, s.TermNumber?.Value, s.DisplayOrder, s.IsActive,
                s.Syllabus.IsPublished, s.Syllabus.PdfUrl))
            .ToList();
        return Result.Success(items);
    }
}

/// <summary>Módulo "Materias": editar nombre, clave, cuatrimestre/semestre y orden.</summary>
[RequireRole(UserRole.Administrator)]
public sealed record UpdateSubjectCommand(string SubjectId, string Code, string Name, int? TermNumber, int DisplayOrder)
    : ICommand<Abstractions.Unit>, ITransactionalCommand;

public sealed class UpdateSubjectCommandValidator : AbstractValidator<UpdateSubjectCommand>
{
    public UpdateSubjectCommandValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(30);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.DisplayOrder).GreaterThanOrEqualTo(0);
    }
}

public sealed class UpdateSubjectCommandHandler(ISubjectRepository subjects, CurriculumEnrollmentService curriculum)
    : ICommandHandler<UpdateSubjectCommand, Abstractions.Unit>
{
    public async Task<Result<Abstractions.Unit>> HandleAsync(UpdateSubjectCommand command, CancellationToken ct)
    {
        var subject = await subjects.GetByIdAsync(command.SubjectId, ct);
        if (subject is null) return Result.Failure<Abstractions.Unit>(Error.NotFound("Subject.NotFound", "Materia no encontrada."));

        var sameCode = await subjects.GetByCodeAsync(command.Code.Trim(), ct);
        if (sameCode is not null && sameCode.Id != subject.Id)
        {
            return Result.Failure<Abstractions.Unit>(Error.Conflict("Subject.DuplicatedCode", "Ya existe otra materia con esa clave."));
        }

        TermNumber? term = null;
        if (command.TermNumber is not null)
        {
            var termResult = TermNumber.Create(command.TermNumber.Value);
            if (termResult.IsFailure) return Result.Failure<Abstractions.Unit>(termResult.Error);
            term = termResult.Value;
        }

        var termChanged = subject.TermNumber?.Value != term?.Value;
        var update = subject.Update(command.Code, command.Name, term, command.DisplayOrder);
        if (update.IsFailure) return Result.Failure<Abstractions.Unit>(update.Error);

        await subjects.UpdateAsync(subject, ct);

        // Si cambió de término, los alumnos de ese término deben quedar inscritos (RN-31). Las
        // inscripciones del término anterior se conservan: pueden tener calificaciones.
        if (termChanged)
        {
            var enrolled = await curriculum.EnsureSubjectAsync(subject, ct);
            if (enrolled.IsFailure) return Result.Failure<Abstractions.Unit>(enrolled.Error);
        }

        return Result.Success(Abstractions.Unit.Value);
    }
}

public sealed record SubjectOrderItem(string SubjectId, int DisplayOrder);

/// <summary>Módulo "Materias": reordenar (flechas ↑/↓) las materias de un plan + término de un jalón.</summary>
[RequireRole(UserRole.Administrator)]
public sealed record ReorderSubjectsCommand(IReadOnlyList<SubjectOrderItem> Items) : ICommand<Abstractions.Unit>, ITransactionalCommand;

public sealed class ReorderSubjectsCommandHandler(ISubjectRepository subjects) : ICommandHandler<ReorderSubjectsCommand, Abstractions.Unit>
{
    public async Task<Result<Abstractions.Unit>> HandleAsync(ReorderSubjectsCommand command, CancellationToken ct)
    {
        foreach (var item in command.Items)
        {
            var subject = await subjects.GetByIdAsync(item.SubjectId, ct);
            if (subject is null) return Result.Failure<Abstractions.Unit>(Error.NotFound("Subject.NotFound", "Materia no encontrada."));

            subject.ChangeDisplayOrder(item.DisplayOrder);
            await subjects.UpdateAsync(subject, ct);
        }

        return Result.Success(Abstractions.Unit.Value);
    }
}

/// <summary>
/// Módulo "Materias": activar/desactivar. Una materia desactivada deja de inscribirse y de aparecer
/// en la matriz y la promoción, pero su historial y sus boletas quedan intactos. Reactivarla vuelve
/// a inscribir a los alumnos de su término (RN-31).
/// </summary>
[RequireRole(UserRole.Administrator)]
public sealed record SetSubjectActiveCommand(string SubjectId, bool IsActive) : ICommand<Abstractions.Unit>, ITransactionalCommand;

public sealed class SetSubjectActiveCommandHandler(ISubjectRepository subjects, CurriculumEnrollmentService curriculum)
    : ICommandHandler<SetSubjectActiveCommand, Abstractions.Unit>
{
    public async Task<Result<Abstractions.Unit>> HandleAsync(SetSubjectActiveCommand command, CancellationToken ct)
    {
        var subject = await subjects.GetByIdAsync(command.SubjectId, ct);
        if (subject is null) return Result.Failure<Abstractions.Unit>(Error.NotFound("Subject.NotFound", "Materia no encontrada."));

        if (command.IsActive) subject.Activate(); else subject.Deactivate();
        await subjects.UpdateAsync(subject, ct);

        if (command.IsActive)
        {
            var enrolled = await curriculum.EnsureSubjectAsync(subject, ct);
            if (enrolled.IsFailure) return Result.Failure<Abstractions.Unit>(enrolled.Error);
        }

        return Result.Success(Abstractions.Unit.Value);
    }
}

[RequireRole(UserRole.Administrator)]
public sealed record PublishSyllabusCommand(string SubjectId, string PdfUrl) : ICommand<Abstractions.Unit>;

public sealed class PublishSyllabusCommandHandler(ISubjectRepository subjects, IClock clock) : ICommandHandler<PublishSyllabusCommand, Abstractions.Unit>
{
    public async Task<Result<Abstractions.Unit>> HandleAsync(PublishSyllabusCommand command, CancellationToken ct)
    {
        var subject = await subjects.GetByIdAsync(command.SubjectId, ct);
        if (subject is null) return Result.Failure<Abstractions.Unit>(Error.NotFound("Subject.NotFound", "Materia no encontrada."));

        subject.PublishSyllabus(command.PdfUrl, clock);
        await subjects.UpdateAsync(subject, ct);
        return Result.Success(Abstractions.Unit.Value);
    }
}

/// <summary>Baja física de una materia: solo si NUNCA se calificó (ADR-021). Si tiene
/// calificaciones, falla con <c>Subject.HasGrades</c> — se debe desactivar en su lugar.</summary>
[RequireRole(UserRole.Administrator)]
public sealed record DeleteSubjectCommand(string SubjectId) : ICommand<Abstractions.Unit>;

public sealed class DeleteSubjectCommandHandler(ISubjectRepository subjects, ICourseOfferingRepository offerings)
    : ICommandHandler<DeleteSubjectCommand, Abstractions.Unit>
{
    public async Task<Result<Abstractions.Unit>> HandleAsync(DeleteSubjectCommand command, CancellationToken ct)
    {
        if (await offerings.AnyGradeForSubjectAsync(command.SubjectId, ct))
        {
            return Result.Failure<Abstractions.Unit>(Error.Conflict(
                "Subject.HasGrades", "Esta materia ya tiene calificaciones registradas: no se puede eliminar, desactívala en su lugar."));
        }

        await subjects.DeleteAsync(command.SubjectId, ct);
        return Result.Success(Abstractions.Unit.Value);
    }
}

/// <summary>"Sincronizar materias" (RN-31): inscribe a TODOS los alumnos activos en las materias de su término actual.</summary>
[RequireRole(UserRole.Administrator)]
public sealed record SyncStudentSubjectsCommand : ICommand<CurriculumSyncResult>, ITransactionalCommand;

public sealed class SyncStudentSubjectsCommandHandler(CurriculumEnrollmentService curriculum) : ICommandHandler<SyncStudentSubjectsCommand, CurriculumSyncResult>
{
    public Task<Result<CurriculumSyncResult>> HandleAsync(SyncStudentSubjectsCommand command, CancellationToken ct) => curriculum.SyncAllAsync(ct);
}
