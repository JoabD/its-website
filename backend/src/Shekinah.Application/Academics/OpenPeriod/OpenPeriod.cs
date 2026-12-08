using FluentValidation;
using Shekinah.Application.Abstractions;
using Shekinah.Domain.Academics;
using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Academics.OpenPeriod;

/// <summary>
/// RN-13/RN-14, en una sola transacción: (a) cierra el periodo activo y (b) crea y activa el nuevo.
/// RN-32 (ADR-021): abrir un periodo YA NO promueve a nadie — "Promover" (PromoteGroupCommand) es la
/// única vía para subir de cuatrimestre/semestre. Al abrir el periodo, los alumnos activos quedan
/// inscritos en las materias de su término actual en el periodo nuevo (RN-31).
/// </summary>
[RequireRole(UserRole.Administrator)]
public sealed record OpenPeriodCommand(string Code, string Name, DateTime StartsOnUtc, DateTime EndsOnUtc) : ICommand<string>, ITransactionalCommand;

public sealed class OpenPeriodCommandValidator : AbstractValidator<OpenPeriodCommand>
{
    public OpenPeriodCommandValidator()
    {
        RuleFor(x => x.Code).NotEmpty();
        RuleFor(x => x.Name).NotEmpty();
        RuleFor(x => x.EndsOnUtc).GreaterThanOrEqualTo(x => x.StartsOnUtc);
    }
}

public sealed class OpenPeriodCommandHandler(
    IAcademicPeriodRepository periods, CurriculumEnrollmentService curriculum, ICurrentUser currentUser, IClock clock)
    : ICommandHandler<OpenPeriodCommand, string>
{
    public async Task<Result<string>> HandleAsync(OpenPeriodCommand command, CancellationToken ct)
    {
        var codeResult = PeriodCode.Create(command.Code);
        if (codeResult.IsFailure) return Result.Failure<string>(codeResult.Error);

        var dateRangeResult = DateRange.Create(command.StartsOnUtc, command.EndsOnUtc);
        if (dateRangeResult.IsFailure) return Result.Failure<string>(dateRangeResult.Error);

        // (a) Cierre del periodo activo (sin promover a nadie — RN-32).
        var currentActive = await periods.GetActiveAsync(ct);
        if (currentActive is not null)
        {
            var closeResult = currentActive.Close(currentUser.UserId ?? "system", clock);
            if (closeResult.IsFailure) return Result.Failure<string>(closeResult.Error);
            await periods.UpdateAsync(currentActive, ct);
        }

        // (b) Alta y activación del nuevo periodo.
        var newPeriod = AcademicPeriod.Open(EntityId.NewId(), codeResult.Value, command.Name, dateRangeResult.Value, currentUser.UserId ?? "system", clock);
        if (newPeriod.IsFailure) return Result.Failure<string>(newPeriod.Error);

        await periods.AddAsync(newPeriod.Value, ct);

        // RN-31: inscripción al currículo en el periodo nuevo.
        var synced = await curriculum.SyncAllAsync(ct);
        if (synced.IsFailure) return Result.Failure<string>(synced.Error);

        return Result.Success(newPeriod.Value.Id);
    }
}
