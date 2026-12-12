namespace Shekinah.Infrastructure.Documents;

/// <summary>
/// ADR-037: institutional text printed on the official Kardex (certificate format) and the diploma.
/// Bound from <c>Documents:Institution</c> so the signatories, the association's registration and
/// the place of issue can change without touching code (env vars: Documents__Institution__DirectorName, …).
/// ADR-039: the defaults are the exact text of the client's printed originals (appsettings repeats them).
/// An empty signatory name prints only the signature line and the title.
/// </summary>
public sealed class InstitutionDocumentSettings
{
    public const string SectionName = "Documents:Institution";

    public string InstituteName { get; set; } = "Instituto Teologico Shekinah";

    public string ProgramName { get; set; } = "Formacion Teologica Integral";

    public string AssociationName { get; set; } = "Iglesia Cristiana Apostolica Pentecostés";

    /// <summary>Printed right after the association, e.g. "REG. CONST. SGAR/265/93".</summary>
    public string AssociationRegistration { get; set; } = "A.R. Reg. Const. SGAR /265/93";

    public string DirectorName { get; set; } = "David Gutierrez Torres";

    public string DirectorTitle { get; set; } = "Director";

    public string SecondSignatoryName { get; set; } = "Ap. Eli Roa Barreto";

    public string SecondSignatoryTitle { get; set; } = "Apostol Gral. I.C.A.P.";

    /// <summary>ADR-039: the diploma prints the signatories in another form than the certificate
    /// ("DAVID GUTIERREZ T." / "Director"); empty = use the certificate's value.</summary>
    public string DiplomaDirectorName { get; set; } = "David Gutierrez T.";

    public string DiplomaDirectorTitle { get; set; } = "Director";

    public string DiplomaSecondSignatoryName { get; set; } = "Eli Roa Barreto";

    public string DiplomaSecondSignatoryTitle { get; set; } = "Apostol Gral ICAP";

    /// <summary>"en la localidad de {IssuePlace} a los …" on the certificate.</summary>
    public string IssuePlace { get; set; } = "Zacapalco Mpio. de Tepalcingo Morelos";
}
