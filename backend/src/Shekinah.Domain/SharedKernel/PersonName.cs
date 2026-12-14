using System.Text;
using System.Text.RegularExpressions;
using Shekinah.Domain.Common;

namespace Shekinah.Domain.SharedKernel;

public sealed record PersonName
{
    /// <summary>One name word: letters (accents, ñ and ü included), optionally joined by a hyphen
    /// or an apostrophe (Ana-María, O'Connor). No digits, dots or other symbols.</summary>
    private static readonly Regex WordPattern = new(@"^\p{L}+(?:['’-]\p{L}+)*$", RegexOptions.CultureInvariant);

    /// <summary>Single-letter Spanish connectors allowed inside a full name ("Pérez y Gómez").</summary>
    private static readonly HashSet<string> SingleLetterConnectors = new(StringComparer.OrdinalIgnoreCase) { "y", "e" };

    public string FullName { get; }

    private PersonName(string fullName) => FullName = fullName;

    /// <summary>
    /// Lenient factory: trims, collapses spaces and checks 3–200 characters. Used to rehydrate
    /// stored records, imports, the migrator and admin screens, so existing short names still load.
    /// </summary>
    public static Result<PersonName> Create(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return Result.Failure<PersonName>(Error.Validation("PersonName.Empty", "El nombre completo es requerido."));
        }

        var trimmed = Normalize(fullName);

        if (trimmed.Length is < 3 or > 200)
        {
            return Result.Failure<PersonName>(Error.Validation("PersonName.Length", "El nombre debe tener entre 3 y 200 caracteres."));
        }

        return Result.Success(new PersonName(trimmed));
    }

    /// <summary>
    /// RN-35 (ADR-043): strict factory for a name typed by the applicant in the public admission
    /// form. On top of <see cref="Create"/>, it requires at least two words (name and surname), each
    /// word made only of letters, hyphens or apostrophes and with at least two letters (except the
    /// connectors "y"/"e"). Rejects "Dul", "Dulce", "Dulce P." or "J. Pérez".
    /// </summary>
    public static Result<PersonName> CreateFull(string? fullName)
    {
        var basic = Create(fullName);
        if (basic.IsFailure) return basic;

        var words = basic.Value.FullName.Split(' ');

        if (words.Any(word => !WordPattern.IsMatch(word)))
        {
            return Result.Failure<PersonName>(Error.Validation(
                "PersonName.InvalidCharacters",
                "El nombre solo puede tener letras, espacios, guiones o apóstrofos."));
        }

        var nameWords = words.Where(word => !SingleLetterConnectors.Contains(word)).ToArray();
        if (nameWords.Length < 2 || nameWords.Any(word => word.Count(char.IsLetter) < 2))
        {
            return Result.Failure<PersonName>(Error.Validation(
                "PersonName.Incomplete",
                "Escribe tu nombre completo: nombre(s) y apellido(s), sin abreviaturas (ej. Dulce María Pérez)."));
        }

        return basic;
    }

    private static string Normalize(string fullName)
    {
        var composed = fullName.Normalize(NormalizationForm.FormC);
        return string.Join(' ', composed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public override string ToString() => FullName;
}
