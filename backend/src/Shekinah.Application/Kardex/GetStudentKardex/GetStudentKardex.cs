using Shekinah.Application.Abstractions;
using Shekinah.Application.Academics;
using Shekinah.Domain.Academics;
using Shekinah.Domain.Academics.ReportCards;
using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Kardex.GetStudentKardex;

/// <summary>
/// Kardex del alumno en pantalla (ADR-021): historial por cuatrimestre/semestre — congelados desde
/// sus boletas (RN-29) y el término en curso desde sus inscripciones —, promedio general (RN-28) y
/// si ya procede el Kardex oficial (RN-30) o, si no, qué términos faltan. <paramref name="StudentId"/>
/// acepta el literal "me" para que el propio alumno consulte el suyo.
/// </summary>
[RequireRole(UserRole.Student, UserRole.Administrator, UserRole.RegionalCoordinator, UserRole.RegionalSecretary)]
public sealed record GetStudentKardexQuery(string StudentId) : IQuery<KardexResponse>;

public sealed record KardexSubjectRow(
    string SubjectId, string SubjectName, decimal? Grade, bool IsAdjusted, bool NotPresented, string Status, string PeriodCode);

public sealed record KardexTermGroup(
    int TermNumber, string TermLabel, bool IsFrozen, string? ReportCardId, string? Folio, string? PeriodName, int Revision,
    decimal? AverageGrade, IReadOnlyList<KardexSubjectRow> Subjects, bool IsHistorical);

public sealed record KardexResponse(
    string StudentId, int EnrollmentNumber, string? Matricula, string FullName, string? Email, string? RegionName,
    Modality? Modality, StudyPlan? Plan, int? CurrentTerm, DateTime EnrolledAtUtc, bool IsGraduated,
    decimal? AverageGrade, IReadOnlyList<KardexTermGroup> Terms, bool OfficialKardexAvailable, IReadOnlyList<int> MissingTerms);

public sealed class GetStudentKardexQueryHandler(
    IUserRepository users, ICourseOfferingRepository offerings, ITermReportCardRepository reportCards,
    IRegionScopeResolver regionScope, ICurrentUser currentUser)
    : IQueryHandler<GetStudentKardexQuery, KardexResponse>
{
    public async Task<Result<KardexResponse>> HandleAsync(GetStudentKardexQuery query, CancellationToken ct)
    {
        var studentResult = await StudentAccess.ResolveAsync(query.StudentId, users, regionScope, currentUser, ct);
        if (studentResult.IsFailure)
        {
            return Result.Failure<KardexResponse>(studentResult.Error);
        }

        var student = studentResult.Value;
        var record = await AcademicRecordBuilder.BuildAsync(student, reportCards, offerings, ct);

        var terms = record.Terms.Select(t => new KardexTermGroup(
            t.Term, t.TermLabel, t.IsFrozen, t.ReportCardId, t.Folio, t.PeriodName, t.Revision, t.Average,
            t.Lines.Select(l => new KardexSubjectRow(l.SubjectId, l.SubjectName, l.Grade, l.IsAdjusted, l.NotPresented, l.Status, l.PeriodCode)).ToList(),
            t.IsHistorical))
            .ToList();

        return Result.Success(new KardexResponse(
            student.Id, student.EnrollmentNumber.Value, student.Matricula, student.Profile.FullName.FullName, student.Profile.Email?.Value,
            student.Region?.Name, student.Modality, student.Academic?.Plan, student.Academic?.CurrentTerm.Value,
            student.Academic?.EnrolledAtUtc ?? student.CreatedAtUtc, student.Academic?.IsGraduated ?? false,
            record.GeneralAverage, terms, record.OfficialKardexAvailable, record.MissingTermsForKardex));
    }
}
