using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.Academics;

/// <summary>Etiquetas en español para pantallas y documentos (un solo lugar, para que la boleta, el
/// Kardex y la constancia digan exactamente lo mismo).</summary>
public static class AcademicLabels
{
    private static readonly string[] Ordinals = ["Primer", "Segundo", "Tercer", "Cuarto", "Quinto", "Sexto"];

    public static string TermUnit(StudyPlan plan) => plan == StudyPlan.Semester ? "semestre" : "cuatrimestre";

    /// <summary>"Primer cuatrimestre", "Tercer semestre", "Egresado".</summary>
    public static string Term(StudyPlan plan, int term) =>
        term is >= 1 and <= 6 ? $"{Ordinals[term - 1]} {TermUnit(plan)}" : "Egresado";

    public static string PlanName(StudyPlan plan) => plan == StudyPlan.Semester ? "Semestral" : "Cuatrimestral";

    public static string ModalityName(Modality? modality) => modality switch
    {
        Modality.Online => "Virtual",
        Modality.Onsite => "Presencial",
        Modality.Diploma => "Diplomado",
        _ => "N/D",
    };
}
