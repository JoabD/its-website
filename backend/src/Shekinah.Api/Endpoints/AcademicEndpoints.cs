using Shekinah.Api.Extensions;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Academics.AssignTeacher;
using Shekinah.Application.Academics.AutoEnroll;
using Shekinah.Application.Academics.GetCurrentPeriod;
using Shekinah.Application.Academics.GetOfferings;
using Shekinah.Application.Academics.GetPeriods;
using Shekinah.Application.Academics.Grading;
using Shekinah.Application.Academics.OpenPeriod;
using Shekinah.Application.Academics.Promotion;
using Shekinah.Application.Documents;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Api.Endpoints;

/// <summary>
/// Módulo académico. ADR-021 (rediseño de calificaciones): la captura es por grupo
/// (modalidad + región + cuatrimestre/semestre del periodo activo) en una matriz alumnos × materias;
/// la promoción es una acción explícita con vista previa; las boletas se congelan al promover.
/// Se retiraron grading-roster, "Calificar por alumno" y las importaciones/capturas anteriores.
/// ADR-022: los endpoints de ofertas/profesor se conservan sin UI (los docentes quedan fuera del
/// flujo de calificación de forma temporal).
/// </summary>
public static class AcademicEndpoints
{
    public static void MapAcademicEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/academic").WithTags("Académico").RequireAuthorization();

        group.MapGet("/periods", async (int page, int pageSize, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetPeriodsQuery(page == 0 ? 1 : page, pageSize == 0 ? 20 : pageSize), ct)).ToApiResult());

        group.MapGet("/periods/current", async (IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetCurrentPeriodQuery(), ct)).ToApiResult());

        // RN-32: abrir periodo ya NO promueve; solo cierra el activo, abre el nuevo e inscribe (RN-31).
        group.MapPost("/periods", async (OpenPeriodCommand command, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(command, ct)).ToApiResult(StatusCodes.Status201Created));

        // ADR-022: sin UI por ahora; se conservan para cuando regresen los docentes.
        group.MapGet("/offerings", async (string periodId, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetOfferingsQuery(periodId), ct)).ToApiResult());

        group.MapPost("/offerings", async (AssignTeacherCommand command, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(command, ct)).ToApiResult(StatusCodes.Status201Created));

        group.MapDelete("/offerings/{id}", async (string id, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new RemoveOfferingCommand(id), ct)).ToApiResult());

        group.MapPost("/offerings/auto-enroll", async (AutoEnrollRequest request, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new AutoEnrollCommand(request.PeriodId), ct)).ToApiResult());

        // --- Calificaciones (ADR-021; plan como filtro propio, ADR-026: si se omite, Cuatrimestral; ADR-027: regionId opcional en Virtual) -------------------------------------------------------------

        group.MapGet("/grades/matrix", async (Modality modality, string? regionId, int term, StudyPlan? plan, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetGradeMatrixQuery(modality, regionId, term, plan ?? StudyPlan.Quarterly), ct)).ToApiResult());

        group.MapPut("/grades/matrix", async (SaveGradeMatrixCommand command, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(command, ct)).ToApiResult());

        group.MapGet("/grades/template", async (Modality modality, string? regionId, int term, StudyPlan? plan, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetGradeTemplateQuery(modality, regionId, term, plan ?? StudyPlan.Quarterly), ct)).ToApiResult());

        // Paso 1 de 2 de la importación: solo lee y valida, no guarda. El paso 2 (confirmar) reenvía
        // las "entries" de la vista previa a PUT /grades/matrix.
        group.MapPost("/grades/import/preview", async (Modality modality, string? regionId, int term, StudyPlan? plan, IFormFile file, IDispatcher dispatcher, CancellationToken ct) =>
        {
            if (UploadLimits.RejectIfInvalidSpreadsheet(file) is { } rejected) return rejected;

            await using var stream = file.OpenReadStream();
            return (await dispatcher.QueryAsync(new PreviewGradeImportQuery(modality, regionId, term, file.FileName, stream, plan ?? StudyPlan.Quarterly), ct)).ToApiResult();
        }).DisableAntiforgery();

        // --- Promoción (RN-27/RN-29/RN-32) --------------------------------------------------------

        group.MapGet("/promotion/preview", async (Modality modality, string? regionId, int term, StudyPlan? plan, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new PreviewPromotionQuery(modality, regionId, term, plan ?? StudyPlan.Quarterly), ct)).ToApiResult());

        group.MapPost("/promotion", async (PromoteGroupCommand command, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(command, ct)).ToApiResult());

        // --- Boletas congeladas -------------------------------------------------------------------

        group.MapGet("/report-cards/bulk/pdf", async (Modality modality, string? regionId, int term, StudyPlan? plan, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new IssueBulkReportCardsCommand(modality, regionId, term, plan ?? StudyPlan.Quarterly), ct)).ToFileResult());

        // ADR-029: boleta de un alumno para el término filtrado en Calificaciones — la congelada si
        // existe; si no, solo con TODAS las calificaciones del término (folio + QR registrados).
        group.MapGet("/students/{studentId}/report-card/pdf", async (string studentId, int term, StudyPlan? plan, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new IssueStudentTermReportCardCommand(studentId, term, plan ?? StudyPlan.Quarterly), ct)).ToFileResult());

        group.MapPost("/report-cards/{id}/corrections", async (string id, ReportCardCorrectionRequest request, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new CorrectReportCardGradeCommand(id, request.SubjectId, request.Grade, request.Reason), ct)).ToApiResult());
    }

    public sealed record AutoEnrollRequest(string PeriodId);

    public sealed record ReportCardCorrectionRequest(string SubjectId, decimal Grade, string Reason);
}
