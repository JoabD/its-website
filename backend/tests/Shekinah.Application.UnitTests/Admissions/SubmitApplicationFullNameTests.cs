using NSubstitute;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Admissions.SubmitApplication;
using Shekinah.Application.UnitTests.Academics;
using Shekinah.Domain.Admissions;
using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;
using Shouldly;
using Xunit;

namespace Shekinah.Application.UnitTests.Admissions;

/// <summary>RN-35 (ADR-043): the public admission form rejects a name without a surname.</summary>
public sealed class SubmitApplicationFullNameTests
{
    private readonly AcademicTestFixture fx = new();

    [Fact(DisplayName = "RN_35_Solicitud_con_nombre_incompleto_devuelve_400_y_no_se_guarda")]
    public async Task RN_35_Solicitud_con_nombre_incompleto()
    {
        var applications = Substitute.For<IAdmissionApplicationRepository>();
        var recaptcha = Substitute.For<IRecaptchaVerifier>();
        recaptcha.VerifyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);

        var handler = new SubmitApplicationCommandHandler(
            applications, fx.Regions, fx.Users, Substitute.For<IEmailSender>(), Substitute.For<INotificationRecipients>(),
            Substitute.For<IAdmissionFichaPdfGenerator>(), Substitute.For<IAdmissionRequestDocumentsPdfGenerator>(), recaptcha, fx.Clock);

        var result = await handler.HandleAsync(
            new SubmitApplicationCommand("Dul", "dul@example.com", "5512345678", null, null, null, null, null, null,
                Modality.Online, null, null, "token"),
            TestContext.Current.CancellationToken);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("PersonName.Incomplete");
        result.Error.Type.ShouldBe(ErrorType.Validation);
        await applications.DidNotReceive().AddAsync(Arg.Any<AdmissionApplication>(), Arg.Any<CancellationToken>());
    }
}
