using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using Shekinah.Application.Abstractions;
using Shekinah.Infrastructure.Documents;
using Shouldly;
using Xunit;

namespace Shekinah.Infrastructure.IntegrationTests;

/// <summary>
/// ADR-037: official Kardex in certificate format and diploma. Set SHK_PDF_SAMPLES to a folder to
/// also write the PDFs and PNG previews there (manual visual review; nothing is written by default).
/// </summary>
public sealed class EndOfProgramDocumentsTests
{
    // ADR-039: the defaults are the text of the client's originals (names included).
    private static readonly InstitutionDocumentSettings Institution = new();

    private static readonly DateTime Issued = new(2026, 1, 27, 18, 0, 0, DateTimeKind.Utc);

    private static StudiesCertificatePdfModel Certificate(string planLabel, string unit, int[] subjectsPerTerm)
    {
        var ordinals = new[] { "Primer", "Segundo", "Tercer", "Cuarto", "Quinto", "Sexto" };
        var subject = 0;
        var terms = subjectsPerTerm.Select((count, i) => new AcademicPdfTerm(
            $"{ordinals[i]} {unit}", "Periodo 2023",
            Enumerable.Range(0, count).Select(_ => new AcademicPdfLine(SubjectNames[subject++ % SubjectNames.Length], 9.4m, false)).ToList(), 9.4m)).ToList();
        var student = new AcademicPdfStudent("Alumno de Ejemplo Prueba", "ITS/P/01001", 1001, "Presencial", "Región 1", planLabel);
        return new StudiesCertificatePdfModel(
            "ITS-K-2601-ABC234", student, "Presencial", planLabel, "2023-2026", terms, subject, subject, 9.4m, Issued,
            "DE ENERO 2023 A ENERO 2026");
    }

    // Subject names of the kind printed on the original (lengths matter for the layout check).
    private static readonly string[] SubjectNames =
    [
        "Pentateuco", "Introducción A La Teología", "Métodos De Investigación", "Introducción Bíblica",
        "Libros Históricos 1", "Pneumatologia", "Historia Eclesiástica 1", "Homilética", "Extrac. Teología De La Educación Cristiana",
        "Libros Históricos 2", "Evangelios Sinópticos", "Hechos De Los Apóstoles", "Historia Eclesiástica 2",
        "Liderazgo Integral", "Libros Sapienciales", "Hermenéutica", "Eclesiologia",
        "Teología Propia", "Profetas Mayores", "Sermón Expositivo", "Griego 1", "Extrac. Gramatica Española",
        "Griego 2", "Periodo Intertestamentario", "Consejería Pastoral", "Apologética",
        "Teología Sistemática", "Ética Cristiana",
    ];

    [Fact(DisplayName = "ADR_037_Kardex_oficial_en_formato_certificado_semestral_y_cuatrimestral_cabe_en_una_hoja")]
    public void Certificado_una_hoja()
    {
        var pdf = new AcademicDocumentPdfGenerator("https://example.test/verificar", Institution);

        var semester = Certificate("Semestral", "semestre", [4, 5, 4, 4, 5, 4]);
        var quarterly = Certificate("Cuatrimestral", "cuatrimestre", [5, 5, 5, 5, 5, 3]);

        foreach (var model in new[] { semester, quarterly })
        {
            var document = pdf.ComposeStudiesCertificate(model);
            var bytes = document.GeneratePdf();
            Encoding.ASCII.GetString(bytes, 0, 5).ShouldBe("%PDF-");
            Save(document, $"kardex-{model.PlanLabel.ToLowerInvariant()}");
        }

        pdf.ComposeStudiesCertificate(semester).GenerateImages(new ImageGenerationSettings { RasterDpi = 20 }).Count().ShouldBe(1);
        pdf.ComposeStudiesCertificate(quarterly).GenerateImages(new ImageGenerationSettings { RasterDpi = 20 }).Count().ShouldBe(1);
    }

    [Fact(DisplayName = "ADR_037_Diploma_se_genera_en_una_hoja_horizontal")]
    public void Diploma_una_hoja()
    {
        var pdf = new AcademicDocumentPdfGenerator("https://example.test/verificar", Institution);
        var document = pdf.ComposeDiploma(new DiplomaPdfModel(
            "ITS-D-2601-ABC234", "ALUMNO DE EJEMPLO PRUEBA", "ITS/P/01001", "Presencial", "Semestral", "2023-2026", Issued));

        Save(document, "diploma");
        Encoding.ASCII.GetString(document.GeneratePdf(), 0, 5).ShouldBe("%PDF-");
        document.GenerateImages(new ImageGenerationSettings { RasterDpi = 20 }).Count().ShouldBe(1);
    }

    [Fact(DisplayName = "ADR_037_Fecha_de_expedicion_en_palabras")]
    public void Fecha_en_palabras()
    {
        AcademicDocumentPdfGenerator.DateInWords(Issued).ShouldBe("a los 27 días del mes de Enero del año 2026");
        AcademicDocumentPdfGenerator.DiplomaDate(Issued).ShouldBe("27 de Enero de 2026");
        AcademicDocumentPdfGenerator.DateInWords(new DateTime(2026, 3, 1, 18, 0, 0, DateTimeKind.Utc)).ShouldBe("al primer día del mes de Marzo del año 2026");
    }

    private static void Save(IDocument document, string name)
    {
        var folder = Environment.GetEnvironmentVariable("SHK_PDF_SAMPLES");
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        Directory.CreateDirectory(folder);
        document.GeneratePdf(Path.Combine(folder, name + ".pdf"));
        var page = 0;
        foreach (var image in document.GenerateImages(new ImageGenerationSettings { RasterDpi = 200 }))
        {
            File.WriteAllBytes(Path.Combine(folder, $"{name}-{++page}.png"), image);
        }
    }
}
