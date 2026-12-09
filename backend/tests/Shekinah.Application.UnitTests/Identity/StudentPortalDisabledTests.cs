using NSubstitute;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Admissions.ApproveApplication;
using Shekinah.Application.Behaviors;
using Shekinah.Application.Identity.CreateStudent;
using Shekinah.Application.Identity.Login;
using Shekinah.Application.Identity.RefreshToken;
using Shekinah.Application.Identity.ResetPassword;
using Shekinah.Application.UnitTests.Academics;
using Shekinah.Domain.Admissions;
using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;
using Shouldly;
using Xunit;

namespace Shekinah.Application.UnitTests.Identity;

/// <summary>ADR-033: con Features:StudentPortalEnabled apagado los alumnos no reciben credenciales ni pueden entrar.</summary>
public class StudentPortalDisabledTests
{
    private readonly AcademicTestFixture fx = new();
    private readonly IPasswordHasher hasher = Substitute.For<IPasswordHasher>();
    private readonly IEmailSender email = Substitute.For<IEmailSender>();
    private readonly IEnrollmentNumberGenerator enrollmentNumbers = Substitute.For<IEnrollmentNumberGenerator>();
    private readonly IMatriculaGenerator matriculas = Substitute.For<IMatriculaGenerator>();
    private readonly ITokenService tokens = Substitute.For<ITokenService>();
    private readonly IRefreshTokenStore refreshStore = Substitute.For<IRefreshTokenStore>();

    public StudentPortalDisabledTests()
    {
        hasher.Hash(Arg.Any<string>()).Returns("hash");
        hasher.Verify(Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        enrollmentNumbers.NextAsync(Arg.Any<CancellationToken>()).Returns(EnrollmentNumber.Create(5001).Value);
        matriculas.NextAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns("ITS/V/05001");
        tokens.CreateAccessToken(default!, default, default, default, default!).ReturnsForAnyArgs(("access", fx.Clock.UtcNow.AddMinutes(15)));
        tokens.CreateRefreshToken().Returns(("refresh", fx.Clock.UtcNow.AddDays(7)));
    }

    private static IStudentPortalSettings Portal(bool enabled)
    {
        var settings = Substitute.For<IStudentPortalSettings>();
        settings.StudentPortalEnabled.Returns(enabled);
        return settings;
    }

    private Task AssertNoEmailSent() =>
        email.DidNotReceive().SendAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<string?>(), Arg.Any<IReadOnlyList<EmailAttachment>?>());

    private User Staff()
    {
        var student = fx.AddStudent("tmp", 1, "Perfil Base", 1);
        fx.Students.Remove(student);
        return User.CreateStaff("admin2", EnrollmentNumber.Create(2).Value, UserRole.Administrator, student.Profile, null, "hash", fx.Clock).Value;
    }

    private LoginCommandHandler Login(User user, bool enabled)
    {
        fx.Users.GetByEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(user);
        return new LoginCommandHandler(fx.Users, hasher, tokens, refreshStore, fx.Clock, Portal(enabled));
    }

    [Fact(DisplayName = "ADR_033_Aprobar_solicitud_sin_acceso_de_alumnos_no_genera_ni_envia_credenciales")]
    public async Task Aprobar_sin_credenciales()
    {
        var applicant = ApplicantProfile.Create(
            PersonName.Create("Carla Gómez").Value, new DateOnly(1995, 5, 5), "Soltera", Email.Create("carla@example.com").Value,
            PhoneNumber.Create("5512345678").Value, Address.Create("Calle 1", "Centro", "Loc", "Mun").Value,
            ChurchInfo.Create("Iglesia", Address.Create("Calle 2", "Centro", "Loc", "Mun").Value, "Pastor", "1 año", MinistryRole.None).Value,
            EducationLevel.Create(SchoolingLevel.HighSchool, null).Value, null, null).Value;
        var application = AdmissionApplication.Submit(
            "app1", "SOL-1", applicant, ModalityChoice.Create(Modality.Online, fx.Region, "Trabajo").Value, [], fx.Clock).Value;
        var applications = Substitute.For<IAdmissionApplicationRepository>();
        applications.GetByIdAsync("app1", Arg.Any<CancellationToken>()).Returns(application);

        var handler = new ApproveApplicationCommandHandler(
            applications, fx.Users, enrollmentNumbers, matriculas, fx.Regions, Substitute.For<IChecklistItemDefinitionRepository>(),
            hasher, email, fx.CurrentUser, fx.Clock, fx.Curriculum, Portal(false));

        var result = await handler.HandleAsync(new ApproveApplicationCommand("app1", ViaQuickAction: true), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.TemporaryPassword.ShouldBeNull();
        result.Value.Matricula.ShouldBe("ITS/V/05001");
        await fx.Users.Received(1).AddAsync(Arg.Is<User>(u => u.Role == UserRole.Student), Arg.Any<CancellationToken>());
        await AssertNoEmailSent();
    }

    [Fact(DisplayName = "ADR_033_Alta_manual_de_alumno_sin_acceso_no_envia_credenciales")]
    public async Task Alta_manual_sin_credenciales()
    {
        var handler = new CreateStudentCommandHandler(
            fx.Users, fx.Regions, enrollmentNumbers, matriculas, hasher, email, fx.Clock, fx.Curriculum, Portal(false));

        var result = await handler.HandleAsync(
            new CreateStudentCommand("Daniel Ruiz", "daniel@example.com", "5512345678", new DateOnly(1990, 1, 1), "r1", Modality.Online, StudyPlan.Quarterly, 1),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.TemporaryPassword.ShouldBeNull();
        await AssertNoEmailSent();
    }

    [Fact(DisplayName = "ADR_033_Alta_manual_con_acceso_habilitado_si_envia_credenciales")]
    public async Task Alta_manual_con_credenciales()
    {
        var handler = new CreateStudentCommandHandler(
            fx.Users, fx.Regions, enrollmentNumbers, matriculas, hasher, email, fx.Clock, fx.Curriculum, Portal(true));

        var result = await handler.HandleAsync(
            new CreateStudentCommand("Daniel Ruiz", "daniel@example.com", "5512345678", new DateOnly(1990, 1, 1), "r1", Modality.Online, StudyPlan.Quarterly, 1),
            TestContext.Current.CancellationToken);

        result.Value.TemporaryPassword.ShouldNotBeNull();
        await email.Received(1).SendAsync(
            "daniel@example.com", Arg.Is<string>(s => s.Contains("credenciales")), Arg.Any<string>(), Arg.Any<CancellationToken>(),
            Arg.Any<string?>(), Arg.Any<IReadOnlyList<EmailAttachment>?>());
    }

    [Fact(DisplayName = "ADR_033_Un_alumno_no_puede_iniciar_sesion_sin_acceso_de_alumnos")]
    public async Task Login_alumno_rechazado()
    {
        var student = fx.AddStudent("st1", 1001, "Ana Pérez", 1);

        var result = await Login(student, enabled: false).HandleAsync(new LoginCommand("st1@example.com", "x"), TestContext.Current.CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("Auth.StudentPortalDisabled");
        result.Error.Message.ShouldBe("El acceso de alumnos no está habilitado por ahora.");
        await refreshStore.DidNotReceive().StoreAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "ADR_033_El_personal_inicia_sesion_normalmente")]
    public async Task Login_personal_ok()
    {
        var result = await Login(Staff(), enabled: false).HandleAsync(new LoginCommand("admin@example.com", "x"), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Role.ShouldBe(UserRole.Administrator);
    }

    [Fact(DisplayName = "ADR_033_Con_acceso_habilitado_el_alumno_vuelve_a_entrar")]
    public async Task Login_alumno_habilitado()
    {
        var student = fx.AddStudent("st1", 1001, "Ana Pérez", 1);

        var result = await Login(student, enabled: true).HandleAsync(new LoginCommand("st1@example.com", "x"), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact(DisplayName = "ADR_033_No_se_renueva_la_sesion_de_un_alumno")]
    public async Task Refresh_alumno_rechazado()
    {
        var student = fx.AddStudent("st1", 1001, "Ana Pérez", 1);
        refreshStore.GetUserIdForValidTokenAsync("rt", Arg.Any<CancellationToken>()).Returns("st1");

        var result = await new RefreshTokenCommandHandler(refreshStore, fx.Users, tokens, Portal(false))
            .HandleAsync(new RefreshTokenCommand("rt"), TestContext.Current.CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("Auth.StudentPortalDisabled");
        await refreshStore.Received(1).RevokeAsync("rt", null, Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "ADR_033_No_se_restablece_la_contrasena_de_un_alumno")]
    public async Task Reset_alumno_rechazado()
    {
        var student = fx.AddStudent("st1", 1001, "Ana Pérez", 1);

        var result = await new ResetPasswordCommandHandler(fx.Users, hasher, email, fx.CurrentUser, fx.Clock, Portal(false))
            .HandleAsync(new ResetPasswordCommand(student.Id), TestContext.Current.CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("Auth.StudentPortalDisabled");
        await AssertNoEmailSent();
    }

    [Fact(DisplayName = "ADR_033_Un_token_de_alumno_vigente_ya_no_autoriza_casos_de_uso")]
    public async Task Token_alumno_rechazado()
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.Role.Returns(UserRole.Student);
        currentUser.ExtraRoles.Returns([]);
        var behavior = new AuthorizationBehavior<ResetPasswordCommand, ResetPasswordResponse>(currentUser, Portal(false));

        var result = await behavior.HandleAsync(
            new ResetPasswordCommand("x"), () => Task.FromResult(Result.Success(new ResetPasswordResponse("p"))), TestContext.Current.CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("Auth.StudentPortalDisabled");
    }
}
