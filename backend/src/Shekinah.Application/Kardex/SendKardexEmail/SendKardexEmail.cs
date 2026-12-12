using System.Net;
using FluentValidation;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Kardex;
using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Kardex.SendKardexEmail;

/// <summary>
/// Plan de control escolar, fase 8: "Enviar por correo" del Kardex, con el PDF adjunto. Desde ADR-021
/// (RN-30) adjunta el Kardex oficial si ya procede, o la constancia de estudios si todavía no. El alumno solo puede enviarse el suyo a su propio correo
/// (autoservicio, sin Cc — regla de correos personales); Administrator/RegionalCoordinator/
/// RegionalSecretary pueden además indicar un correo distinto (p. ej. para reenviarlo a un tercero
/// al consultar el de un alumno de su alcance).
/// </summary>
[RequireRole(UserRole.Student, UserRole.Administrator, UserRole.RegionalCoordinator, UserRole.RegionalSecretary)]
public sealed record SendKardexEmailCommand(string StudentId, string? OverrideEmail) : ICommand<SendKardexEmailResponse>;

public sealed record SendKardexEmailResponse(string SentTo);

public sealed class SendKardexEmailCommandValidator : AbstractValidator<SendKardexEmailCommand>
{
    public SendKardexEmailCommandValidator()
    {
        RuleFor(x => x.OverrideEmail).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.OverrideEmail));
    }
}

public sealed class SendKardexEmailCommandHandler(
    Domain.Identity.IUserRepository users, Domain.Academics.ICourseOfferingRepository offerings,
    Domain.Academics.ReportCards.ITermReportCardRepository reportCards, Domain.Academics.ReportCards.IIssuedDocumentRepository issued,
    Domain.Academics.IAcademicPeriodRepository periods, IRegionScopeResolver regionScope, ICurrentUser currentUser,
    IAcademicDocumentPdfGenerator pdfGenerator, IEmailSender emailSender, IClock clock, Domain.Catalog.ISubjectRepository? subjects = null)
    : ICommandHandler<SendKardexEmailCommand, SendKardexEmailResponse>
{
    public async Task<Result<SendKardexEmailResponse>> HandleAsync(SendKardexEmailCommand command, CancellationToken ct)
    {
        var studentResult = await StudentAccess.ResolveAsync(command.StudentId, users, regionScope, currentUser, ct);
        if (studentResult.IsFailure)
        {
            return Result.Failure<SendKardexEmailResponse>(studentResult.Error);
        }

        var student = studentResult.Value;

        // El alumno SIEMPRE se envía el suyo a su propio correo — un OverrideEmail suyo se ignora
        // a propósito, para que "enviar mi Kardex" nunca termine filtrando datos a otra bandeja.
        // (En la práctica este camino es inalcanzable para un alumno sin correo: sin correo no
        // puede iniciar sesión — login es por correo — así que nunca llega a pedir su propio Kardex.)
        string recipient;
        if (currentUser.Role == UserRole.Student || string.IsNullOrWhiteSpace(command.OverrideEmail))
        {
            if (student.Profile.Email is null)
            {
                return Result.Failure<SendKardexEmailResponse>(Error.Validation(
                    "SendKardexEmail.NoEmail", "El alumno no tiene correo registrado; captura un correo alterno para enviarle el Kardex."));
            }

            recipient = student.Profile.Email.Value;
        }
        else
        {
            recipient = command.OverrideEmail.Trim();
        }

        // RN-30 (ADR-021): si ya procede el Kardex oficial se envía ese; si no, la constancia de estudios.
        var record = await AcademicRecordBuilder.BuildAsync(student, reportCards, offerings, ct);
        var documentName = record.OfficialKardexAvailable ? "Kardex académico" : "constancia de estudios";
        Result<DocumentFile> documentResult;
        if (record.OfficialKardexAvailable)
        {
            documentResult = await Documents.AcademicDocumentIssuer.IssueKardexAsync(record, issued, pdfGenerator, currentUser, clock, ct, subjects);
        }
        else
        {
            var period = await periods.GetActiveAsync(ct);
            documentResult = await Documents.AcademicDocumentIssuer.IssueCertificateAsync(record, period?.Name, issued, pdfGenerator, currentUser, clock, ct);
        }

        if (documentResult.IsFailure)
        {
            return Result.Failure<SendKardexEmailResponse>(documentResult.Error);
        }

        var document = documentResult.Value;

        var bodyHtml = $"""
            <p>Hola {WebUtility.HtmlEncode(student.Profile.FullName.FullName)},</p>
            <p>Adjunto encontrarás tu {documentName} (emisión: {clock.UtcNow:dd/MM/yyyy HH:mm} UTC).</p>
            <p style="color:#8994a8;font-size:12px;">Instituto Teológico Shekinah — panel de control escolar.</p>
            """;

        // Correo personal del alumno: sin Cc administrativo, igual que el resto de correos
        // individuales del sistema (credenciales, avisos de morosidad, ficha de inscripción).
        await emailSender.SendAsync(
            recipient, $"Tu {documentName} — Instituto Teológico Shekinah", bodyHtml, ct,
            attachments: [new EmailAttachment(document.FileName, document.ContentType, document.Content)]);

        return Result.Success(new SendKardexEmailResponse(recipient));
    }
}
