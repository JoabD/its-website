using NSubstitute;
using Shekinah.Application.Catalog.GetCurriculum;
using Shekinah.Domain.Catalog;
using Shekinah.Domain.SharedKernel;
using Shouldly;
using Xunit;

namespace Shekinah.Application.UnitTests.Catalog;

/// <summary>RN-20 / ADR-041: the public catalog shows only the Quarterly plan (plus Diploma).</summary>
public class GetCurriculumQueryHandlerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static GetCurriculumQueryHandler HandlerWith(params Subject[] subjects)
    {
        var repository = Substitute.For<ISubjectRepository>();
        repository.GetCurriculumAsync(Arg.Any<CancellationToken>()).Returns(subjects);
        return new GetCurriculumQueryHandler(repository);
    }

    private static Subject Term(string id, string name, int term, StudyPlan plan) =>
        Subject.CreateQuarterly(id, $"{(plan == StudyPlan.Semester ? "S" : "C")}{term}-{id}", name,
            TermNumber.Create(term).Value, 1, plan: plan).Value;

    [Fact(DisplayName = "RN_20_Public_catalog_excludes_Semester_plan_subjects_so_names_are_not_duplicated")]
    public async Task RN_20_Public_catalog_excludes_Semester_plan()
    {
        var handler = HandlerWith(
            Term("q1", "Pentateuco", 1, StudyPlan.Quarterly),
            Term("s1", "Pentateuco", 1, StudyPlan.Semester),
            Subject.CreateDiploma("d1", "D-01", "Diplomado en Biblia", 1).Value);

        var result = await handler.HandleAsync(new GetCurriculumQuery(), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Select(s => s.Id).ShouldBe(["q1", "d1"], ignoreOrder: true);
        result.Value.ShouldAllBe(s => s.Plan == StudyPlan.Quarterly);
    }

    [Fact(DisplayName = "RN_20_Authenticated_subject_list_still_returns_both_plans")]
    public async Task RN_20_IncludeAllPlans_returns_both_plans()
    {
        var handler = HandlerWith(
            Term("q1", "Pentateuco", 1, StudyPlan.Quarterly),
            Term("s1", "Pentateuco", 1, StudyPlan.Semester));

        var result = await handler.HandleAsync(new GetCurriculumQuery(IncludeAllPlans: true), Ct);

        result.Value.Select(s => s.Id).ShouldBe(["q1", "s1"], ignoreOrder: true);
    }
}
