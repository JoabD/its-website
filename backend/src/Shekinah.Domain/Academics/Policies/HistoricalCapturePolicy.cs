using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;

namespace Shekinah.Domain.Academics.Policies;

/// <summary>
/// RN-33 (ADR-024): "Captura histórica" — cuándo un administrador puede congelar a mano la boleta de
/// un cuatrimestre/semestre que el alumno cursó antes de que existiera el sistema. Procede solo si:
/// (1) el término es ANTERIOR al que cursa hoy (o cualquiera de 1..6 si ya es Egresado) — el término
/// en curso se cierra con "Promover", nunca a mano; (2) ese término todavía no tiene boleta — si ya
/// existe, lo que procede es una corrección (RN-29); (3) el término tiene materias en el plan del
/// alumno; (4) toda materia capturada pertenece a ese currículo. Las materias del currículo que se
/// dejen vacías se registran como 7 + "no presentó" (igual que RN-27). Función pura.
/// </summary>
public static class HistoricalCapturePolicy
{
    public static Result Check(
        AcademicState? academic, int term, bool reportCardExists,
        IReadOnlyCollection<string> curriculumSubjectIds, IReadOnlyCollection<string> capturedSubjectIds)
    {
        if (academic is null)
        {
            return Result.Failure(Error.Validation("HistoricalCapture.NotAStudent", "Solo un alumno tiene historial académico."));
        }

        if (term is < 1 or > OfficialKardexPolicy.TermsPerPlan)
        {
            return Result.Failure(Error.Validation("HistoricalCapture.InvalidTerm", "El cuatrimestre/semestre debe estar entre 1 y 6."));
        }

        if (!academic.IsGraduated && term >= academic.CurrentTerm.Value)
        {
            return Result.Failure(Error.Validation(
                "HistoricalCapture.NotAPastTerm",
                "Solo se capturan términos ANTERIORES al que cursa el alumno; el término en curso se cierra con \"Promover\"."));
        }

        if (reportCardExists)
        {
            return Result.Failure(Error.Conflict(
                "HistoricalCapture.AlreadyFrozen",
                "Ese término ya tiene boleta congelada. Para cambiar una calificación usa la corrección de boleta."));
        }

        if (curriculumSubjectIds.Count == 0)
        {
            return Result.Failure(Error.Validation(
                "HistoricalCapture.NoSubjects", "Ese término no tiene materias activas en el plan del alumno."));
        }

        if (capturedSubjectIds.Distinct().Count() != capturedSubjectIds.Count)
        {
            return Result.Failure(Error.Validation("HistoricalCapture.DuplicatedSubject", "Una materia aparece dos veces en la captura."));
        }

        var curriculum = curriculumSubjectIds.ToHashSet();
        if (capturedSubjectIds.Any(id => !curriculum.Contains(id)))
        {
            return Result.Failure(Error.Validation(
                "HistoricalCapture.SubjectNotInCurriculum", "Una de las materias capturadas no pertenece a ese término del plan del alumno."));
        }

        return Result.Success();
    }
}
