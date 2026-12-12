using Shekinah.Api.Extensions;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Documents;
using Shekinah.Application.Kardex.GetStudentKardex;
using Shekinah.Application.Kardex.SendKardexEmail;

namespace Shekinah.Api.Endpoints;

/// <summary>
/// Kardex del alumno: consulta, boletas congeladas, Kardex oficial / constancia en PDF y envío por
/// correo. <c>{studentId}</c> acepta el literal "me" (el alumno consulta el suyo sin conocer su Id
/// interno); Administrator/RegionalCoordinator/RegionalSecretary pasan el Id real del alumno.
/// ADR-021: el Kardex oficial solo existe con los 6 periodos congelados o egreso (RN-30); si no,
/// se emite una constancia de estudios.
/// </summary>
public static class KardexEndpoints
{
    public static void MapKardexEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/kardex").WithTags("Kardex").RequireAuthorization();

        group.MapGet("/{studentId}", async (string studentId, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetStudentKardexQuery(studentId), ct)).ToApiResult());

        group.MapGet("/{studentId}/pdf", async (string studentId, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new IssueKardexCommand(studentId), ct)).ToFileResult());

        // ADR-037: diploma de conclusión (mismo requisito que el Kardex oficial, RN-30).
        group.MapGet("/{studentId}/diploma/pdf", async (string studentId, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new IssueDiplomaCommand(studentId), ct)).ToFileResult());

        group.MapGet("/{studentId}/constancia/pdf", async (string studentId, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new IssueEnrollmentCertificateCommand(studentId), ct)).ToFileResult());

        group.MapGet("/{studentId}/report-cards", async (string studentId, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetStudentReportCardsQuery(studentId), ct)).ToApiResult());

        group.MapGet("/report-cards/{reportCardId}/pdf", async (string reportCardId, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetReportCardPdfQuery(reportCardId), ct)).ToFileResult());

        group.MapPost("/{studentId}/email", async (string studentId, SendKardexEmailRequest? request, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new SendKardexEmailCommand(studentId, request?.Email), ct)).ToApiResult());

        // RN-33 (ADR-024): "Captura histórica" (solo Administrator): términos ya cursados fuera del
        // sistema que se pueden capturar, y la captura que congela su boleta marcada como histórica.
        group.MapGet("/{studentId}/historical-capture", async (string studentId, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetHistoricalCaptureOptionsQuery(studentId), ct)).ToApiResult());

        group.MapPost("/{studentId}/historical-capture", async (string studentId, CaptureHistoricalTermRequest request, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(
                new CaptureHistoricalTermCommand(studentId, request.Term, request.PeriodLabel, request.Grades ?? []), ct)).ToApiResult(StatusCodes.Status201Created));

        // ADR-023: verificación pública del folio impreso en el QR. Anónima a propósito (ADR-020):
        // solo devuelve nombre, tipo, descripción y fecha — nunca calificaciones.
        app.MapGet("/api/v1/public/documents/verify/{folio}", async (string folio, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new VerifyDocumentQuery(folio), ct)).ToApiResult())
            .WithTags("Verificación de documentos")
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.PublicLookup);
    }

    public sealed record SendKardexEmailRequest(string? Email);

    public sealed record CaptureHistoricalTermRequest(int Term, string PeriodLabel, IReadOnlyList<HistoricalGradeInput>? Grades);
}
