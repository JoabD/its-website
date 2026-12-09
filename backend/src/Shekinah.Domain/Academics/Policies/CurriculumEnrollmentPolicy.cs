using Shekinah.Domain.Catalog;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Domain.Academics.Policies;

/// <summary>
/// RN-31 (ADR-021): inscripción automática al currículo. Un alumno activo, con región, con plan
/// Cuatrimestral o Semestral y sin egresar, debe estar inscrito en TODAS las materias activas de su
/// plan + cuatrimestre/semestre actual (una oferta por periodo/materia/región, RN-22). Los
/// diplomados quedan fuera de este flujo (fuera de alcance del rediseño). La orquestación (crear
/// ofertas pendientes e inscribir) vive en Application, <c>CurriculumEnrollmentService</c>.
/// </summary>
public static class CurriculumEnrollmentPolicy
{
    public static bool IsCandidate(User student) =>
        student.Role == UserRole.Student
        && student.Status == UserStatus.Active
        && student.Region is not null
        && student.Modality is Modality.Online or Modality.Onsite
        && student.Academic is { IsGraduated: false };

    /// <summary>Materias del currículo que le corresponden al alumno en su término actual.</summary>
    public static IReadOnlyList<Subject> SubjectsFor(User student, IEnumerable<Subject> subjects) =>
        !IsCandidate(student)
            ? []
            : subjects.Where(s => s.IsActive
                                  && s.ProgramType == ProgramType.Quarterly
                                  && s.Plan == student.Academic!.Plan
                                  && s.TermNumber?.Value == student.Academic.CurrentTerm.Value)
                .OrderBy(s => s.DisplayOrder)
                .ToList();

    /// <summary>Modalidad → plan de estudios (ADR-021): Virtual = Cuatrimestral, Presencial = Semestral.</summary>
    public static StudyPlan? PlanFor(Modality modality) => modality switch
    {
        Modality.Online => StudyPlan.Quarterly,
        Modality.Onsite => StudyPlan.Semester,
        _ => null,
    };
}
