using FluentValidation;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Academics;
using Shekinah.Application.Kardex;
using Shekinah.Domain.Academics;
using Shekinah.Domain.Academics.ReportCards;
using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Documents;

/// <summary>Traducción de boletas/historial a los modelos planos del generador de PDF (ADR-021/ADR-023).</summary>
internal static class AcademicPdfModels
{
    public static AcademicPdfStudent Student(ReportCardStudentSnapshot s) => new(
        s.FullName, s.Matricula, s.EnrollmentNumber, AcademicLabels.ModalityName(s.Modality), s.RegionName, AcademicLabels.PlanName(s.Plan));

    public static AcademicPdfStudent Student(User u) => new(
        u.Profile.FullName.FullName, u.Matricula, u.EnrollmentNumber.Value, AcademicLabels.ModalityName(u.Modality), u.Region?.Name,
        AcademicLabels.PlanName(u.Academic?.Plan ?? StudyPlan.Quarterly));

    public static ReportCardPdfModel ReportCard(TermReportCard card, DateTime issuedAtUtc) => new(
        card.Folio, card.Revision, card.Corrections.Count == 0 ? null : card.Corrections.Max(c => c.CorrectedAtUtc),
        Student(card.Student), AcademicLabels.Term(card.Student.Plan, card.Term), card.PeriodName,
        card.Lines.Select(l => new AcademicPdfLine(l.SubjectName, l.Grade, l.NotPresented)).ToList(), card.Average, issuedAtUtc, card.IsHistorical);

    public static AcademicPdfTerm Term(AcademicRecordTerm term) => new(
        term.TermLabel, term.PeriodName ?? string.Empty,
        term.Lines.Where(l => l.Grade is not null).Select(l => new AcademicPdfLine(l.SubjectName, l.Grade!.Value, l.NotPresented)).ToList(),
        term.Average, term.IsHistorical);
}

public sealed record StudentReportCardItem(
    string Id, string Folio, int Term, string TermLabel, string PeriodName, decimal Average, int Revision, bool HasNotPresentedSubjects, DateTime CreatedAtUtc,
    bool IsHistorical);

/// <summary>Alumnos → "Boleta": términos congelados del alumno (el selector solo ofrece estos).</summary>
[RequireRole(UserRole.Student, UserRole.Administrator, UserRole.RegionalCoordinator, UserRole.RegionalSecretary)]
public sealed record GetStudentReportCardsQuery(string StudentId) : IQuery<IReadOnlyList<StudentReportCardItem>>;

public sealed class GetStudentReportCardsQueryHandler(
    IUserRepository users, ITermReportCardRepository reportCards, IRegionScopeResolver regionScope, ICurrentUser currentUser)
    : IQueryHandler<GetStudentReportCardsQuery, IReadOnlyList<StudentReportCardItem>>
{
    public async Task<Result<IReadOnlyList<StudentReportCardItem>>> HandleAsync(GetStudentReportCardsQuery query, CancellationToken ct)
    {
        var student = await StudentAccess.ResolveAsync(query.StudentId, users, regionScope, currentUser, ct);
        if (student.IsFailure)
        {
            return Result.Failure<IReadOnlyList<StudentReportCardItem>>(student.Error);
        }

        var cards = await reportCards.GetByStudentAsync(student.Value.Id, ct);
        IReadOnlyList<StudentReportCardItem> items = cards
            .OrderBy(c => c.Term)
            .Select(c => new StudentReportCardItem(
                c.Id, c.Folio, c.Term, AcademicLabels.Term(c.Student.Plan, c.Term), c.PeriodName, c.Average, c.Revision, c.HasNotPresentedSubjects, c.CreatedAtUtc,
                c.IsHistorical))
            .ToList();
        return Result.Success(items);
    }
}

/// <summary>Boleta de un término congelado, en PDF (RN-29). Muestra el nombre del periodo de esa boleta.</summary>
[RequireRole(UserRole.Student, UserRole.Administrator, UserRole.RegionalCoordinator, UserRole.RegionalSecretary)]
public sealed record GetReportCardPdfQuery(string ReportCardId) : IQuery<DocumentFile>;

public sealed class GetReportCardPdfQueryHandler(
    ITermReportCardRepository reportCards, IUserRepository users, IRegionScopeResolver regionScope, ICurrentUser currentUser,
    IAcademicDocumentPdfGenerator pdf, IClock clock)
    : IQueryHandler<GetReportCardPdfQuery, DocumentFile>
{
    public async Task<Result<DocumentFile>> HandleAsync(GetReportCardPdfQuery query, CancellationToken ct)
    {
        var card = await reportCards.GetByIdAsync(query.ReportCardId, ct);
        if (card is null)
        {
            return Result.Failure<DocumentFile>(Error.NotFound("ReportCard.NotFound", "Boleta no encontrada."));
        }

        var access = await StudentAccess.ResolveAsync(card.Student.StudentId, users, regionScope, currentUser, ct);
        if (access.IsFailure)
        {
            return Result.Failure<DocumentFile>(access.Error);
        }

        var bytes = pdf.GenerateReportCard(AcademicPdfModels.ReportCard(card, clock.UtcNow));
        return Result.Success(new DocumentFile($"Boleta-{card.Student.EnrollmentNumber}-T{card.Term}.pdf", "application/pdf", bytes));
    }
}

/// <summary>Boletas masivas (ADR-021, ADR-026): un PDF con una boleta por página para modalidad + plan +
/// cuatrimestre/semestre (+ región opcional).</summary>
[RequireRole(UserRole.Administrator)]
public sealed record GetBulkReportCardsPdfQuery(Modality Modality, string? RegionId, int Term, StudyPlan Plan = StudyPlan.Quarterly) : IQuery<DocumentFile>;

public sealed class GetBulkReportCardsPdfQueryValidator : AbstractValidator<GetBulkReportCardsPdfQuery>
{
    public GetBulkReportCardsPdfQueryValidator()
    {
        RuleFor(x => x.Term).InclusiveBetween(1, 6);
        RuleFor(x => x.Modality).Must(m => m is Modality.Online or Modality.Onsite).WithMessage("Solo Virtual o Presencial.");
    }
}

public sealed class GetBulkReportCardsPdfQueryHandler(ITermReportCardRepository reportCards, IAcademicDocumentPdfGenerator pdf, IClock clock)
    : IQueryHandler<GetBulkReportCardsPdfQuery, DocumentFile>
{
    public async Task<Result<DocumentFile>> HandleAsync(GetBulkReportCardsPdfQuery query, CancellationToken ct)
    {
        var cards = await reportCards.GetByTermAsync(query.Term, query.Modality, query.Plan, string.IsNullOrWhiteSpace(query.RegionId) ? null : query.RegionId, ct);
        if (cards.Count == 0)
        {
            return Result.Failure<DocumentFile>(Error.NotFound(
                "ReportCard.NoneForGroup", "No hay boletas congeladas para ese cuatrimestre/semestre, plan, modalidad y región. Las boletas se generan al promover."));
        }

        var models = cards
            .OrderBy(c => c.Student.RegionName, StringComparer.CurrentCulture)
            .ThenBy(c => c.Student.FullName, StringComparer.CurrentCulture)
            .Select(c => AcademicPdfModels.ReportCard(c, clock.UtcNow))
            .ToList();
        var bytes = pdf.GenerateReportCards(models);
        var unit = query.Plan == StudyPlan.Semester ? "Semestre" : "Cuatrimestre";
        return Result.Success(new DocumentFile($"Boletas-{unit}{query.Term}-{AcademicLabels.ModalityName(query.Modality)}.pdf", "application/pdf", bytes));
    }
}

/// <summary>
/// Kardex oficial (RN-30): solo si el alumno tiene las 6 boletas congeladas o es Egresado. Cada
/// emisión se registra (<see cref="IssuedDocument"/>) para que su QR se pueda verificar (ADR-023).
/// </summary>
[RequireRole(UserRole.Student, UserRole.Administrator, UserRole.RegionalCoordinator, UserRole.RegionalSecretary)]
public sealed record IssueKardexCommand(string StudentId) : ICommand<DocumentFile>;

public sealed class IssueKardexCommandHandler(
    IUserRepository users, ICourseOfferingRepository offerings, ITermReportCardRepository reportCards, IIssuedDocumentRepository issued,
    IRegionScopeResolver regionScope, ICurrentUser currentUser, IAcademicDocumentPdfGenerator pdf, IClock clock)
    : ICommandHandler<IssueKardexCommand, DocumentFile>
{
    public async Task<Result<DocumentFile>> HandleAsync(IssueKardexCommand command, CancellationToken ct)
    {
        var student = await StudentAccess.ResolveAsync(command.StudentId, users, regionScope, currentUser, ct);
        if (student.IsFailure)
        {
            return Result.Failure<DocumentFile>(student.Error);
        }

        var record = await AcademicRecordBuilder.BuildAsync(student.Value, reportCards, offerings, ct);
        return await AcademicDocumentIssuer.IssueKardexAsync(record, issued, pdf, currentUser, clock, ct);
    }
}

/// <summary>Constancia de estudios (RN-30): procede mientras el Kardex oficial todavía no.</summary>
[RequireRole(UserRole.Student, UserRole.Administrator, UserRole.RegionalCoordinator, UserRole.RegionalSecretary)]
public sealed record IssueEnrollmentCertificateCommand(string StudentId) : ICommand<DocumentFile>;

public sealed class IssueEnrollmentCertificateCommandHandler(
    IUserRepository users, ICourseOfferingRepository offerings, ITermReportCardRepository reportCards, IIssuedDocumentRepository issued,
    IAcademicPeriodRepository periods, IRegionScopeResolver regionScope, ICurrentUser currentUser, IAcademicDocumentPdfGenerator pdf, IClock clock)
    : ICommandHandler<IssueEnrollmentCertificateCommand, DocumentFile>
{
    public async Task<Result<DocumentFile>> HandleAsync(IssueEnrollmentCertificateCommand command, CancellationToken ct)
    {
        var student = await StudentAccess.ResolveAsync(command.StudentId, users, regionScope, currentUser, ct);
        if (student.IsFailure)
        {
            return Result.Failure<DocumentFile>(student.Error);
        }

        var record = await AcademicRecordBuilder.BuildAsync(student.Value, reportCards, offerings, ct);
        var period = await periods.GetActiveAsync(ct);
        return await AcademicDocumentIssuer.IssueCertificateAsync(record, period?.Name, issued, pdf, currentUser, clock, ct);
    }
}

/// <summary>Emisión compartida entre los comandos de descarga y el envío por correo.</summary>
internal static class AcademicDocumentIssuer
{
    public static async Task<Result<DocumentFile>> IssueKardexAsync(
        AcademicRecord record, IIssuedDocumentRepository issued, IAcademicDocumentPdfGenerator pdf, ICurrentUser currentUser, IClock clock, CancellationToken ct)
    {
        if (!record.OfficialKardexAvailable)
        {
            var missing = string.Join(", ", record.MissingTermsForKardex);
            return Result.Failure<DocumentFile>(Error.Conflict(
                "Kardex.Incomplete",
                $"El Kardex oficial requiere las boletas de los 6 {AcademicLabels.TermUnit(record.Plan)}s. Faltan: {missing}. Mientras tanto, emite una constancia de estudios."));
        }

        var student = record.Student;
        var folio = DocumentFolio.New(DocumentType.Kardex, clock.UtcNow);
        var model = new KardexPdfModel(
            folio, AcademicPdfModels.Student(student), student.Academic?.IsGraduated ?? false,
            record.FrozenTerms.Select(AcademicPdfModels.Term).ToList(), record.GeneralAverage, clock.UtcNow);
        var bytes = pdf.GenerateKardex(model);

        await issued.AddAsync(new IssuedDocument(
            EntityId.NewId(), folio, DocumentType.Kardex, student.Id, student.Profile.FullName.FullName,
            $"Kardex oficial — plan {AcademicLabels.PlanName(record.Plan)}", clock.UtcNow, currentUser.UserId ?? "system"), ct);

        return Result.Success(new DocumentFile($"Kardex-{student.EnrollmentNumber.Value}.pdf", "application/pdf", bytes));
    }

    public static async Task<Result<DocumentFile>> IssueCertificateAsync(
        AcademicRecord record, string? currentPeriodName, IIssuedDocumentRepository issued, IAcademicDocumentPdfGenerator pdf,
        ICurrentUser currentUser, IClock clock, CancellationToken ct)
    {
        var student = record.Student;
        if (student.Academic is null || student.Academic.IsGraduated || student.Status != UserStatus.Active)
        {
            return Result.Failure<DocumentFile>(Error.Conflict(
                "Certificate.NotStudying", "La constancia de estudios solo se emite para alumnos activos que siguen cursando."));
        }

        var folio = DocumentFolio.New(DocumentType.EnrollmentCertificate, clock.UtcNow);
        var currentTermLabel = AcademicLabels.Term(student.Academic.Plan, student.Academic.CurrentTerm.Value);
        var model = new EnrollmentCertificatePdfModel(
            folio, AcademicPdfModels.Student(student), currentTermLabel, currentPeriodName,
            record.FrozenTerms.Select(AcademicPdfModels.Term).ToList(), record.GeneralAverage, clock.UtcNow);
        var bytes = pdf.GenerateEnrollmentCertificate(model);

        await issued.AddAsync(new IssuedDocument(
            EntityId.NewId(), folio, DocumentType.EnrollmentCertificate, student.Id, student.Profile.FullName.FullName,
            $"Constancia de estudios — cursa el {currentTermLabel.ToLowerInvariant()}", clock.UtcNow, currentUser.UserId ?? "system"), ct);

        return Result.Success(new DocumentFile($"Constancia-{student.EnrollmentNumber.Value}.pdf", "application/pdf", bytes));
    }
}

/// <summary>
/// RN-29: corrección de una calificación en un término YA congelado. Solo por esta vía explícita:
/// exige motivo, reemite la boleta (sube la revisión, queda bitácora) y mantiene sincronizada la
/// inscripción original.
/// </summary>
[RequireRole(UserRole.Administrator)]
public sealed record CorrectReportCardGradeCommand(string ReportCardId, string SubjectId, decimal Grade, string Reason)
    : ICommand<Abstractions.Unit>, ITransactionalCommand;

public sealed class CorrectReportCardGradeCommandValidator : AbstractValidator<CorrectReportCardGradeCommand>
{
    public CorrectReportCardGradeCommandValidator()
    {
        RuleFor(x => x.ReportCardId).NotEmpty();
        RuleFor(x => x.SubjectId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
    }
}

public sealed class CorrectReportCardGradeCommandHandler(
    ITermReportCardRepository reportCards, ICourseOfferingRepository offerings, ICurrentUser currentUser, IClock clock)
    : ICommandHandler<CorrectReportCardGradeCommand, Abstractions.Unit>
{
    public async Task<Result<Abstractions.Unit>> HandleAsync(CorrectReportCardGradeCommand command, CancellationToken ct)
    {
        var card = await reportCards.GetByIdAsync(command.ReportCardId, ct);
        if (card is null)
        {
            return Result.Failure<Abstractions.Unit>(Error.NotFound("ReportCard.NotFound", "Boleta no encontrada."));
        }

        var grade = Grade.Create(command.Grade);
        if (grade.IsFailure)
        {
            return Result.Failure<Abstractions.Unit>(grade.Error);
        }

        var by = currentUser.UserId ?? "system";
        var corrected = card.Correct(command.SubjectId, grade.Value, command.Reason, by, clock);
        if (corrected.IsFailure)
        {
            return Result.Failure<Abstractions.Unit>(corrected.Error);
        }

        await reportCards.UpdateAsync(card, ct);

        // Mantiene la inscripción original en sincronía (si existe) para que la matriz y el
        // historial vivo no contradigan a la boleta.
        var studentOfferings = await offerings.GetByStudentAsync(card.Student.StudentId, ct);
        var source = studentOfferings
            .Where(o => o.Subject.Id == command.SubjectId)
            .OrderByDescending(o => o.Period.Id == card.PeriodId)
            .FirstOrDefault();
        if (source is not null && source.RecordGrade(card.Student.StudentId, grade.Value, by, clock).IsSuccess)
        {
            await offerings.UpdateAsync(source, ct);
        }

        return Result.Success(Abstractions.Unit.Value);
    }
}

public sealed record VerifyDocumentResponse(
    string Folio, string DocumentType, string StudentName, string Description, DateTime IssuedAtUtc, bool IsValid, int? Revision, string? Note);

/// <summary>
/// Verificación pública por folio (ADR-023): lo que abre el QR de la boleta, el Kardex o la
/// constancia. Devuelve lo mínimo para validar el documento — sin calificaciones, sin correo.
/// </summary>
[AllowAnonymousUseCase]
public sealed record VerifyDocumentQuery(string Folio) : IQuery<VerifyDocumentResponse>;

public sealed class VerifyDocumentQueryHandler(ITermReportCardRepository reportCards, IIssuedDocumentRepository issued)
    : IQueryHandler<VerifyDocumentQuery, VerifyDocumentResponse>
{
    public async Task<Result<VerifyDocumentResponse>> HandleAsync(VerifyDocumentQuery query, CancellationToken ct)
    {
        var folio = (query.Folio ?? string.Empty).Trim().ToUpperInvariant();
        if (folio.Length is < 6 or > 40)
        {
            return Result.Failure<VerifyDocumentResponse>(Error.NotFound("Document.NotFound", "No existe ningún documento con ese folio."));
        }

        var card = await reportCards.GetByFolioAsync(folio, ct);
        if (card is not null)
        {
            var notes = new List<string>();
            if (card.IsHistorical)
            {
                notes.Add("Captura histórica: periodo cursado antes del sistema, registrado por Control Escolar.");
            }

            if (card.Revision > 1)
            {
                notes.Add($"Boleta corregida (revisión {card.Revision}); la versión válida es la más reciente.");
            }

            var note = notes.Count == 0 ? null : string.Join(" ", notes);
            return Result.Success(new VerifyDocumentResponse(
                card.Folio, "Boleta de calificaciones", card.Student.FullName,
                $"{AcademicLabels.Term(card.Student.Plan, card.Term)} — {card.PeriodName}", card.CreatedAtUtc, true, card.Revision, note));
        }

        var document = await issued.GetByFolioAsync(folio, ct);
        if (document is null)
        {
            return Result.Failure<VerifyDocumentResponse>(Error.NotFound("Document.NotFound", "No existe ningún documento con ese folio."));
        }

        var type = document.Type == DocumentType.Kardex ? "Kardex oficial" : "Constancia de estudios";
        return Result.Success(new VerifyDocumentResponse(document.Folio, type, document.StudentName, document.Description, document.IssuedAtUtc, true, null, null));
    }
}
