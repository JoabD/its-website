using FluentValidation;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Academics;
using Shekinah.Application.Academics.Promotion;
using Shekinah.Domain.Academics.Policies;
using Shekinah.Domain.Academics.ReportCards;
using Shekinah.Domain.Catalog;
using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Documents;

public sealed record HistoricalCaptureSubject(string Id, string Name, int DisplayOrder);

public sealed record HistoricalCaptureTerm(int Term, string TermLabel, IReadOnlyList<HistoricalCaptureSubject> Subjects);

/// <summary>Qué términos se pueden capturar para el alumno (los anteriores al actual sin boleta) y con qué materias.</summary>
public sealed record HistoricalCaptureOptionsResponse(
    string StudentId, string FullName, StudyPlan Plan, string CurrentTermLabel, IReadOnlyList<HistoricalCaptureTerm> Terms);

/// <summary>
/// "Captura histórica" (RN-33, ADR-024), paso 1: términos que el administrador puede capturar para
/// este alumno — anteriores a su término actual (o 1..6 si es egresado), sin boleta congelada y con
/// materias en su plan — y el currículo de cada uno, para armar el formulario.
/// </summary>
[RequireRole(UserRole.Administrator)]
public sealed record GetHistoricalCaptureOptionsQuery(string StudentId) : IQuery<HistoricalCaptureOptionsResponse>;

public sealed class GetHistoricalCaptureOptionsQueryHandler(
    IUserRepository users, ITermReportCardRepository reportCards, ISubjectRepository subjects)
    : IQueryHandler<GetHistoricalCaptureOptionsQuery, HistoricalCaptureOptionsResponse>
{
    public async Task<Result<HistoricalCaptureOptionsResponse>> HandleAsync(GetHistoricalCaptureOptionsQuery query, CancellationToken ct)
    {
        var student = await users.GetByIdAsync(query.StudentId, ct);
        if (student is null || student.Role != UserRole.Student || student.Academic is null)
        {
            return Result.Failure<HistoricalCaptureOptionsResponse>(Error.NotFound("Kardex.StudentNotFound", "Alumno no encontrado."));
        }

        var academic = student.Academic;
        var frozen = (await reportCards.GetByStudentAsync(student.Id, ct)).Select(c => c.Term).ToHashSet();
        var lastTerm = academic.IsGraduated ? OfficialKardexPolicy.TermsPerPlan : academic.CurrentTerm.Value - 1;
        var curriculum = await subjects.GetByPlanAsync(academic.Plan, ct);

        var terms = Enumerable.Range(1, Math.Max(0, lastTerm))
            .Where(term => !frozen.Contains(term))
            .Select(term => new HistoricalCaptureTerm(
                term, AcademicLabels.Term(academic.Plan, term),
                HistoricalCurriculum.For(curriculum, academic.Plan, term)
                    .Select(s => new HistoricalCaptureSubject(s.Id, s.Name, s.DisplayOrder)).ToList()))
            .Where(t => t.Subjects.Count > 0)
            .ToList();

        var currentLabel = academic.IsGraduated ? "Egresado" : AcademicLabels.Term(academic.Plan, academic.CurrentTerm.Value);
        return Result.Success(new HistoricalCaptureOptionsResponse(
            student.Id, student.Profile.FullName.FullName, academic.Plan, currentLabel, terms));
    }
}

/// <summary>Una materia capturada. <see cref="Grade"/> null = vacía ⇒ 7 + "no presentó".</summary>
public sealed record HistoricalGradeInput(string SubjectId, decimal? Grade);

public sealed record CaptureHistoricalTermResponse(
    string ReportCardId, string Folio, int Term, string TermLabel, string PeriodName, decimal Average, int NotPresentedCount, int AdjustedCount);

/// <summary>
/// "Captura histórica" (RN-33, ADR-024), paso 2: congela la boleta de un término cursado antes de
/// que existiera el sistema. Mismas reglas de calificación que la matriz: decimales, piso de 7
/// conservando lo tecleado (RN-25), vacío ⇒ 7 + "no presentó" (RN-27); promedio truncado (RN-28).
/// La boleta queda marcada como histórica, con folio y QR, y cuenta para el Kardex oficial (RN-30).
/// NO toca el término actual del alumno ni sus inscripciones vigentes. Si ese término ya tiene
/// boleta, se rechaza: para cambiarla se usa la corrección (RN-29).
/// </summary>
[RequireRole(UserRole.Administrator)]
public sealed record CaptureHistoricalTermCommand(string StudentId, int Term, string PeriodLabel, IReadOnlyList<HistoricalGradeInput> Grades)
    : ICommand<CaptureHistoricalTermResponse>, ITransactionalCommand;

public sealed class CaptureHistoricalTermCommandValidator : AbstractValidator<CaptureHistoricalTermCommand>
{
    public CaptureHistoricalTermCommandValidator()
    {
        RuleFor(x => x.StudentId).NotEmpty();
        RuleFor(x => x.Term).InclusiveBetween(1, OfficialKardexPolicy.TermsPerPlan);
        RuleFor(x => x.PeriodLabel).NotEmpty().WithMessage("Indica el periodo en que se cursó.")
            .MaximumLength(TermReportCard.HistoricalPeriodLabelMaxLength);
        RuleFor(x => x.Grades).NotNull();
        RuleForEach(x => x.Grades).ChildRules(g =>
        {
            g.RuleFor(x => x.SubjectId).NotEmpty();
            g.RuleFor(x => x.Grade).InclusiveBetween(0m, Grade.Max).When(x => x.Grade is not null)
                .WithMessage("La calificación debe estar entre 0 y 10.");
        });
    }
}

public sealed class CaptureHistoricalTermCommandHandler(
    IUserRepository users, ITermReportCardRepository reportCards, ISubjectRepository subjects, ICurrentUser currentUser, IClock clock)
    : ICommandHandler<CaptureHistoricalTermCommand, CaptureHistoricalTermResponse>
{
    public async Task<Result<CaptureHistoricalTermResponse>> HandleAsync(CaptureHistoricalTermCommand command, CancellationToken ct)
    {
        var student = await users.GetByIdAsync(command.StudentId, ct);
        if (student is null || student.Role != UserRole.Student)
        {
            return Result.Failure<CaptureHistoricalTermResponse>(Error.NotFound("Kardex.StudentNotFound", "Alumno no encontrado."));
        }

        var plan = student.Academic?.Plan ?? StudyPlan.Quarterly;
        var curriculum = command.Term is >= 1 and <= OfficialKardexPolicy.TermsPerPlan
            ? HistoricalCurriculum.For(await subjects.GetByPlanAsync(plan, ct), plan, command.Term)
            : [];
        var existing = await reportCards.GetByStudentAndTermAsync(student.Id, command.Term, ct);
        var grades = command.Grades ?? [];

        var allowed = HistoricalCapturePolicy.Check(
            student.Academic, command.Term, existing is not null,
            curriculum.Select(s => s.Id).ToList(), grades.Select(g => g.SubjectId).ToList());
        if (allowed.IsFailure)
        {
            return Result.Failure<CaptureHistoricalTermResponse>(allowed.Error);
        }

        var bySubject = grades.ToDictionary(g => g.SubjectId, g => g.Grade);
        var lines = new List<ReportCardLine>();
        foreach (var subject in curriculum)
        {
            var captured = bySubject.GetValueOrDefault(subject.Id);
            if (captured is null)
            {
                lines.Add(new ReportCardLine(subject.Id, subject.Name, subject.DisplayOrder, Grade.Floor, NotPresented: true, CapturedValue: Grade.Floor));
                continue;
            }

            var grade = Grade.Create(captured.Value);
            if (grade.IsFailure)
            {
                return Result.Failure<CaptureHistoricalTermResponse>(grade.Error);
            }

            lines.Add(new ReportCardLine(subject.Id, subject.Name, subject.DisplayOrder, grade.Value.Value, NotPresented: false, grade.Value.CapturedValue));
        }

        var card = TermReportCard.CaptureHistorical(
            EntityId.NewId(), DocumentFolio.New(DocumentType.ReportCard, clock.UtcNow),
            PromoteGroupCommandHandler.Snapshot(student, plan), command.PeriodLabel, command.Term, lines,
            currentUser.UserId ?? "system", clock);
        if (card.IsFailure)
        {
            return Result.Failure<CaptureHistoricalTermResponse>(card.Error);
        }

        await reportCards.AddAsync(card.Value, ct);
        var c = card.Value;
        return Result.Success(new CaptureHistoricalTermResponse(
            c.Id, c.Folio, c.Term, AcademicLabels.Term(plan, c.Term), c.PeriodName, c.Average,
            c.Lines.Count(l => l.NotPresented), c.Lines.Count(l => l.IsAdjusted)));
    }
}

/// <summary>Currículo de un término del plan: las mismas materias que usa la matriz (activas, no diplomados).</summary>
internal static class HistoricalCurriculum
{
    public static IReadOnlyList<Subject> For(IEnumerable<Subject> planSubjects, StudyPlan plan, int term) => planSubjects
        .Where(s => s.IsActive && s.ProgramType == ProgramType.Quarterly && s.Plan == plan && s.TermNumber?.Value == term)
        .OrderBy(s => s.DisplayOrder)
        .ThenBy(s => s.Name, StringComparer.CurrentCulture)
        .ToList();
}
