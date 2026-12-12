using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Shekinah.Application.Abstractions;

namespace Shekinah.Infrastructure.Documents;

/// <summary>
/// ADR-037/ADR-039: the two end-of-program documents, reproducing the client's printed originals
/// (scans in the project thread) element by element — same layout, positions, typefaces and wording.
/// The only intended difference is the logo: the current Shekinah logo replaces the old round shield.
/// Every block is placed at the coordinates measured on the 200 dpi scans (1 px = 0.36 pt), so the
/// page does not reflow; only the subjects box scales its content down if a plan has more subjects.
/// <list type="bullet">
/// <item>Official Kardex = "certificado de estudios" (letter, portrait, Montserrat).</item>
/// <item>Diploma (letter, landscape): black frame and panel with the logo in gold, Tinos/Noticia Text,
/// the name in Pinyon Script, gold rules and gold date (the original's round seal between the signatures was dropped on request).</item>
/// </list>
/// The originals carry no QR, so neither do these; the folio is still registered as an
/// <c>IssuedDocument</c> and printed in the PDF metadata. Institutional text comes from
/// <see cref="InstitutionDocumentSettings"/>.
/// </summary>
public sealed partial class AcademicDocumentPdfGenerator
{
    private const string CertificateFont = "Montserrat";
    private const string DiplomaSerif = "Tinos";
    private const string DiplomaText = "Noticia Text";
    private const string ScriptFontFamily = "Pinyon Script";
    private const string AverageFont = "Arimo";

    private static readonly byte[] WatermarkBytes = LoadResource("shekina-logo-watermark.png");
    private static readonly byte[] GoldLogoBytes = LoadResource("shekina-logo-gold.png");
    private static readonly Color PrintBlack = Color.FromHex("#141414");
    private static readonly Color DiplomaGold = Color.FromHex("#c6a651");
    private static readonly Color AverageGray = Color.FromHex("#6e6f68");
    private static readonly CultureInfo SpanishMexico = CultureInfo.GetCultureInfo("es-MX");

    public byte[] GenerateStudiesCertificate(StudiesCertificatePdfModel model) => ComposeStudiesCertificate(model).GeneratePdf();

    public byte[] GenerateDiploma(DiplomaPdfModel model) => ComposeDiploma(model).GeneratePdf();

    /// <summary>Absolute placement: a layer padded to (x, y) with a fixed width (and optional height).</summary>
    private static void Place(LayersDescriptor layers, float x, float y, float width, Action<IContainer> content, float? height = null)
    {
        var box = layers.Layer().PaddingLeft(x).PaddingTop(y).Width(width);
        content(height is { } h ? box.Height(h) : box);
    }

    // ------------------------------------------------------------------------------------------
    // Certificado de estudios (Kardex oficial)
    // ------------------------------------------------------------------------------------------

    internal Document ComposeStudiesCertificate(StudiesCertificatePdfModel model) =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Margin(0);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(x => x.FontFamily(CertificateFont).FontSize(10.6f).FontColor(PrintBlack).LineHeight(1.25f));
            page.Content().Layers(layers =>
            {
                layers.PrimaryLayer().Height(792);

                // Marca de agua: el logo actual en dorado muy tenue, al centro de la hoja.
                Place(layers, 34, 137, 540, c => c.Image(WatermarkBytes).FitArea(), 540);

                // Logo (esquina superior izquierda).
                Place(layers, 32, 35.5f, 130, c => c.Image(LogoBytes).FitArea(), 130);

                // Título.
                Place(layers, 196, 47, 342, c => c.AlignCenter().Text(Upper(_institution.InstituteName)).FontSize(17.6f).Bold());

                // Texto de certificación.
                Place(layers, 203, 82.5f, 352.5f, c => c.Text(text =>
                {
                    text.DefaultTextStyle(x => x.FontSize(10.6f).LineHeight(1.37f));
                    text.Span("EL ");
                    text.Span($"C. {Upper(_institution.DirectorName)}").Bold();
                    text.Span($" {Upper(_institution.DirectorTitle)} DEL ");
                    text.Span($"{Upper(_institution.InstituteName)},").Bold();
                    text.Span(" BAJO LA COBERTURA DE LA ");
                    text.Span(Upper(_institution.AssociationName)).Bold();
                    if (!string.IsNullOrWhiteSpace(_institution.AssociationRegistration))
                    {
                        text.Span($" {Upper(_institution.AssociationRegistration)}");
                    }

                    text.Span(",  ");
                    text.Span("C E R T I F I C A,").Bold().LetterSpacing(0.12f);
                    text.Span("  SEGÚN CONSTANCIAS QUE EXISTEN EN EL ARCHIVO ESCOLAR DE ESTE INSTITUTO, QUE EL ALUMNO(A):");
                }));

                // Nombre del alumno.
                Place(layers, 203, 185.5f, 350, c => c.AlignCenter().Text(Upper(model.Student.FullName)).Bold());

                // Plan de estudios y periodo.
                Place(layers, 203, 214.5f, 350, c => c.Text(text =>
                {
                    text.DefaultTextStyle(x => x.FontSize(10.6f).LineHeight(1.37f));
                    text.Span("CURSO SATISFACTORIAMENTE LAS ASIGNATURAS QUE INTEGRAN EL PLAN DE ESTUDIOS ");
                    var period = string.IsNullOrWhiteSpace(model.StudyPeriod) ? $"GENERACIÓN {model.Generation}" : model.StudyPeriod;
                    text.Span($"{Upper(_institution.ProgramName)} MODALIDAD {Upper(model.ModalityLabel)} {period}.").Bold();
                }));

                // Fotografía (óvalo) y firma del alumno.
                Place(layers, 31.7f, 237.6f, 99.7f, c => c.Svg(
                    """<svg xmlns="http://www.w3.org/2000/svg" width="100" height="141" viewBox="0 0 100 141"><ellipse cx="50" cy="70.5" rx="49.4" ry="69.9" fill="none" stroke="#d9d9d9" stroke-width="0.8"/></svg>"""), 141);
                Place(layers, 110, 495, 1, c => c.Background(PrintBlack), 148);
                Place(layers, 118, 529, 14, c => c.AlignCenter().RotateLeft().Text("FIRMA DEL ALUMNO").FontSize(8.6f).Bold(), 97);

                // Recuadro de materias.
                Place(layers, 169.2f, 277.6f, 417.6f, c => c.Layers(box =>
                {
                    box.Layer().Svg(SubjectsBoxSvg());
                    box.PrimaryLayer().PaddingTop(1).PaddingLeft(14.8f).PaddingRight(12).PaddingBottom(12).Column(col =>
                    {
                        col.Item().PaddingRight(31.4f).AlignCenter().Text("MATERIAS").Bold();
                        col.Item().PaddingTop(7.5f).ScaleToFit().Row(cols =>
                        {
                            var terms = model.Terms.Select((t, i) => (Label: CertificateTermLabel(t, i + 1), Term: t)).ToList();
                            cols.ConstantItem(200).Element(x => CertificateTermColumn(x, terms.Take(4).ToList()));
                            cols.ConstantItem(8);
                            cols.RelativeItem().Element(x => CertificateTermColumn(x, terms.Skip(4).ToList()));
                        });
                    });
                    // "PROMEDIO 9.4" en gris, en la columna derecha (como en el original).
                    box.Layer().PaddingTop(248.4f).PaddingLeft(222).Width(120).AlignCenter()
                        .Text($"PROMEDIO {(model.GeneralAverage is null ? "—" : FormatGrade(model.GeneralAverage.Value))}")
                        .FontFamily(AverageFont).FontSize(11.2f).FontColor(AverageGray);
                }), 386.2f);

                // Leyenda de expedición.
                Place(layers, 182.5f, 670, 402, c => c.Text(text =>
                {
                    text.DefaultTextStyle(x => x.FontSize(8.7f).LineHeight(1.56f).LetterSpacing(-0.01f));
                    text.Span("Se expide el presente ");
                    text.Span("CERTIFICADO").Bold();
                    text.Span($" que ampara {model.SubjectsCovered} materias de un total de {model.SubjectsInPlan} materias que integran el plan de estudios");
                    if (!string.IsNullOrWhiteSpace(_institution.IssuePlace))
                    {
                        text.Span($", en la localidad de {_institution.IssuePlace.Trim()}");
                    }

                    text.Span($" {DateInWords(model.IssuedAtUtc)}.");
                }));

                // Firmas.
                Place(layers, 157.7f, 736.2f, 153.3f, c => c.Background(PrintBlack), 0.8f);
                Place(layers, 398, 738, 148, c => c.Background(PrintBlack), 0.8f);
                Place(layers, 234.4f - 110, 737, 220, c => CertificateSignature(c, _institution.DirectorName, _institution.DirectorTitle));
                Place(layers, 471 - 110, 738.8f, 220, c => CertificateSignature(c, _institution.SecondSignatoryName, _institution.SecondSignatoryTitle));
            });
        })).WithMetadata(Metadata($"Kardex oficial — Certificado de estudios {model.Folio}"));

    private static void CertificateSignature(IContainer container, string name, string title) =>
        container.Column(col =>
        {
            col.Item().PaddingTop(4).AlignCenter().Text(string.IsNullOrWhiteSpace(name) ? " " : Upper(name)).FontSize(11.2f).Bold().LineHeight(1.2f);
            col.Item().AlignCenter().Text(string.IsNullOrWhiteSpace(title) ? " " : Upper(title)).FontSize(11.2f).Bold().LineHeight(1.2f);
        });

    /// <summary>Rounded box as on the original: thin top/bottom, heavier sides.</summary>
    private static string SubjectsBoxSvg() =>
        """
        <svg xmlns="http://www.w3.org/2000/svg" width="417.6" height="386.2" viewBox="0 0 417.6 386.2">
          <rect x="1.4" y="0.6" width="414.8" height="384.6" rx="11" ry="11" fill="none" stroke="#141414" stroke-width="0.9"/>
          <line x1="1.4" y1="11" x2="1.4" y2="375" stroke="#141414" stroke-width="2.6"/>
          <line x1="416.2" y1="11" x2="416.2" y2="375" stroke="#141414" stroke-width="2.6"/>
        </svg>
        """;

    /// <summary>"1ER SEMESTRE", "2DO CUATRIMESTRE"… — the unit comes from the student's own plan.</summary>
    private static string CertificateTermLabel(AcademicPdfTerm term, int number)
    {
        var unit = term.TermLabel.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "semestre";
        var ordinal = number switch { 1 => "1ER", 2 => "2DO", 3 => "3ER", 4 => "4TO", 5 => "5TO", 6 => "6TO", _ => $"{number}°" };
        return $"{ordinal} {Upper(unit)}";
    }

    private static void CertificateTermColumn(IContainer container, IReadOnlyList<(string Label, AcademicPdfTerm Term)> terms) =>
        container.Column(col =>
        {
            for (var i = 0; i < terms.Count; i++)
            {
                var (label, term) = terms[i];
                col.Item().PaddingTop(i == 0 ? 0 : 12.6f).Column(block =>
                {
                    block.Item().Text(label).FontSize(9.6f).LineHeight(1.35f);
                    foreach (var line in term.Lines)
                    {
                        block.Item().Text(line.SubjectName).FontSize(9.6f).LineHeight(1.35f);
                    }
                });
            }
        });

    // ------------------------------------------------------------------------------------------
    // Diploma
    // ------------------------------------------------------------------------------------------

    internal Document ComposeDiploma(DiplomaPdfModel model) =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.Letter.Landscape());
            page.Margin(0);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(x => x.FontFamily(DiplomaSerif).FontSize(19).FontColor(PrintBlack).LineHeight(1.15f));
            page.Background().Svg(DiplomaBackgroundSvg());
            page.Content().Layers(layers =>
            {
                layers.PrimaryLayer().Height(612);

                // Logo actual en dorado sobre el panel negro (en el original, el escudo redondo).
                Place(layers, 87, 113, 160, c => c.Image(GoldLogoBytes).FitArea(), 160);

                var center = 534f;
                Place(layers, center - 240, 48, 480, c => c.Column(head =>
                {
                    var name = Upper(_institution.InstituteName);
                    var split = name.LastIndexOf(' ');
                    head.Item().AlignCenter().Text(split > 0 ? name[..split] : name).FontSize(35.3f);
                    if (split > 0)
                    {
                        head.Item().AlignCenter().Text(name[(split + 1)..]).FontSize(35.3f).LineHeight(0.84f);
                    }
                }));
                Place(layers, center - 240, 142, 480, c => c.AlignCenter().Text("DIPLOMA").FontSize(54.4f).Bold());
                Place(layers, 541 - 150, 218, 300, c => c.AlignCenter().Text("OTORGADO A").FontFamily(DiplomaText).FontSize(18.6f).LetterSpacing(0.09f));

                // Nombre (caligráfico) y su filete dorado.
                Place(layers, 512.6f - 270, 265, 540, c => c.AlignCenter().Text(Title(model.StudentFullName)).FontFamily(ScriptFontFamily).FontSize(50).LineHeight(1));
                Place(layers, 338, 305.4f, 385.6f, c => c.Background(DiplomaGold), 1.6f);

                // Texto del programa: mismos cortes de línea que el original.
                Place(layers, 531 - 215, 340, 430, c => c.Column(body =>
                {
                    body.Item().AlignCenter().Text(text =>
                    {
                        text.AlignCenter();
                        text.DefaultTextStyle(x => x.FontFamily(DiplomaText).FontSize(16.5f).LineHeight(1.3f).LetterSpacing(0.045f));
                        text.Span("Por haber completado satisfactoriamente su ");
                        text.Span($"{_institution.ProgramName.Trim()} Modalidad {model.ModalityLabel}").Bold();
                        text.Span(" y ser parte de la generacion");
                    });
                    body.Item().AlignCenter().Text(model.Generation).FontFamily(DiplomaText).FontSize(16.5f).LineHeight(1.3f).LetterSpacing(0.045f);
                }));

                // Firmas y fecha (sin el sello circular del original entre las firmas, a pedido del cliente).
                Place(layers, 273.6f, 494.2f, 183.4f, c => c.Background(DiplomaGold), 1.6f);
                Place(layers, 554.4f, 494.2f, 173.9f, c => c.Background(DiplomaGold), 1.6f);
                Place(layers, 367 - 130, 495.8f, 260, c => DiplomaSignature(c,
                    First(_institution.DiplomaDirectorName, _institution.DirectorName), First(_institution.DiplomaDirectorTitle, _institution.DirectorTitle)));
                Place(layers, 639 - 130, 495.8f, 260, c => DiplomaSignature(c,
                    First(_institution.DiplomaSecondSignatoryName, _institution.SecondSignatoryName),
                    First(_institution.DiplomaSecondSignatoryTitle, _institution.SecondSignatoryTitle)));
                Place(layers, 638.6f - 120, 566.5f, 240, c => c.AlignCenter()
                    .Text(DiplomaDate(model.IssuedAtUtc)).FontFamily(DiplomaText).FontSize(18.4f).Bold().FontColor(DiplomaGold));
            });
        })).WithMetadata(Metadata($"Diploma {model.Folio}"));

    private static void DiplomaSignature(IContainer container, string name, string title) =>
        container.Column(col =>
        {
            col.Item().PaddingTop(5.5f).AlignCenter().Text(string.IsNullOrWhiteSpace(name) ? " " : Upper(name)).FontSize(19).LetterSpacing(0.02f);
            col.Item().AlignCenter().Text(string.IsNullOrWhiteSpace(title) ? " " : title.Trim()).FontSize(18.2f);
        });

    /// <summary>The original's black frame (open on the right, ends cut on one diagonal) and black panel.</summary>
    private static string DiplomaBackgroundSvg() =>
        """
        <svg xmlns="http://www.w3.org/2000/svg" width="792" height="612" viewBox="0 0 792 612">
          <polygon points="2.2,4.3 302.3,4.3 294,35.3 30.2,35.3 30.2,578.9 147.2,578.9 138.8,610.2 2.2,610.2" fill="#232323"/>
          <polygon points="82.8,92.9 279.3,92.9 162.8,521.3 82.8,521.3" fill="#232323"/>
        </svg>
        """;

    private static string First(string preferred, string fallback) => string.IsNullOrWhiteSpace(preferred) ? fallback : preferred;

    private static string Upper(string text) => text.Trim().ToUpper(SpanishMexico);

    /// <summary>"GUTIERREZ CORTES JOAB" → "Gutierrez Cortes Joab" (the script face reads badly in capitals).</summary>
    private static string Title(string text) =>
        string.Join(' ', SpanishMexico.TextInfo.ToTitleCase(text.Trim().ToLower(SpanishMexico))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select((word, i) => i > 0 && Particles.Contains(word) ? word.ToLower(SpanishMexico) : word));

    private static readonly HashSet<string> Particles = new(StringComparer.OrdinalIgnoreCase) { "de", "del", "la", "las", "los", "y" };

    private static string CapitalMonth(int month) => Capitalize(MonthNames[month - 1]);

    /// <summary>"a los 27 días del mes de Enero del año 2026" (Mexico City time), as on the original.</summary>
    internal static string DateInWords(DateTime utc)
    {
        var local = ToMexicoTime(utc);
        var day = local.Day == 1 ? "al primer día" : $"a los {local.Day} días";
        return $"{day} del mes de {CapitalMonth(local.Month)} del año {local.Year}";
    }

    /// <summary>"27 de Enero de 2026" — the diploma's gold date.</summary>
    internal static string DiplomaDate(DateTime utc)
    {
        var local = ToMexicoTime(utc);
        return $"{local.Day} de {CapitalMonth(local.Month)} de {local.Year}";
    }
}
