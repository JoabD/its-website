using NSubstitute;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Admissions.ApproveApplication;
using Shekinah.Application.Admissions.SubmitApplication;
using Shekinah.Application.Behaviors;
using Shekinah.Application.Identity.ChangePassword;
using Shekinah.Application.Identity.CreateUser;
using Shekinah.Application.Identity.GetCurrentUser;
using Shekinah.Application.Identity.GetUsers;
using Shekinah.Application.Identity.RefreshToken;
using Shekinah.Application.UnitTests.Academics;
using Shekinah.Domain.Admissions;
using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;
using Shouldly;
using Xunit;

namespace Shekinah.Application.UnitTests.Identity;

/// <summary>ADR-040: staff accounts need an email, the temporary password is enforced by the API,
/// and repeated admission submissions/approvals are answered with 409 instead of duplicating data.</summary>
public sealed class IdempotencyAndTemporaryPasswordTests
{
    private readonly AcademicTestFixture fx = new();

    private static ICurrentUser UserWithTemporaryPassword()
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.UserId.Returns("u1");
        currentUser.Role.Returns(UserRole.Administrator);
        currentUser.ExtraRoles.Returns([]);
        currentUser.MustChangePassword.Returns(true);
        return currentUser;
    }

    private AdmissionApplication PendingApplication()
    {
        var applicant = ApplicantProfile.Create(
            PersonName.Create("Carla Gómez").Value, null, "", Email.Create("carla@example.com").Value,
            PhoneNumber.Create("5512345678").Value, Address.Create("Calle 1", "Centro", "Loc", "Mun").Value,
            ChurchInfo.Create("Iglesia", Address.Create("Calle 2", "Centro", "Loc", "Mun").Value, "Pastor", "1 año", MinistryRole.None).Value,
            EducationLevel.Create(SchoolingLevel.HighSchool, null).Value, null, null).Value;
        return AdmissionApplication.Submit(
            "app1", "SOL-1", applicant, ModalityChoice.Create(Modality.Online, fx.Region, "Trabajo").Value, [], fx.Clock).Value;
    }

    [Fact(DisplayName = "ADR_040_Alta_de_usuario_exige_correo")]
    public void Alta_de_usuario_exige_correo()
    {
        var validator = new CreateUserCommandValidator();
        validator.Validate(new CreateUserCommand(UserRole.Administrator, "Juan López", null, null, null, null, null, null)).IsValid.ShouldBeFalse();
        validator.Validate(new CreateUserCommand(UserRole.Administrator, "Juan López", "  ", null, null, null, null, null)).IsValid.ShouldBeFalse();
        validator.Validate(new CreateUserCommand(UserRole.Administrator, "Juan López", "juan@example.com", null, null, null, null, null)).IsValid.ShouldBeTrue();
    }

    [Fact(DisplayName = "ADR_040_RN_24_Con_contrasena_temporal_la_API_solo_permite_me_y_cambio")]
    public async Task Contrasena_temporal_bloquea_la_API()
    {
        var portal = Substitute.For<IStudentPortalSettings>();

        var blocked = await new AuthorizationBehavior<GetUsersQuery, PagedResult<UserListItem>>(UserWithTemporaryPassword(), portal).HandleAsync(
            new GetUsersQuery(UserRole.Student, null, null, 1, 10),
            () => Task.FromResult(Result.Success(new PagedResult<UserListItem>([], 1, 10, 0))),
            TestContext.Current.CancellationToken);
        blocked.IsFailure.ShouldBeTrue();
        blocked.Error.Code.ShouldBe("Auth.PasswordChangeRequired");
        blocked.Error.Type.ShouldBe(ErrorType.Forbidden);

        var me = await new AuthorizationBehavior<GetCurrentUserQuery, CurrentUserResponse>(UserWithTemporaryPassword(), portal).HandleAsync(
            new GetCurrentUserQuery(),
            () => Task.FromResult(Result.Failure<CurrentUserResponse>(Error.NotFound("reached", "handler reached"))),
            TestContext.Current.CancellationToken);
        me.Error.Code.ShouldBe("reached");

        Attribute.IsDefined(typeof(ChangePasswordCommand), typeof(AllowedBeforePasswordChangeAttribute)).ShouldBeTrue();
    }

    [Fact(DisplayName = "ADR_040_Cambiar_contrasena_entrega_tokens_nuevos_sin_la_marca_temporal")]
    public async Task Cambio_de_contrasena_entrega_tokens_nuevos()
    {
        var student = fx.AddStudent("st1", 1, "Ana Pérez", 1);
        var hasher = Substitute.For<IPasswordHasher>();
        hasher.Verify(Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        hasher.Hash(Arg.Any<string>()).Returns("new-hash");
        var tokens = Substitute.For<ITokenService>();
        tokens.CreateAccessToken(default!, default, default, default, default, default).ReturnsForAnyArgs(("access", fx.Clock.UtcNow.AddMinutes(15)));
        tokens.CreateRefreshToken().Returns(("refresh", fx.Clock.UtcNow.AddDays(7)));
        var store = Substitute.For<IRefreshTokenStore>();

        var result = await new ChangePasswordCommandHandler(fx.Users, hasher, fx.Clock, tokens, store)
            .HandleAsync(new ChangePasswordCommand(student.Id, "Temporal123", "Nueva1234"), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.RefreshToken.ShouldBe("refresh");
        tokens.Received(1).CreateAccessToken(student.Id, Arg.Any<int>(), Arg.Any<UserRole>(), Arg.Any<string?>(), Arg.Any<IReadOnlyList<UserRole>?>(), false);
        await store.Received(1).RevokeAllForUserAsync(student.Id, Arg.Any<CancellationToken>());
        await store.Received(1).StoreAsync(student.Id, "refresh", Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "ADR_040_Segunda_solicitud_con_el_mismo_correo_avisa_que_ya_hay_una_registrada")]
    public async Task Solicitud_duplicada()
    {
        var applications = Substitute.For<IAdmissionApplicationRepository>();
        applications.GetPendingByEmailAsync("carla@example.com", Arg.Any<CancellationToken>()).Returns(PendingApplication());
        var recaptcha = Substitute.For<IRecaptchaVerifier>();
        recaptcha.VerifyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);

        var handler = new SubmitApplicationCommandHandler(
            applications, fx.Regions, fx.Users, Substitute.For<IEmailSender>(), Substitute.For<INotificationRecipients>(),
            Substitute.For<IAdmissionFichaPdfGenerator>(), Substitute.For<IAdmissionRequestDocumentsPdfGenerator>(), recaptcha, fx.Clock);

        var result = await handler.HandleAsync(
            new SubmitApplicationCommand("Carla Gómez", " Carla@Example.com ", "5512345678", null, null, null, null, null, null,
                Modality.Online, null, null, "token"),
            TestContext.Current.CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("Admission.AlreadySubmitted");
        result.Error.Type.ShouldBe(ErrorType.Conflict);
        await applications.DidNotReceive().AddAsync(Arg.Any<AdmissionApplication>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "ADR_040_Aprobar_dos_veces_no_crea_otro_alumno_ni_consume_matricula")]
    public async Task Aprobacion_doble()
    {
        var application = PendingApplication();
        application.Reject("admin", "Admin", "Duplicada", fx.Clock).IsSuccess.ShouldBeTrue();
        var applications = Substitute.For<IAdmissionApplicationRepository>();
        applications.GetByIdAsync("app1", Arg.Any<CancellationToken>()).Returns(application);
        var enrollmentNumbers = Substitute.For<IEnrollmentNumberGenerator>();
        var portal = Substitute.For<IStudentPortalSettings>();

        var handler = new ApproveApplicationCommandHandler(
            applications, fx.Users, enrollmentNumbers, Substitute.For<IMatriculaGenerator>(), fx.Regions,
            Substitute.For<IChecklistItemDefinitionRepository>(), Substitute.For<IPasswordHasher>(), Substitute.For<IEmailSender>(),
            fx.CurrentUser, fx.Clock, fx.Curriculum, portal);

        var result = await handler.HandleAsync(new ApproveApplicationCommand("app1", ViaQuickAction: true), TestContext.Current.CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("AdmissionApplication.AlreadyDecided");
        await enrollmentNumbers.DidNotReceive().NextAsync(Arg.Any<CancellationToken>());
        await fx.Users.DidNotReceive().AddAsync(Arg.Any<User>(), Arg.Any<CancellationToken>());
    }
}
