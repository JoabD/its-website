using Shekinah.Application.Abstractions;
using Shekinah.Application.Academics;
using Shekinah.Domain.Academics;
using Shekinah.Domain.Academics.Policies;
using Shekinah.Domain.Academics.ReportCards;
using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Kardex;

/// <summary>Estatus de una materia en el historial (RN-26: ya no existe "aprobada/no aprobada").</summary>
public static class SubjectStatus
{
    public const string Graded = "Calificada";
    public const string Pending = "Pendiente";
    public const string NotPresented = "No presentó";
    public const string Dropped = "Baja";
}

public sealed record AcademicRecordLine(
    string SubjectId, string SubjectName, int DisplayOrder, decimal? Grade, bool IsAdjusted, bool NotPresented, string Status, string PeriodCode);

/// <summary>Un cuatrimestre/semestre del historial: congelado (sale de su <see cref="TermReportCard"/>) o en curso (sale de las inscripciones vivas).</summary>
public sealed record AcademicRecordTerm(
    int Term, string TermLabel, bool IsFrozen, string? ReportCardId, string? Folio, string? PeriodName, int Revision,
    decimal? Average, IReadOnlyList<AcademicRecordLine> Lines, bool IsHistorical = false);

public sealed record AcademicRecord(
    User Student, StudyPlan Plan, IReadOnlyList<AcademicRecordTerm> Terms, decimal? GeneralAverage,
    IReadOnlyList<int> MissingTermsForKardex)
{
    public bool OfficialKardexAvailable => MissingTermsForKardex.Count == 0;

    public IReadOnlyList<AcademicRecordTerm> FrozenTerms => Terms.Where(t => t.IsFrozen).ToList();
}

/// <summary>
/// Historial académico del alumno (ADR-021), compartido por la vista de Kardex, el Kardex oficial,
/// la constancia y el envío por correo. Los términos con boleta congelada (RN-29) salen de ella —
/// es la fuente oficial —; los demás, de las inscripciones vivas (para el término en curso y para
/// historial previo a este rediseño). El promedio general (RN-28) se calcula solo con materias de
/// términos congelados: es el único que se imprime en documentos oficiales.
/// </summary>
public static class AcademicRecordBuilder
{
    public static async Task<AcademicRecord> BuildAsync(
        User student, ITermReportCardRepository reportCards, ICourseOfferingRepository offerings, CancellationToken ct)
    {
        var plan = student.Academic?.Plan ?? StudyPlan.Quarterly;
        var cards = await reportCards.GetByStudentAsync(student.Id, ct);
        var frozenTerms = cards.GroupBy(c => c.Term).ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.CreatedAtUtc).First());

        var terms = new List<AcademicRecordTerm>();
        foreach (var card in frozenTerms.Values)
        {
            terms.Add(new AcademicRecordTerm(
                card.Term, AcademicLabels.Term(card.Student.Plan, card.Term), true, card.Id, card.Folio, card.PeriodName, card.Revision, card.Average,
                card.Lines.Select(l => new AcademicRecordLine(
                    l.SubjectId, l.SubjectName, l.DisplayOrder, l.Grade, l.IsAdjusted, l.NotPresented,
                    l.NotPresented ? SubjectStatus.NotPresented : SubjectStatus.Graded, card.PeriodName)).ToList(),
                card.IsHistorical));
        }

        var liveOfferings = await offerings.GetByStudentAsync(student.Id, ct);
        var currentTerm = student.Academic is { IsGraduated: false } ? student.Academic.CurrentTerm.Value : (int?)null;
        var liveByTerm = liveOfferings
            .Where(o => o.Subject.TermNumber is not null && !frozenTerms.ContainsKey(o.Subject.TermNumber.Value))
            .Select(o => (Offering: o, Enrollment: o.Enrollments.First(e => e.StudentId == student.Id)))
            // Materias sin calificar de términos ya rebasados (historial previo al rediseño) no se muestran como pendientes eternas.
            .Where(x => x.Enrollment.Grade is not null || x.Offering.Subject.TermNumber == currentTerm)
            .GroupBy(x => x.Offering.Subject.TermNumber!.Value);

        foreach (var termGroup in liveByTerm)
        {
            var lines = termGroup
                .GroupBy(x => x.Offering.Subject.Id)
                .Select(g => g.OrderByDescending(x => x.Enrollment.Grade is not null).ThenByDescending(x => x.Enrollment.GradedAtUtc ?? x.Enrollment.EnrolledAtUtc).First())
                .Select(x => new AcademicRecordLine(
                    x.Offering.Subject.Id, x.Offering.Subject.Name, 0, x.Enrollment.Grade?.Value, x.Enrollment.Grade?.IsAdjusted ?? false,
                    x.Enrollment.NotPresented, StatusOf(x.Enrollment), x.Offering.Period.Code))
                .OrderBy(l => l.SubjectName, StringComparer.CurrentCulture)
                .ToList();

            var graded = lines.Where(l => l.Status != SubjectStatus.Dropped && l.Grade is not null).Select(l => l.Grade!.Value);
            terms.Add(new AcademicRecordTerm(
                termGroup.Key, AcademicLabels.Term(plan, termGroup.Key), false, null, null, null, 0, GradeAveragePolicy.Average(graded), lines));
        }

        var frozenGrades = frozenTerms.Values.SelectMany(c => c.Lines).Select(l => l.Grade);
        var missing = OfficialKardexPolicy.MissingTerms(frozenTerms.Keys, student.Academic?.IsGraduated ?? false);

        return new AcademicRecord(student, plan, terms.OrderBy(t => t.Term).ToList(), GradeAveragePolicy.Average(frozenGrades), missing);
    }

    private static string StatusOf(Enrollment enrollment) => enrollment switch
    {
        { Status: EnrollmentStatus.Dropped } => SubjectStatus.Dropped,
        { NotPresented: true } => SubjectStatus.NotPresented,
        { Grade: not null } => SubjectStatus.Graded,
        _ => SubjectStatus.Pending,
    };
}

/// <summary>Resolución de alumno + alcance (RN-09 y autoservicio del alumno con "me"), compartida
/// por Kardex, boletas, constancia y envío por correo.</summary>
public static class StudentAccess
{
    public static async Task<Result<User>> ResolveAsync(
        string requestedStudentId, IUserRepository users, IRegionScopeResolver regionScope, ICurrentUser currentUser, CancellationToken ct)
    {
        var studentId = requestedStudentId == "me" ? currentUser.UserId : requestedStudentId;
        if (studentId is null)
        {
            return Result.Failure<User>(Error.Unauthorized("Auth.Required", "Se requiere autenticación."));
        }

        if (currentUser.Role == UserRole.Student && studentId != currentUser.UserId)
        {
            return Result.Failure<User>(Error.Forbidden("Kardex.Forbidden", "Solo puedes consultar tu propia información académica."));
        }

        var student = await users.GetByIdAsync(studentId, ct);
        if (student is null || student.Role != UserRole.Student)
        {
            return Result.Failure<User>(Error.NotFound("Kardex.StudentNotFound", "Alumno no encontrado."));
        }

        var mandatoryRegionId = regionScope.ResolveMandatoryRegionId();
        if (mandatoryRegionId is not null && student.Region?.Id != mandatoryRegionId)
        {
            return Result.Failure<User>(Error.Forbidden("Kardex.OutOfScope", "Este alumno no pertenece a tu región."));
        }

        return Result.Success(student);
    }
}
