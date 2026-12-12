using System.Globalization;
using Shekinah.Application.Abstractions;
using Shekinah.Domain.Academics;
using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Academics.Grading;

public sealed record GradeTemplateResponse(string FileName, string ContentBase64);

/// <summary>
/// "Descargar plantilla" (ADR-021): Excel del grupo filtrado — Matrícula, Nombre, una columna por
/// materia con las calificaciones actuales ya prellenadas — y una hoja oculta con el contexto del
/// grupo, para que al importar se rechace una plantilla de otro grupo.
/// </summary>
[RequireRole(UserRole.Administrator, UserRole.RegionalCoordinator)]
public sealed record GetGradeTemplateQuery(Modality Modality, string? RegionId, int Term, StudyPlan Plan = StudyPlan.Quarterly) : IQuery<GradeTemplateResponse>;

public sealed class GetGradeTemplateQueryHandler(GradeGroupResolver resolver, ICourseOfferingRepository offerings, IGradeWorkbook workbook)
    : IQueryHandler<GetGradeTemplateQuery, GradeTemplateResponse>
{
    public async Task<Result<GradeTemplateResponse>> HandleAsync(GetGradeTemplateQuery query, CancellationToken ct)
    {
        var groupResult = await resolver.ResolveAsync(query.Modality, query.RegionId, query.Plan, query.Term, requireRegion: true, ct);
        if (groupResult.IsFailure)
        {
            return Result.Failure<GradeTemplateResponse>(groupResult.Error);
        }

        var group = groupResult.Value;
        if (group.Subjects.Count == 0)
        {
            return Result.Failure<GradeTemplateResponse>(Error.Validation("GradeTemplate.NoSubjects", "No hay materias activas para este cuatrimestre/semestre."));
        }

        var book = await GradeBook.LoadAsync(group, offerings, new OfferingWorkset(offerings), ct);
        var model = new GradeTemplateModel(
            group.Period.Id, group.Period.Name, group.Modality, group.Plan, group.RegionKey, group.RegionLabel, group.Term, group.TermLabel,
            group.Subjects.Select(s => new GradeTemplateSubject(s.Id, s.Name)).ToList(),
            group.Students.Select(s => new GradeTemplateStudent(
                StudentKey(s.Matricula, s.EnrollmentNumber.Value), s.Profile.FullName.FullName,
                group.Subjects.Select(subject => book.Find(s.Id, subject.Id)?.Enrollment.Grade?.Value).ToList())).ToList());

        var bytes = workbook.BuildTemplate(model);
        var unit = group.Plan == StudyPlan.Semester ? "Semestre" : "Cuatrimestre";
        var regionSlug = group.Region is null ? AcademicLabels.ModalityName(group.Modality)
            : string.IsNullOrWhiteSpace(group.Region.Abbreviation) ? "Region" : group.Region.Abbreviation;
        return Result.Success(new GradeTemplateResponse($"Calificaciones_{unit}{group.Term}_{regionSlug}.xlsx", Convert.ToBase64String(bytes)));
    }

    /// <summary>Matrícula "amigable" si existe; si no (cuentas legado), el número de control.</summary>
    internal static string StudentKey(string? matricula, int enrollmentNumber) =>
        string.IsNullOrWhiteSpace(matricula) ? enrollmentNumber.ToString(CultureInfo.InvariantCulture) : matricula;
}

public sealed record GradeImportCell(string SubjectId, string SubjectName, string RawValue, decimal? Grade, bool IsAdjusted, bool IsChange);

public sealed record GradeImportRowError(string? SubjectName, string Code, string Message);

public sealed record GradeImportRow(
    int RowNumber, string Matricula, string FullName, string? StudentId,
    IReadOnlyList<GradeImportCell> Cells, IReadOnlyList<GradeImportRowError> Errors);

public sealed record GradeImportPreviewResponse(
    int TotalRows, int ToSave, int Adjusted, int Unchanged, int RowsWithErrors,
    IReadOnlyList<GradeImportRow> Rows, IReadOnlyList<GradeMatrixEntry> Entries);

/// <summary>
/// Importación por Excel, paso 1 de 2 (ADR-021): lee la plantilla y devuelve la vista previa — qué
/// se va a guardar, qué se ajusta a 7 (RN-25) y qué renglones tienen errores (matrícula
/// desconocida, valor no numérico, más de un decimal). No escribe nada. Celda vacía = sin cambio.
/// El paso 2 (confirmar) manda <see cref="GradeImportPreviewResponse.Entries"/> a
/// <see cref="SaveGradeMatrixCommand"/>, que vuelve a validar todo en el servidor.
/// </summary>
[RequireRole(UserRole.Administrator, UserRole.RegionalCoordinator)]
public sealed record PreviewGradeImportQuery(Modality Modality, string? RegionId, int Term, string FileName, Stream Content, StudyPlan Plan = StudyPlan.Quarterly)
    : IQuery<GradeImportPreviewResponse>;

public sealed class PreviewGradeImportQueryHandler(GradeGroupResolver resolver, ICourseOfferingRepository offerings, IGradeWorkbook workbook)
    : IQueryHandler<PreviewGradeImportQuery, GradeImportPreviewResponse>
{
    public async Task<Result<GradeImportPreviewResponse>> HandleAsync(PreviewGradeImportQuery query, CancellationToken ct)
    {
        var groupResult = await resolver.ResolveAsync(query.Modality, query.RegionId, query.Plan, query.Term, requireRegion: true, ct);
        if (groupResult.IsFailure)
        {
            return Result.Failure<GradeImportPreviewResponse>(groupResult.Error);
        }

        var group = groupResult.Value;
        var read = workbook.Read(query.Content, query.FileName);
        if (read.IsFailure)
        {
            return Result.Failure<GradeImportPreviewResponse>(read.Error);
        }

        var content = read.Value;
        var context = content.Context;
        if (context.Modality != group.Modality || context.Plan != group.Plan || context.RegionId != group.RegionKey || context.Term != group.Term)
        {
            return Result.Failure<GradeImportPreviewResponse>(Error.Validation(
                "GradeImport.WrongGroup",
                "Esta plantilla es de otro grupo (modalidad, región, plan o cuatrimestre/semestre distintos). Descarga la plantilla del grupo que tienes filtrado."));
        }

        if (context.PeriodId != group.Period.Id)
        {
            return Result.Failure<GradeImportPreviewResponse>(Error.Validation(
                "GradeImport.WrongPeriod", "Esta plantilla se generó en otro periodo. Descarga una plantilla nueva."));
        }

        var subjects = group.Subjects.ToDictionary(s => s.Id);
        var unknownSubject = context.SubjectIds.FirstOrDefault(id => !subjects.ContainsKey(id));
        if (unknownSubject is not null)
        {
            return Result.Failure<GradeImportPreviewResponse>(Error.Validation(
                "GradeImport.SubjectsChanged", "Las materias del grupo cambiaron desde que se generó esta plantilla. Descarga una plantilla nueva."));
        }

        var book = await GradeBook.LoadAsync(group, offerings, new OfferingWorkset(offerings), ct);
        var studentsByKey = new Dictionary<string, Domain.Identity.User>(StringComparer.OrdinalIgnoreCase);
        foreach (var student in group.Students)
        {
            studentsByKey.TryAdd(GetGradeTemplateQueryHandler.StudentKey(student.Matricula, student.EnrollmentNumber.Value), student);
            studentsByKey.TryAdd(student.EnrollmentNumber.Value.ToString(CultureInfo.InvariantCulture), student);
        }

        var rows = new List<GradeImportRow>();
        var entries = new List<GradeMatrixEntry>();
        int adjusted = 0, unchanged = 0;
        var seenStudents = new HashSet<string>();

        foreach (var row in content.Rows)
        {
            var errors = new List<GradeImportRowError>();
            var cells = new List<GradeImportCell>();
            var key = row.Matricula.Trim();

            if (!studentsByKey.TryGetValue(key, out var student))
            {
                errors.Add(new GradeImportRowError(null, "MATRICULA_DESCONOCIDA", $"La matrícula \"{key}\" no pertenece a este grupo."));
                rows.Add(new GradeImportRow(row.RowNumber, key, row.FullName, null, cells, errors));
                continue;
            }

            if (!seenStudents.Add(student.Id))
            {
                errors.Add(new GradeImportRowError(null, "MATRICULA_DUPLICADA", $"La matrícula \"{key}\" aparece más de una vez; se usa solo el primer renglón."));
                rows.Add(new GradeImportRow(row.RowNumber, key, row.FullName, student.Id, cells, errors));
                continue;
            }

            for (var i = 0; i < context.SubjectIds.Count; i++)
            {
                var subject = subjects[context.SubjectIds[i]];
                var raw = i < row.RawValues.Count ? row.RawValues[i]?.Trim() : null;
                if (string.IsNullOrEmpty(raw))
                {
                    continue; // celda vacía = sin cambio
                }

                if (!TryParseGrade(raw, out var value))
                {
                    errors.Add(new GradeImportRowError(subject.Name, "NO_NUMERICO", $"\"{raw}\" no es un número."));
                    continue;
                }

                var gradeResult = Grade.Create(value);
                if (gradeResult.IsFailure)
                {
                    var code = gradeResult.Error.Code == "Grade.TooManyDecimals" ? "MAS_DE_UN_DECIMAL" : "FUERA_DE_RANGO";
                    errors.Add(new GradeImportRowError(subject.Name, code, $"\"{raw}\": {gradeResult.Error.Message}"));
                    continue;
                }

                var grade = gradeResult.Value;
                var existing = book.Find(student.Id, subject.Id)?.Enrollment;
                // La plantilla imprime la calificación REGISTRADA (7.0 en una ajustada), no la capturada:
                // volver a subir ese mismo 7.0 no es un cambio y no debe pisar el valor original que se
                // conserva para auditoría (RN-25). Encontrado en la prueba de humo con API + Mongo reales.
                var sameAsPrinted = existing?.Grade is not null
                                    && existing.Grade.Value == grade.Value
                                    && (existing.Grade.CapturedValue == grade.CapturedValue || grade.CapturedValue == existing.Grade.Value);
                var isChange = !sameAsPrinted || existing!.NotPresented;
                cells.Add(new GradeImportCell(subject.Id, subject.Name, raw, grade.Value, grade.IsAdjusted, isChange));

                if (!isChange)
                {
                    unchanged++;
                    continue;
                }

                if (grade.IsAdjusted)
                {
                    adjusted++;
                }

                entries.Add(new GradeMatrixEntry(student.Id, subject.Id, grade.CapturedValue));
            }

            rows.Add(new GradeImportRow(row.RowNumber, key, student.Profile.FullName.FullName, student.Id, cells, errors));
        }

        return Result.Success(new GradeImportPreviewResponse(
            rows.Count, entries.Count, adjusted, unchanged, rows.Count(r => r.Errors.Count > 0), rows, entries));
    }

    /// <summary>Acepta punto o coma decimal ("8.5" / "8,5"); los números de Excel llegan con punto (cultura invariante).</summary>
    internal static bool TryParseGrade(string raw, out decimal value) =>
        decimal.TryParse(raw.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
}
