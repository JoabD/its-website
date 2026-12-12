using Shekinah.Application.Abstractions;
using Shekinah.Domain.Catalog;
using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Catalog.GetCurriculum;

/// <summary>
/// RN-20: public catalog (institutional site), [anonymous]. ADR-041: by default it returns only the
/// subjects of the Quarterly (Cuatrimestral) plan, the only plan offered to new intake, plus Diploma
/// subjects (which always carry <see cref="StudyPlan.Quarterly"/>). Semester-plan subjects exist only for
/// students added manually mid-program, so they never appear publicly. <paramref name="IncludeAllPlans"/>
/// is set only by the authenticated <c>GET /catalog/subjects</c>, which keeps returning both plans.
/// </summary>
[AllowAnonymousUseCase]
public sealed record GetCurriculumQuery(bool IncludeAllPlans = false) : IQuery<IReadOnlyList<CurriculumSubject>>;

public sealed record CurriculumSubject(
    string Id, string Code, string Name, string ProgramType, int? TermNumber, int DisplayOrder, bool HasSyllabus,
    string? SyllabusPdfUrl, StudyPlan Plan);

public sealed class GetCurriculumQueryHandler(ISubjectRepository subjects)
    : IQueryHandler<GetCurriculumQuery, IReadOnlyList<CurriculumSubject>>
{
    public async Task<Result<IReadOnlyList<CurriculumSubject>>> HandleAsync(GetCurriculumQuery query, CancellationToken ct)
    {
        var all = await subjects.GetCurriculumAsync(ct);

        IReadOnlyList<CurriculumSubject> mapped = all
            .Where(s => query.IncludeAllPlans || IsPubliclyOffered(s))
            .OrderBy(s => s.ProgramType).ThenBy(s => s.TermNumber?.Value ?? 0).ThenBy(s => s.DisplayOrder)
            .Select(s => new CurriculumSubject(
                s.Id, s.Code, s.Name, s.ProgramType.ToString(), s.TermNumber?.Value, s.DisplayOrder,
                s.Syllabus.IsPublished, s.Syllabus.PdfUrl, s.Plan))
            .ToList();

        return Result.Success(mapped);
    }

    /// <summary>ADR-041: Diploma subjects, or subjects of the Quarterly (Cuatrimestral) plan.</summary>
    private static bool IsPubliclyOffered(Subject s) =>
        s.ProgramType == ProgramType.Diploma || s.Plan == StudyPlan.Quarterly;
}
