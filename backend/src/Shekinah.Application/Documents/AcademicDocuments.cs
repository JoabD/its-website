using System.Globalization;
using FluentValidation;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Academics;
using Shekinah.Application.Academics.Grading;
using Shekinah.Application.Kardex;
using Shekinah.Domain.Academics;
using Shekinah.Domain.Academics.Policies;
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

/// <summary>
/// Boleta de un término que todavía no se congela (ADR-029): con las calificaciones vigentes del
/// alumno (el mismo <see cref="GradeBook"/> que la matriz). Solo procede si TODAS las materias del
/// término tienen calificación; en ese caso se emite como documento oficial, con folio y QR
/// registrados como <see cref="IssuedDocument"/> (igual que Kardex y constancia). NO crea
/// <see cref="TermReportCard"/>: congelar sigue ocurriendo solo al Promover.
/// </summary>
internal static class CurrentTermReportCards
{
    public sealed record Snapshot(User Student, IReadOnlyList<AcademicPdfLine> Lines, IReadOnlyList<string> MissingSubjects)
    {
        public bool IsComplete => MissingSubjects.Count == 0 && Lines.Count > 0;

        public string MissingMessage => MissingSubjects.Count == 0
            ? "El término no tiene materias registradas."
            : $"{(MissingSubjects.Count == 1 ? "Falta 1 calificación" : $"Faltan {MissingSubjects.Count} calificaciones")}: {string.Join(", ", MissingSubjects)}.";
    }

    public static async Task<IReadOnlyList<Snapshot>> BuildAsync(GradeGroup group, ICourseOfferingRepository offerings, CancellationToken ct)
    {
        var book = await GradeBook.LoadAsync(group, offerings, new OfferingWorkset(offerings), ct);
        return group.Students.Select(student =>
        {
            var lines = new List<AcademicPdfLine>();
            var missing = new List<string>();
            foreach (var subject in group.Subjects)
            {
                var enrollment = book.Find(student.Id, subject.Id)?.Enrollment;
                if (enrollment?.Grade is { } grade)
                {
                    lines.Add(new AcademicPdfLine(subject.Name, grade.Value, enrollment.NotPresented));
                }
                else
                {
                    missing.Add(subject.Name);
                }
            }

            return new Snapshot(student, lines, missing);
        }).ToList();
    }

    /// <summary>Registra el folio (verificable en /verificar) y devuelve el modelo del PDF.</summary>
    public static async Task<ReportCardPdfModel> IssueAsync(
        Snapshot snapshot, GradeGroup group, IIssuedDocumentRepository issued, ICurrentUser currentUser, IClock clock, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var folio = DocumentFolio.New(DocumentType.ReportCard, now);
        var average = GradeAveragePolicy.Average(snapshot.Lines.Select(l => l.Grade).ToList()) ?? 0m;
        var student = snapshot.Student;
        await issued.AddAsync(new IssuedDocument(
            EntityId.NewId(), folio, DocumentType.ReportCard, student.Id, student.Profile.FullName.FullName,
            $"{group.TermLabel} — {group.Period.Name}", now, currentUser.UserId ?? "system"), ct);
        return new ReportCardPdfModel(folio, 1, null, AcademicPdfModels.Student(student), group.TermLabel, group.Period.Name, snapshot.Lines, average, now);
    }
}

/// <summary>
/// Calificaciones → «Descargar boleta» de un alumno (ADR-029): si el término ya está congelado, la
/// boleta congelada tal cual; si no, procede solo cuando el alumno tiene TODAS las calificaciones del
/// término (409 <c>ReportCard.Incomplete</c> con las materias que faltan) y se emite con folio + QR.
/// </summary>
[RequireRole(UserRole.Administrator, UserRole.RegionalCoordinator)]
public sealed record IssueStudentTermReportCardCommand(string StudentId, int Term, StudyPlan Plan = StudyPlan.Quarterly) : ICommand<DocumentFile>;

public sealed class IssueStudentTermReportCardCommandHandler(
    IUserRepository users, ITermReportCardRepository reportCards, IIssuedDocumentRepository issued, GradeGroupResolver resolver,
    ICourseOfferingRepository offerings, IRegionScopeResolver regionScope, ICurrentUser currentUser, IAcademicDocumentPdfGenerator pdf, IClock clock)
    : ICommandHandler<IssueStudentTermReportCardCommand, DocumentFile>
{
    public async Task<Result<DocumentFile>> HandleAsync(IssueStudentTermReportCardCommand command, CancellationToken ct)
    {
        var access = await StudentAccess.ResolveAsync(command.StudentId, users, regionScope, currentUser, ct);
        if (access.IsFailure)
        {
            return Result.Failure<DocumentFile>(access.Error);
        }

        var student = access.Value;
        var frozen = (await reportCards.GetByStudentAsync(student.Id, ct))
            .Where(c => c.Term == command.Term && c.Student.Plan == command.Plan)
            .OrderByDescending(c => c.CreatedAtUtc)
            .FirstOrDefault();
        if (frozen is not null)
        {
            var official = pdf.GenerateReportCard(AcademicPdfModels.ReportCard(frozen, clock.UtcNow));
            return Result.Success(new DocumentFile($"Boleta-{frozen.Student.EnrollmentNumber}-T{frozen.Term}.pdf", "application/pdf", official));
        }

        if (student.Region is null || student.Modality is not { } modality)
        {
            return Result.Failure<DocumentFile>(Error.Conflict("ReportCard.StudentWithoutRegion", "El alumno no tiene región o modalidad asignada."));
        }

        var group = await resolver.ResolveAsync(modality, student.Region.Id, command.Plan, command.Term, requireRegion: false, ct);
        if (group.IsFailure)
        {
            return Result.Failure<DocumentFile>(group.Error);
        }

        var member = group.Value.Students.FirstOrDefault(s => s.Id == student.Id);
        if (member is null)
        {
            return Result.Failure<DocumentFile>(Error.Conflict(
                "ReportCard.NotInTerm",
                $"{student.Profile.FullName.FullName} no cursa el {AcademicLabels.Term(command.Plan, command.Term).ToLowerInvariant()} del plan {AcademicLabels.PlanName(command.Plan)} y ese término no tiene boleta congelada."));
        }

        var single = group.Value with { Students = [member] };
        var snapshot = (await CurrentTermReportCards.BuildAsync(single, offerings, ct)).Single();
        if (!snapshot.IsComplete)
        {
            return Result.Failure<DocumentFile>(Error.Conflict("ReportCard.Incomplete", $"Todavía no se puede emitir la boleta. {snapshot.MissingMessage}"));
        }

        var model = await CurrentTermReportCards.IssueAsync(snapshot, single, issued, currentUser, clock, ct);
        var bytes = pdf.GenerateReportCard(model);
        return Result.Success(new DocumentFile($"Boleta-{student.EnrollmentNumber.Value}-T{command.Term}.pdf", "application/pdf", bytes));
    }
}

/// <summary>Boletas masivas (ADR-021, ADR-026, ADR-029): un PDF con una boleta por página para
/// modalidad + plan + cuatrimestre/semestre (+ región opcional). Incluye las boletas congeladas del
/// término y, de los alumnos que lo cursan hoy, solo los que ya tienen TODAS sus calificaciones (se
/// emiten con folio + QR). Los incompletos se omiten (la pantalla avisa quiénes); si no queda
/// ninguna, 409 <c>ReportCard.NoneComplete</c> en lugar de un PDF vacío.</summary>
[RequireRole(UserRole.Administrator, UserRole.RegionalCoordinator)]
public sealed record IssueBulkReportCardsCommand(Modality Modality, string? RegionId, int Term, StudyPlan Plan = StudyPlan.Quarterly) : ICommand<DocumentFile>;

public sealed class IssueBulkReportCardsCommandValidator : AbstractValidator<IssueBulkReportCardsCommand>
{
    public IssueBulkReportCardsCommandValidator()
    {
        RuleFor(x => x.Term).InclusiveBetween(1, 6);
        RuleFor(x => x.Modality).Must(m => m is Modality.Online or Modality.Onsite).WithMessage("Solo Virtual o Presencial.");
    }
}

public sealed class IssueBulkReportCardsCommandHandler(
    ITermReportCardRepository reportCards, IIssuedDocumentRepository issued, GradeGroupResolver resolver, ICourseOfferingRepository offerings,
    ICurrentUser currentUser, IAcademicDocumentPdfGenerator pdf, IClock clock, IRegionScopeResolver? regionScope = null)
    : ICommandHandler<IssueBulkReportCardsCommand, DocumentFile>
{
    public async Task<Result<DocumentFile>> HandleAsync(IssueBulkReportCardsCommand command, CancellationToken ct)
    {
        // ADR-038: a regional administrator only gets their own region's report cards.
        var scoped = regionScope.Restrict(string.IsNullOrWhiteSpace(command.RegionId) ? null : command.RegionId);
        if (scoped.IsFailure)
        {
            return Result.Failure<DocumentFile>(scoped.Error);
        }

        var regionId = scoped.Value;
        var cards = await reportCards.GetByTermAsync(command.Term, command.Modality, command.Plan, regionId, ct);
        var models = cards
            .Select(c => (Region: c.Student.RegionName ?? string.Empty, Name: c.Student.FullName, Model: AcademicPdfModels.ReportCard(c, clock.UtcNow)))
            .ToList();

        var frozenStudents = cards.Select(c => c.Student.StudentId).ToHashSet();
        var group = await resolver.ResolveAsync(command.Modality, regionId, command.Plan, command.Term, requireRegion: false, ct);
        var skipped = 0;
        if (group.IsSuccess)
        {
            var current = group.Value with { Students = group.Value.Students.Where(s => !frozenStudents.Contains(s.Id)).ToList() };
            foreach (var snapshot in await CurrentTermReportCards.BuildAsync(current, offerings, ct))
            {
                if (!snapshot.IsComplete)
                {
                    skipped++;
                    continue;
                }

                var model = await CurrentTermReportCards.IssueAsync(snapshot, current, issued, currentUser, clock, ct);
                models.Add((snapshot.Student.Region?.Name ?? string.Empty, snapshot.Student.Profile.FullName.FullName, model));
            }
        }

        if (models.Count == 0)
        {
            return Result.Failure<DocumentFile>(Error.Conflict(
                "ReportCard.NoneComplete",
                skipped > 0
                    ? $"Ningún alumno del grupo tiene todas sus calificaciones del {AcademicLabels.Term(command.Plan, command.Term).ToLowerInvariant()} ({skipped} con calificaciones pendientes)."
                    : "No hay alumnos ni boletas para ese cuatrimestre/semestre, plan, modalidad y región."));
        }

        var ordered = models
            .OrderBy(m => m.Region, StringComparer.CurrentCulture)
            .ThenBy(m => m.Name, StringComparer.CurrentCulture)
            .Select(m => m.Model)
            .ToList();
        var bytes = pdf.GenerateReportCards(ordered);
        var unit = command.Plan == StudyPlan.Semester ? "Semestre" : "Cuatrimestre";
        return Result.Success(new DocumentFile($"Boletas-{unit}{command.Term}-{AcademicLabels.ModalityName(command.Modality)}.pdf", "application/pdf", bytes));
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
    IRegionScopeResolver regionScope, ICurrentUser currentUser, IAcademicDocumentPdfGenerator pdf, IClock clock,
    Domain.Catalog.ISubjectRepository? subjects = null)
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
        return await AcademicDocumentIssuer.IssueKardexAsync(record, issued, pdf, currentUser, clock, ct, subjects);
    }
}

/// <summary>
/// ADR-037: diploma de conclusión. Mismo requisito que el Kardex oficial (RN-30: las 6 boletas
/// congeladas o Egresado), porque ambos se entregan al terminar la formación completa. Cada
/// emisión queda registrada como <see cref="IssuedDocument"/> (folio ITS-D-…) y su QR se verifica igual.
/// </summary>
[RequireRole(UserRole.Student, UserRole.Administrator, UserRole.RegionalCoordinator, UserRole.RegionalSecretary)]
public sealed record IssueDiplomaCommand(string StudentId) : ICommand<DocumentFile>;

public sealed class IssueDiplomaCommandHandler(
    IUserRepository users, ICourseOfferingRepository offerings, ITermReportCardRepository reportCards, IIssuedDocumentRepository issued,
    IRegionScopeResolver regionScope, ICurrentUser currentUser, IAcademicDocumentPdfGenerator pdf, IClock clock)
    : ICommandHandler<IssueDiplomaCommand, DocumentFile>
{
    public async Task<Result<DocumentFile>> HandleAsync(IssueDiplomaCommand command, CancellationToken ct)
    {
        var student = await StudentAccess.ResolveAsync(command.StudentId, users, regionScope, currentUser, ct);
        if (student.IsFailure)
        {
            return Result.Failure<DocumentFile>(student.Error);
        }

        var record = await AcademicRecordBuilder.BuildAsync(student.Value, reportCards, offerings, ct);
        if (!record.OfficialKardexAvailable)
        {
            var missing = string.Join(", ", record.MissingTermsForKardex);
            return Result.Failure<DocumentFile>(Error.Conflict(
                "Diploma.ProgramNotCompleted",
                $"El diploma se emite al concluir la formación completa. Faltan las boletas de los {AcademicLabels.TermUnit(record.Plan)}s: {missing}."));
        }

        var s = record.Student;
        var now = clock.UtcNow;
        var folio = DocumentFolio.New(DocumentType.Diploma, now);
        var model = new DiplomaPdfModel(
            folio, s.Profile.FullName.FullName, s.Matricula, AcademicLabels.ModalityName(s.Modality), AcademicLabels.PlanName(record.Plan),
            ProgramGeneration.Of(record, now), now);
        var bytes = pdf.GenerateDiploma(model);

        await issued.AddAsync(new IssuedDocument(
            EntityId.NewId(), folio, DocumentType.Diploma, s.Id, s.Profile.FullName.FullName,
            $"Diploma — Formación Teológica Integral, modalidad {AcademicLabels.ModalityName(s.Modality).ToLowerInvariant()}, generación {model.Generation}",
            now, currentUser.UserId ?? "system"), ct);

        return Result.Success(new DocumentFile($"Diploma-{s.EnrollmentNumber.Value}.pdf", "application/pdf", bytes));
    }
}

/// <summary>
/// ADR-037: "generación 2023–2026" para el certificado y el diploma. El inicio sale del año escrito
/// en el periodo del primer término congelado (las capturas históricas guardan el periodo como
/// texto libre, p. ej. "Enero–Abril 2023") o, si no trae año, de la fecha de alta; el fin, de la
/// fecha de egreso, del periodo del último término o de la fecha de emisión.
/// </summary>
public static class ProgramGeneration
{
    private static readonly System.Text.RegularExpressions.Regex Year =
        new(@"\b(19|20)\d{2}\b", System.Text.RegularExpressions.RegexOptions.Compiled);

    public static string Of(AcademicRecord record, DateTime issuedAtUtc)
    {
        var frozen = record.FrozenTerms.OrderBy(t => t.Term).ToList();
        var academic = record.Student.Academic;
        var start = FirstYear(frozen.FirstOrDefault()?.PeriodName) ?? academic?.EnrolledAtUtc.Year ?? issuedAtUtc.Year;
        var end = academic?.GraduatedAtUtc?.Year ?? LastYear(frozen.LastOrDefault()?.PeriodName) ?? issuedAtUtc.Year;
        if (end < start)
        {
            end = start;
        }

        // As printed on the institute's diploma: "2023-2026" (plain hyphen).
        return start == end ? start.ToString(CultureInfo.InvariantCulture) : $"{start}-{end}";
    }

    private static readonly string[] Months =
        ["ENERO", "FEBRERO", "MARZO", "ABRIL", "MAYO", "JUNIO", "JULIO", "AGOSTO", "SEPTIEMBRE", "OCTUBRE", "NOVIEMBRE", "DICIEMBRE"];

    /// <summary>
    /// The certificate's "DE ENERO 2023 A ENERO 2026": start = first month named in the first frozen
    /// term's period (else the enrollment date); end = graduation date (else the issue date).
    /// </summary>
    public static string StudyPeriod(AcademicRecord record, DateTime issuedAtUtc)
    {
        var frozen = record.FrozenTerms.OrderBy(t => t.Term).FirstOrDefault();
        var academic = record.Student.Academic;
        var enrolled = academic?.EnrolledAtUtc ?? issuedAtUtc;
        var startMonth = FirstMonth(frozen?.PeriodName) ?? enrolled.Month;
        var startYear = FirstYear(frozen?.PeriodName) ?? enrolled.Year;
        var end = academic?.GraduatedAtUtc ?? issuedAtUtc;
        return $"DE {Months[startMonth - 1]} {startYear} A {Months[end.Month - 1]} {end.Year}";
    }

    public static int? FirstMonth(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var upper = text.ToUpperInvariant();
        var hits = Months.Select((name, i) => (Index: upper.IndexOf(name, StringComparison.Ordinal), Month: i + 1))
            .Where(h => h.Index >= 0).OrderBy(h => h.Index).ToList();
        return hits.Count == 0 ? null : hits[0].Month;
    }

    public static int? FirstYear(string? text) => Years(text).Cast<int?>().FirstOrDefault();

    public static int? LastYear(string? text) => Years(text).Cast<int?>().LastOrDefault();

    private static IEnumerable<int> Years(string? text) =>
        string.IsNullOrWhiteSpace(text) ? [] : Year.Matches(text).Select(m => int.Parse(m.Value, CultureInfo.InvariantCulture));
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
        AcademicRecord record, IIssuedDocumentRepository issued, IAcademicDocumentPdfGenerator pdf, ICurrentUser currentUser, IClock clock, CancellationToken ct,
        Domain.Catalog.ISubjectRepository? subjects = null)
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
        // ADR-037: el Kardex oficial se imprime con el formato de certificado de estudios del Instituto.
        var terms = record.FrozenTerms.OrderBy(t => t.Term).Select(AcademicPdfModels.Term).ToList();
        var covered = terms.Sum(t => t.Lines.Count);
        var inPlan = covered;
        if (subjects is not null)
        {
            var curriculum = await subjects.GetByPlanAsync(record.Plan, ct);
            inPlan = Math.Max(covered, curriculum.Count(s => s.IsActive && s.TermNumber is { Value: >= 1 and <= OfficialKardexPolicy.TermsPerPlan }));
        }

        var model = new StudiesCertificatePdfModel(
            folio, AcademicPdfModels.Student(student), AcademicLabels.ModalityName(student.Modality), AcademicLabels.PlanName(record.Plan),
            ProgramGeneration.Of(record, clock.UtcNow), terms, covered, inPlan, record.GeneralAverage, clock.UtcNow,
            ProgramGeneration.StudyPeriod(record, clock.UtcNow));
        var bytes = pdf.GenerateStudiesCertificate(model);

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

/// <remarks>
/// ADR-030: los documentos ya no imprimen el folio; el código solo viaja dentro del QR. `Folio` se
/// conserva en el contrato (es la llave de la verificación), pero la página pública muestra la
/// matrícula del alumno, no el código.
/// </remarks>
public sealed record VerifyDocumentResponse(
    string Folio, string DocumentType, string StudentName, string Description, DateTime IssuedAtUtc, bool IsValid, int? Revision, string? Note,
    string? Matricula = null);

/// <summary>
/// Verificación pública por folio (ADR-023): lo que abre el QR de la boleta, el Kardex o la
/// constancia. Devuelve lo mínimo para validar el documento — sin calificaciones, sin correo.
/// </summary>
[AllowAnonymousUseCase]
public sealed record VerifyDocumentQuery(string Folio) : IQuery<VerifyDocumentResponse>;

public sealed class VerifyDocumentQueryHandler(ITermReportCardRepository reportCards, IIssuedDocumentRepository issued, IUserRepository users)
    : IQueryHandler<VerifyDocumentQuery, VerifyDocumentResponse>
{
    public async Task<Result<VerifyDocumentResponse>> HandleAsync(VerifyDocumentQuery query, CancellationToken ct)
    {
        var folio = (query.Folio ?? string.Empty).Trim().ToUpperInvariant();
        if (folio.Length is < 6 or > 40)
        {
            return Result.Failure<VerifyDocumentResponse>(Error.NotFound("Document.NotFound", "No existe ningún documento con ese código de verificación."));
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
                $"{AcademicLabels.Term(card.Student.Plan, card.Term)} — {card.PeriodName}", card.CreatedAtUtc, true, card.Revision, note,
                card.Student.Matricula ?? card.Student.EnrollmentNumber.ToString(CultureInfo.InvariantCulture)));
        }

        var document = await issued.GetByFolioAsync(folio, ct);
        if (document is null)
        {
            return Result.Failure<VerifyDocumentResponse>(Error.NotFound("Document.NotFound", "No existe ningún documento con ese código de verificación."));
        }

        var type = document.Type switch
        {
            DocumentType.Kardex => "Kardex oficial",
            DocumentType.ReportCard => "Boleta de calificaciones",
            DocumentType.Diploma => "Diploma",
            _ => "Constancia de estudios",
        };
        var student = await users.GetByIdAsync(document.StudentId, ct);
        var matricula = student?.Matricula ?? student?.EnrollmentNumber.Value.ToString(CultureInfo.InvariantCulture);
        return Result.Success(new VerifyDocumentResponse(document.Folio, type, document.StudentName, document.Description, document.IssuedAtUtc, true, null, null, matricula));
    }
}
