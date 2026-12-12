using Shekinah.Api.Extensions;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Catalog.GetCurriculum;
using Shekinah.Application.Catalog.GetRegions;
using Shekinah.Application.Catalog.ManageRegions;
using Shekinah.Application.Catalog.ManageSubjects;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Api.Endpoints;

public static class CatalogEndpoints
{
    public static void MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/catalog").WithTags("Catálogo");

        group.MapGet("/regions", async (Modality? modality, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetRegionsQuery(modality), ct)).ToApiResult()).AllowAnonymous();

        group.MapGet("/curriculum", async (IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetCurriculumQuery(), ct)).ToApiResult()).AllowAnonymous();

        // ADR-041: the public /curriculum shows only the Quarterly plan; this authenticated list keeps both plans.
        group.MapGet("/subjects", async (IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetCurriculumQuery(IncludeAllPlans: true), ct)).ToApiResult()).RequireAuthorization();

        // ADR-021: módulo "Materias" (Administrator) — todas las materias, incluidas las inactivas.
        group.MapGet("/subjects/admin", async (IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetSubjectsAdminQuery(), ct)).ToApiResult()).RequireAuthorization();

        group.MapPut("/subjects/order", async (ReorderSubjectsCommand command, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(command, ct)).ToApiResult()).RequireAuthorization();

        // RN-31: inscribe a los alumnos actuales en las materias de su cuatrimestre/semestre que les falten.
        group.MapPost("/subjects/sync-students", async (IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new SyncStudentSubjectsCommand(), ct)).ToApiResult()).RequireAuthorization();

        group.MapPut("/subjects/{id}", async (string id, UpdateSubjectRequest request, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new UpdateSubjectCommand(id, request.Code, request.Name, request.TermNumber, request.DisplayOrder), ct)).ToApiResult())
            .RequireAuthorization();

        group.MapPut("/subjects/{id}/active", async (string id, SetSubjectActiveRequest request, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new SetSubjectActiveCommand(id, request.IsActive), ct)).ToApiResult()).RequireAuthorization();

        group.MapPost("/subjects", async (CreateSubjectCommand command, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(command, ct)).ToApiResult(StatusCodes.Status201Created)).RequireAuthorization();

        group.MapPut("/subjects/{id}/syllabus", async (string id, PublishSyllabusRequest request, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new PublishSyllabusCommand(id, request.PdfUrl), ct)).ToApiResult()).RequireAuthorization();

        group.MapDelete("/subjects/{id}", async (string id, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new DeleteSubjectCommand(id), ct)).ToApiResult()).RequireAuthorization();

        // Configuración → Regiones (vista/edición administrativa completa, distinta de /regions pública).
        group.MapGet("/regions/admin", async (IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.QueryAsync(new GetRegionsAdminQuery(), ct)).ToApiResult()).RequireAuthorization();

        group.MapPut("/regions/{id}", async (string id, UpdateRegionRequest request, IDispatcher dispatcher, CancellationToken ct) =>
            (await dispatcher.SendAsync(new UpdateRegionCommand(id, request.ModalityScope, request.Abbreviation), ct)).ToApiResult())
            .RequireAuthorization();
    }

    public sealed record PublishSyllabusRequest(string PdfUrl);

    public sealed record UpdateSubjectRequest(string Code, string Name, int? TermNumber, int DisplayOrder);

    public sealed record SetSubjectActiveRequest(bool IsActive);

    public sealed record UpdateRegionRequest(IReadOnlyList<Modality> ModalityScope, string Abbreviation);
}
