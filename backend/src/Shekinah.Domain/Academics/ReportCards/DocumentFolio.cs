namespace Shekinah.Domain.Academics.ReportCards;

/// <summary>
/// Folio único de un documento oficial (boleta, Kardex, constancia — RN-29/RN-30, ADR-023). Formato
/// legible para captura manual en la página de verificación: <c>ITS-{tipo}-{AAMM}-{6 caracteres}</c>,
/// p. ej. <c>ITS-B-2612-7K3F9Q</c>. El alfabeto omite 0/O/1/I para evitar errores al teclearlo. La
/// unicidad real la garantiza el índice único de Mongo sobre <c>folio</c>.
/// </summary>
public static class DocumentFolio
{
    private const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    public static string New(DocumentType type, DateTime utcNow)
    {
        Span<byte> bytes = stackalloc byte[6];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        var suffix = new char[6];
        for (var i = 0; i < suffix.Length; i++)
        {
            suffix[i] = Alphabet[bytes[i] % Alphabet.Length];
        }

        return $"ITS-{Prefix(type)}-{utcNow:yyMM}-{new string(suffix)}";
    }

    private static char Prefix(DocumentType type) => type switch
    {
        DocumentType.ReportCard => 'B',
        DocumentType.Kardex => 'K',
        DocumentType.EnrollmentCertificate => 'C',
        DocumentType.Diploma => 'D',
        _ => 'X',
    };
}

/// <summary>Tipos de documento oficial verificables por folio (ADR-023).</summary>
public enum DocumentType
{
    /// <summary>Boleta de calificaciones de un cuatrimestre/semestre congelado (RN-29).</summary>
    ReportCard,

    /// <summary>Kardex oficial completo (RN-30).</summary>
    Kardex,

    /// <summary>Constancia de estudios (RN-30, mientras el Kardex no está completo).</summary>
    EnrollmentCertificate,

    /// <summary>Diploma de conclusión del plan de estudios (ADR-037): mismo requisito que el Kardex oficial (RN-30).</summary>
    Diploma,
}
