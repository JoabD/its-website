using System.Text;
using MongoDB.Bson;
using Shekinah.Application.Abstractions;
using Shekinah.Domain.SharedKernel;
using Shekinah.Infrastructure.Documents;
using Shekinah.Infrastructure.Persistence.Migrations;
using Shekinah.Infrastructure.Spreadsheets;
using Shouldly;
using Xunit;

namespace Shekinah.Infrastructure.IntegrationTests;

/// <summary>
/// ADR-021/ADR-023: piezas de Infrastructure del rediseño que NO necesitan Mongo ni Docker
/// (conversión de M007 sobre BsonDocument en memoria, plantilla Excel ida y vuelta, PDF).
/// </summary>
public class GradesRedesignInfrastructureTests
{
    [Fact(DisplayName = "M007_convierte_enteros_a_decimal_sube_menores_a_7_y_es_idempotente")]
    public void M007_Conversion()
    {
        var offering = new BsonDocument
        {
            ["enrollments"] = new BsonArray
            {
                new BsonDocument { ["studentId"] = "a", ["grade"] = 5 },
                new BsonDocument { ["studentId"] = "b", ["grade"] = 8 },
                new BsonDocument { ["studentId"] = "c", ["grade"] = BsonNull.Value },
            },
        };

        M007_GradesToDecimal.ConvertEnrollments(offering).ShouldBeTrue();

        var e = offering["enrollments"].AsBsonArray.Select(v => v.AsBsonDocument).ToList();
        e[0]["grade"].AsDecimal.ShouldBe(7m);
        e[0]["capturedValue"].AsDecimal.ShouldBe(5m);
        e[1]["grade"].BsonType.ShouldBe(BsonType.Decimal128);
        e[1]["grade"].AsDecimal.ShouldBe(8m);
        e[1]["capturedValue"].AsDecimal.ShouldBe(8m);
        e[2]["grade"].IsBsonNull.ShouldBeTrue();
        e.ShouldAllBe(x => x["notPresented"] == false);

        M007_GradesToDecimal.ConvertEnrollments(offering).ShouldBeFalse(); // segunda corrida: sin cambios
    }

    [Fact(DisplayName = "Plantilla_Excel_ida_y_vuelta_conserva_contexto_oculto_y_valores")]
    public void Plantilla_ida_y_vuelta()
    {
        var workbook = new GradeWorkbook();
        var bytes = workbook.BuildTemplate(new GradeTemplateModel(
            "p1", "Sep–Dic 2026", Modality.Onsite, StudyPlan.Quarterly, "r1", "Cuautla", 1, "Primer cuatrimestre",
            [new GradeTemplateSubject("s1", "Pentateuco"), new GradeTemplateSubject("s2", "Hermenéutica")],
            [new GradeTemplateStudent("ITS/V/01001", "Ana Pérez", [8.5m, null]), new GradeTemplateStudent("ITS/V/01002", "Beto Ruiz", [null, null])]));

        var read = workbook.Read(new MemoryStream(bytes), "plantilla.xlsx");

        read.IsSuccess.ShouldBeTrue();
        // ADR-026: el plan viaja en la hoja oculta — Presencial + Cuatrimestral no se confunde con Semestral.
        read.Value.Context.ShouldBe(new GradeWorkbookContext("p1", Modality.Onsite, "r1", 1, read.Value.Context.SubjectIds, StudyPlan.Quarterly));
        read.Value.Context.SubjectIds.ShouldBe(["s1", "s2"]);
        read.Value.Rows.Count.ShouldBe(2);
        read.Value.Rows[0].Matricula.ShouldBe("ITS/V/01001");
        read.Value.Rows[0].RawValues.ShouldBe(["8.5", null]);
        read.Value.Rows[1].RawValues.ShouldBe([null, null]);
    }

    [Fact(DisplayName = "Plantilla_Excel_rechaza_archivo_que_no_genero_el_sistema")]
    public void Plantilla_ajena()
    {
        new GradeWorkbook().Read(new MemoryStream(Encoding.UTF8.GetBytes("hola")), "otra.xlsx").Error.Code.ShouldBe("GradeImport.InvalidTemplate");
        new GradeWorkbook().Read(Stream.Null, "otra.csv").Error.Code.ShouldBe("GradeImport.InvalidTemplate");
    }

    [Fact(DisplayName = "PDF_boleta_kardex_y_constancia_se_generan_con_fuente_y_QR")]
    public void Pdfs_se_generan()
    {
        var pdf = new AcademicDocumentPdfGenerator("https://example.test/verificar");
        var student = new AcademicPdfStudent("Ana Pérez", "ITS/V/01001", 1001, "Virtual", "Cuautla", "Cuatrimestral");
        var lines = new List<AcademicPdfLine> { new("Pentateuco", 9.2m, false), new("Hermenéutica", 7m, true) };
        var issued = new DateTime(2026, 12, 15, 18, 0, 0, DateTimeKind.Utc);

        var card = pdf.GenerateReportCard(new ReportCardPdfModel("ITS-B-2612-ABC234", 1, null, student, "Primer cuatrimestre", "Sep–Dic 2026", lines, 8.1m, issued));
        var bulk = pdf.GenerateReportCards([
            new ReportCardPdfModel("ITS-B-2612-ABC234", 1, null, student, "Primer cuatrimestre", "Sep–Dic 2026", lines, 8.1m, issued),
            new ReportCardPdfModel("ITS-B-2612-ABC235", 2, issued, student, "Primer cuatrimestre", "Sep–Dic 2026", lines, 8.1m, issued),
        ]);
        var kardex = pdf.GenerateKardex(new KardexPdfModel(
            "ITS-K-2612-ABC236", student, true,
            Enumerable.Range(1, 6).Select(t => new AcademicPdfTerm($"Término {t}", "Sep–Dic 2026", lines, 8.1m)).ToList(), 8.1m, issued));
        var certificate = pdf.GenerateEnrollmentCertificate(new EnrollmentCertificatePdfModel(
            "ITS-C-2612-ABC237", student, "Segundo cuatrimestre", "Ene–Abr 2027", [new AcademicPdfTerm("Primer cuatrimestre", "Sep–Dic 2026", lines, 8.1m)], 8.1m, issued));

        foreach (var bytes in new[] { card, bulk, kardex, certificate })
        {
            Encoding.ASCII.GetString(bytes, 0, 5).ShouldBe("%PDF-");
        }

        bulk.Length.ShouldBeGreaterThan(card.Length);
    }

    [Fact(DisplayName = "PDF_boleta_y_kardex_con_captura_historica_RN_33")]
    public void Pdfs_captura_historica()
    {
        var pdf = new AcademicDocumentPdfGenerator("https://example.test/verificar");
        var student = new AcademicPdfStudent("Ana Pérez", "ITS/P/01001", 1001, "Presencial", "Morelia", "Semestral");
        var lines = new List<AcademicPdfLine> { new("Pentateuco", 9.2m, false), new("Hermenéutica", 7m, true) };
        var issued = new DateTime(2026, 12, 15, 18, 0, 0, DateTimeKind.Utc);

        var normal = pdf.GenerateReportCard(new ReportCardPdfModel("ITS-B-2612-ABC234", 1, null, student, "Primer semestre", "Enero–Junio 2025", lines, 8.1m, issued));
        var historical = pdf.GenerateReportCard(new ReportCardPdfModel(
            "ITS-B-2612-ABC234", 1, null, student, "Primer semestre", "Enero–Junio 2025", lines, 8.1m, issued, IsHistorical: true));
        var kardex = pdf.GenerateKardex(new KardexPdfModel(
            "ITS-K-2612-ABC236", student, false,
            Enumerable.Range(1, 6).Select(t => new AcademicPdfTerm($"Semestre {t}", "Periodo", lines, 8.1m, IsHistorical: t <= 2)).ToList(), 8.1m, issued));

        Encoding.ASCII.GetString(historical, 0, 5).ShouldBe("%PDF-");
        Encoding.ASCII.GetString(kardex, 0, 5).ShouldBe("%PDF-");
        historical.Length.ShouldBeGreaterThan(normal.Length); // lleva la nota de captura histórica
    }
}
