using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Abstractions;

// ---------------------------------------------------------------------------------------------
// Plantilla Excel de calificaciones (ADR-021): una hoja visible con Matrícula, Nombre y una
// columna por materia, más una hoja oculta con el contexto del grupo (periodo, modalidad, región,
// plan, término, ids de materias) para rechazar una plantilla de otro grupo al importar.
// ---------------------------------------------------------------------------------------------

public sealed record GradeTemplateSubject(string SubjectId, string Name);

/// <summary><see cref="Grades"/> va alineado con <see cref="GradeTemplateModel.Subjects"/> (null = sin calificación).</summary>
public sealed record GradeTemplateStudent(string Matricula, string FullName, IReadOnlyList<decimal?> Grades);

public sealed record GradeTemplateModel(
    string PeriodId, string PeriodName, Modality Modality, StudyPlan Plan, string RegionId, string RegionName, int Term, string TermLabel,
    IReadOnlyList<GradeTemplateSubject> Subjects, IReadOnlyList<GradeTemplateStudent> Students);

/// <summary>Contexto leído de la hoja oculta de una plantilla. Las plantillas anteriores a ADR-026 no
/// guardaban el plan: al leerlas se asume el que entonces se derivaba de la modalidad.</summary>
public sealed record GradeWorkbookContext(
    string PeriodId, Modality Modality, string RegionId, int Term, IReadOnlyList<string> SubjectIds, StudyPlan Plan = StudyPlan.Quarterly);

/// <summary><see cref="RawValues"/> va alineado con <see cref="GradeWorkbookContext.SubjectIds"/>; null o vacío = celda vacía.</summary>
public sealed record GradeWorkbookRow(int RowNumber, string Matricula, string FullName, IReadOnlyList<string?> RawValues);

public sealed record GradeWorkbookContent(GradeWorkbookContext Context, IReadOnlyList<GradeWorkbookRow> Rows);

/// <summary>Puerto hacia el libro Excel de calificaciones (implementado con ClosedXML en Infrastructure).</summary>
public interface IGradeWorkbook
{
    byte[] BuildTemplate(GradeTemplateModel model);

    /// <summary>Falla con <c>GradeImport.InvalidTemplate</c> si el archivo no es una plantilla generada por el sistema.</summary>
    Result<GradeWorkbookContent> Read(Stream content, string fileName);
}

// ---------------------------------------------------------------------------------------------
// Documentos académicos en PDF (ADR-021/ADR-023): boleta, boletas masivas, Kardex oficial y
// constancia de estudios. Cada uno lleva folio + QR a la página pública de verificación; la URL
// la arma Infrastructure con su configuración (Documents:VerificationBaseUrl).
// ---------------------------------------------------------------------------------------------

public sealed record AcademicPdfLine(string SubjectName, decimal Grade, bool NotPresented);

public sealed record AcademicPdfStudent(
    string FullName, string? Matricula, int EnrollmentNumber, string ModalityLabel, string? RegionName, string PlanLabel);

public sealed record ReportCardPdfModel(
    string Folio, int Revision, DateTime? LastCorrectedAtUtc, AcademicPdfStudent Student, string TermLabel, string PeriodName,
    IReadOnlyList<AcademicPdfLine> Lines, decimal Average, DateTime IssuedAtUtc, bool IsHistorical = false);

public sealed record AcademicPdfTerm(string TermLabel, string PeriodName, IReadOnlyList<AcademicPdfLine> Lines, decimal? Average, bool IsHistorical = false);

public sealed record KardexPdfModel(
    string Folio, AcademicPdfStudent Student, bool IsGraduated, IReadOnlyList<AcademicPdfTerm> Terms, decimal? GeneralAverage, DateTime IssuedAtUtc);

public sealed record EnrollmentCertificatePdfModel(
    string Folio, AcademicPdfStudent Student, string CurrentTermLabel, string? CurrentPeriodName,
    IReadOnlyList<AcademicPdfTerm> CompletedTerms, decimal? GeneralAverage, DateTime IssuedAtUtc);

/// <summary>
/// ADR-037: Kardex oficial con el formato de certificado de estudios del Instituto (escaneo del
/// cliente): texto de certificación, materias agrupadas por cuatrimestre/semestre del plan del
/// alumno, promedio general y cuántas materias ampara del total del plan. Los firmantes, la
/// asociación y el lugar de expedición salen de configuración (Infrastructure), nunca del código.
/// </summary>
public sealed record StudiesCertificatePdfModel(
    string Folio, AcademicPdfStudent Student, string ModalityLabel, string PlanLabel, string Generation,
    IReadOnlyList<AcademicPdfTerm> Terms, int SubjectsCovered, int SubjectsInPlan, decimal? GeneralAverage, DateTime IssuedAtUtc,
    string? StudyPeriod = null);

/// <summary>ADR-037: diploma de conclusión (horizontal), mismo requisito que el Kardex oficial (RN-30).</summary>
public sealed record DiplomaPdfModel(
    string Folio, string StudentFullName, string? Matricula, string ModalityLabel, string PlanLabel, string Generation, DateTime IssuedAtUtc);

public interface IAcademicDocumentPdfGenerator
{
    byte[] GenerateReportCard(ReportCardPdfModel model);

    /// <summary>Boletas masivas: un solo PDF, una boleta por página.</summary>
    byte[] GenerateReportCards(IReadOnlyList<ReportCardPdfModel> models);

    byte[] GenerateKardex(KardexPdfModel model);

    byte[] GenerateEnrollmentCertificate(EnrollmentCertificatePdfModel model);

    /// <summary>ADR-037: Kardex oficial en formato de certificado (reemplaza a <see cref="GenerateKardex"/> en la emisión).</summary>
    byte[] GenerateStudiesCertificate(StudiesCertificatePdfModel model);

    byte[] GenerateDiploma(DiplomaPdfModel model);
}

/// <summary>Archivo generado para descargar (PDF/Excel).</summary>
public sealed record DocumentFile(string FileName, string ContentType, byte[] Content);
