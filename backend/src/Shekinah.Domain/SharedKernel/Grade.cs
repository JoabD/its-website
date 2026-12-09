using Shekinah.Domain.Common;

namespace Shekinah.Domain.SharedKernel;

/// <summary>
/// Calificación de una materia (RN-16, reescrita por RN-25/RN-26 — ADR-021).
///
/// RN-25: acepta decimales de 0.0 a 10.0 con a lo sumo un decimal. Cualquier valor capturado por
/// debajo de <see cref="Floor"/> (7) se guarda como 7; el valor original queda en
/// <see cref="CapturedValue"/> solo para auditoría — nunca se imprime en documentos.
/// RN-26: ya no existe "aprobada/reprobada": una materia está calificada o pendiente.
/// </summary>
public sealed record Grade
{
    /// <summary>Mínimo que se guarda (RN-25). No es un "mínimo aprobatorio": no hay reprobación (RN-26).</summary>
    public const decimal Floor = 7m;

    public const decimal Max = 10m;

    /// <summary>Valor oficial (el que cuenta para promedios y documentos).</summary>
    public decimal Value { get; }

    /// <summary>Lo que realmente se capturó. Igual a <see cref="Value"/> salvo cuando se ajustó a 7.</summary>
    public decimal CapturedValue { get; }

    /// <summary>True si el valor capturado era menor a 7 y se guardó como 7 (marca "ajustada" en la UI).</summary>
    public bool IsAdjusted => CapturedValue < Value;

    private Grade(decimal value, decimal capturedValue)
    {
        Value = value;
        CapturedValue = capturedValue;
    }

    /// <summary>RN-25: valida rango y un decimal como máximo; aplica el piso de 7.</summary>
    public static Result<Grade> Create(decimal captured)
    {
        if (captured is < 0m or > Max)
        {
            return Result.Failure<Grade>(Error.Validation("Grade.OutOfRange", "La calificación debe estar entre 0 y 10."));
        }

        if (decimal.Round(captured, 1) != captured)
        {
            return Result.Failure<Grade>(Error.Validation("Grade.TooManyDecimals", "La calificación admite a lo sumo un decimal (por ejemplo 8.5)."));
        }

        var normalized = decimal.Round(captured, 1);
        return Result.Success(new Grade(Math.Max(normalized, Floor), normalized));
    }

    /// <summary>RN-27: materia sin calificación al promover — se registra como 7 ("no presentó").</summary>
    public static Grade NotPresentedDefault() => new(Floor, Floor);

    /// <summary>Reconstrucción desde persistencia: no re-valida (los datos ya pasaron por <see cref="Create"/> o por la migración M007).</summary>
    public static Grade Rehydrate(decimal value, decimal? capturedValue) => new(value, capturedValue ?? value);

    public override string ToString() => Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
}
