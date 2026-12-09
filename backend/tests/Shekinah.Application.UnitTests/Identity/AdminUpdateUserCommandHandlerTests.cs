using NSubstitute;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Identity.AdminUpdateUser;
using Shekinah.Application.UnitTests.Academics;
using Shekinah.Domain.Identity;
using Shouldly;
using Xunit;

namespace Shekinah.Application.UnitTests.Identity;

/// <summary>ADR-032: los alumnos se editan (nombre/correo/teléfono) sin contraseña y sin correo de "cuenta actualizada".</summary>
public class AdminUpdateUserCommandHandlerTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static (AdminUpdateUserCommandHandler Handler, IUserRepository Users, IPasswordHasher Hasher, IEmailSender Email, User Student) Setup()
    {
        var fx = new AcademicTestFixture();
        var student = fx.AddStudent("st1", 1001, "Ana Pérez", 1);
        var users = Substitute.For<IUserRepository>();
        users.GetByIdAsync(student.Id, Arg.Any<CancellationToken>()).Returns(student);
        users.GetByEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((User?)null);
        var hasher = Substitute.For<IPasswordHasher>();
        var email = Substitute.For<IEmailSender>();
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns("admin");
        return (new AdminUpdateUserCommandHandler(users, hasher, email, currentUser, fx.Clock), users, hasher, email, student);
    }

    [Fact(DisplayName = "ADR_032_Editar_alumno_actualiza_sus_datos_sin_enviar_correo")]
    public async Task Editar_alumno_sin_correo()
    {
        var (handler, users, _, email, student) = Setup();

        var result = await handler.HandleAsync(new AdminUpdateUserCommand(student.Id, "Ana María Pérez", "ana.maria@example.com", "5598765432", null), Ct);

        result.IsSuccess.ShouldBeTrue();
        student.Profile.FullName.FullName.ShouldBe("Ana María Pérez");
        student.Profile.Email!.Value.ShouldBe("ana.maria@example.com");
        await users.Received(1).UpdateAsync(student, Arg.Any<CancellationToken>());
        await email.DidNotReceive().SendAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<string?>(), Arg.Any<IReadOnlyList<EmailAttachment>?>());
    }

    [Fact(DisplayName = "ADR_032_A_un_alumno_no_se_le_puede_asignar_contrasena")]
    public async Task Alumno_sin_contrasena()
    {
        var (handler, users, hasher, email, student) = Setup();

        var result = await handler.HandleAsync(new AdminUpdateUserCommand(student.Id, "Ana Pérez", "st1@example.com", "5512345678", "NuevaClave2026"), Ct);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("AdminUpdateUser.StudentPasswordNotAllowed");
        hasher.DidNotReceiveWithAnyArgs().Hash(default!);
        await users.DidNotReceive().UpdateAsync(Arg.Any<User>(), Arg.Any<CancellationToken>());
        await email.DidNotReceive().SendAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<string?>(), Arg.Any<IReadOnlyList<EmailAttachment>?>());
    }
}
