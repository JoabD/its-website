using Shekinah.Domain.SharedKernel;

namespace Shekinah.Domain.Academics.ReportCards;

public interface ITermReportCardRepository
{
    Task<TermReportCard?> GetByIdAsync(string id, CancellationToken ct);

    Task<TermReportCard?> GetByFolioAsync(string folio, CancellationToken ct);

    Task<TermReportCard?> GetByStudentAndTermAsync(string studentId, int term, CancellationToken ct);

    Task<IReadOnlyList<TermReportCard>> GetByStudentAsync(string studentId, CancellationToken ct);

    /// <summary>Boletas masivas: un término + modalidad, opcionalmente acotado a una región.</summary>
    Task<IReadOnlyList<TermReportCard>> GetByTermAsync(int term, Modality modality, StudyPlan plan, string? regionId, CancellationToken ct);

    Task AddAsync(TermReportCard card, CancellationToken ct);

    Task UpdateAsync(TermReportCard card, CancellationToken ct);
}

/// <summary>
/// Registro de un Kardex oficial o una constancia emitidos (ADR-023): permite que el QR del PDF se
/// verifique después en la página pública, sin guardar el PDF en sí.
/// </summary>
public sealed record IssuedDocument(
    string Id, string Folio, DocumentType Type, string StudentId, string StudentName, string Description,
    DateTime IssuedAtUtc, string IssuedByUserId);

public interface IIssuedDocumentRepository
{
    Task AddAsync(IssuedDocument document, CancellationToken ct);

    Task<IssuedDocument?> GetByFolioAsync(string folio, CancellationToken ct);
}
