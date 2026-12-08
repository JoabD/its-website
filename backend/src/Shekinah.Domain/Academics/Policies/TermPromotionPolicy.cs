using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;

namespace Shekinah.Domain.Academics.Policies;

/// <summary>
/// RN-32 (ADR-021, reemplaza la parte de promoción de RN-14): "Promover" es la ÚNICA vía para subir
/// de cuatrimestre/semestre — abrir un periodo ya no promueve a nadie. La orquestación transaccional
/// (calificar "no presentó", congelar boletas, promover, inscribir en el siguiente término) vive en
/// Application (PromoteGroupCommandHandler); esta política pura solo aplica la promoción a una lista.
/// </summary>
public static class TermPromotionPolicy
{
    /// <summary>
    /// Aplica la promoción a la lista de alumnos activos entregada por el handler (ya filtrada por
    /// "con inscripciones en el periodo que se cierra"). Devuelve los resultados individuales para
    /// que el handler decida cómo abortar la transacción si alguno falla.
    /// </summary>
    public static IReadOnlyList<Result> PromoteAll(IEnumerable<User> activeStudentsInClosingPeriod, Common.IClock clock) =>
        activeStudentsInClosingPeriod.Select(student => student.PromoteTerm(clock)).ToList();
}
