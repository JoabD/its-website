using NSubstitute;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Academics.Grading;
using Shekinah.Application.Behaviors;
using Shekinah.Application.Identity.CreateUser;
using Shekinah.Application.Identity.GetUsers;
using Shekinah.Application.Identity.SetStudentStatus;
using Shekinah.Application.UnitTests.Academics;
using Shekinah.Domain.Catalog;
using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;
using Shouldly;
using Xunit;
using RegionScopeRules = Shekinah.Application.Abstractions.RegionScope;

namespace Shekinah.Application.UnitTests.Identity;

/// <summary>ADR-038: a regional administrator ("Administrador regional") only sees and changes
/// data of their own region; a global administrator is not restricted.</summary>
public sealed class RegionalAdministratorScopeTests
{
    private static IRegionScopeResolver ScopeOf(string? regionId)
    {
        var scope = Substitute.For<IRegionScopeResolver>();
        scope.ResolveMandatoryRegionId().Returns(regionId);
        return scope;
    }

    [Fact]
    public void Global_admin_gets_the_requested_region_and_regional_admin_is_pinned_to_theirs()
    {
        ScopeOf(null).Restrict("r2").Value.ShouldBe("r2");
        ScopeOf("r1").Restrict(null).Value.ShouldBe("r1");
        ScopeOf("r1").Restrict("r1").Value.ShouldBe("r1");

        var other = ScopeOf("r1").Restrict("r2");
        other.IsFailure.ShouldBeTrue();
        other.Error.ShouldBe(RegionScopeRules.OutOfScope);
    }

    [Fact]
    public async Task Regional_admin_cannot_open_the_grade_group_of_another_region()
    {
        var fx = new AcademicTestFixture();
        var otherRegion = Region.Create("r2", 2, "Jonacatepec", [Modality.Onsite]).Value;
        fx.Regions.GetByIdAsync("r2", Arg.Any<CancellationToken>()).Returns(otherRegion);
        fx.AddSubject("s1", "Materia 1", 1, 1);
        fx.AddStudent("st1", 1, "Ana Pérez", 1, modality: Modality.Onsite);

        var resolver = new GradeGroupResolver(fx.Users, fx.SubjectRepository, fx.Regions, fx.Periods, ScopeOf("r2"));

        var foreign = await resolver.ResolveAsync(Modality.Onsite, "r1", StudyPlan.Quarterly, 1, requireRegion: true, CancellationToken.None);
        foreign.IsFailure.ShouldBeTrue();
        foreign.Error.Type.ShouldBe(ErrorType.Forbidden);

        // No region requested → the regional admin's own region, so r1's student is not listed.
        var own = await resolver.ResolveAsync(Modality.Onsite, null, StudyPlan.Quarterly, 1, requireRegion: true, CancellationToken.None);
        own.IsSuccess.ShouldBeTrue();
        own.Value.Region!.Id.ShouldBe("r2");
        own.Value.Students.ShouldBeEmpty();
    }

    [Fact]
    public async Task Regional_admin_cannot_deactivate_a_student_of_another_region()
    {
        var fx = new AcademicTestFixture();
        var student = fx.AddStudent("st1", 1, "Ana Pérez", 1);

        var foreign = await new SetStudentStatusCommandHandler(fx.Users, ScopeOf("r2"))
            .HandleAsync(new SetStudentStatusCommand(student.Id, false), CancellationToken.None);
        foreign.IsFailure.ShouldBeTrue();
        foreign.Error.ShouldBe(RegionScopeRules.OutOfScope);

        var own = await new SetStudentStatusCommandHandler(fx.Users, ScopeOf("r1"))
            .HandleAsync(new SetStudentStatusCommand(student.Id, false), CancellationToken.None);
        own.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Regional_admin_token_without_region_is_rejected_instead_of_seeing_everything()
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.Role.Returns(UserRole.RegionalCoordinator);
        currentUser.RegionId.Returns((string?)null);
        currentUser.ExtraRoles.Returns([]);
        var portal = Substitute.For<IStudentPortalSettings>();

        var behavior = new AuthorizationBehavior<GetUsersQuery, PagedResult<UserListItem>>(currentUser, portal);
        var reachedHandler = false;
        var result = await behavior.HandleAsync(
            new GetUsersQuery(UserRole.Student, null, null, 1, 10),
            () =>
            {
                reachedHandler = true;
                return Task.FromResult(Result.Success(new PagedResult<UserListItem>([], 1, 10, 0)));
            },
            CancellationToken.None);

        result.IsFailure.ShouldBeTrue();
        result.Error.Type.ShouldBe(ErrorType.Forbidden);
        reachedHandler.ShouldBeFalse();
    }

    [Theory]
    [InlineData(UserRole.Administrator, true)]
    [InlineData(UserRole.RegionalCoordinator, true)]
    [InlineData(UserRole.Teacher, false)]
    [InlineData(UserRole.RegionalSecretary, false)]
    public void Usuarios_only_assigns_global_or_regional_administrators(UserRole role, bool valid)
    {
        var command = new CreateUserCommand(role, "Juan López", "juan@example.com", null, null, "r1", null, ["r1"]);
        new CreateUserCommandValidator().Validate(command).IsValid.ShouldBe(valid);
    }
}
