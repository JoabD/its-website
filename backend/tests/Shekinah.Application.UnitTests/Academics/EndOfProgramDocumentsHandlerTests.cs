using NSubstitute;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Documents;
using Shekinah.Domain.Academics.ReportCards;
using Shekinah.Domain.SharedKernel;
using Shouldly;
using Xunit;

namespace Shekinah.Application.UnitTests.Academics;

/// <summary>ADR-037: Kardex oficial en formato de certificado y diploma de conclusión.</summary>
public class EndOfProgramDocumentsHandlerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(DisplayName = "ADR_037_Diploma_no_se_emite_sin_concluir_la_formacion_completa_RN_30")]
    public async Task Diploma_requiere_formacion_completa()
    {
        var fx = new AcademicTestFixture();
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 4);
        fx.AddFrozenCard(ana, 1, 9m);
        fx.AddFrozenCard(ana, 2, 9m);
        fx.AddFrozenCard(ana, 3, 9m);
        var pdf = Substitute.For<IAcademicDocumentPdfGenerator>();
        var issued = Substitute.For<IIssuedDocumentRepository>();

        var result = await Handler(fx, issued, pdf).HandleAsync(new IssueDiplomaCommand(ana.Id), Ct);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("Diploma.ProgramNotCompleted");
        result.Error.Message.ShouldContain("4, 5, 6");
        pdf.DidNotReceive().GenerateDiploma(Arg.Any<DiplomaPdfModel>());
        await issued.DidNotReceive().AddAsync(Arg.Any<IssuedDocument>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "ADR_037_Diploma_de_egresado_se_emite_con_generacion_y_folio_verificable")]
    public async Task Diploma_egresado()
    {
        var fx = new AcademicTestFixture();
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 6, StudyPlan.Semester, Modality.Onsite);
        for (var term = 1; term <= 6; term++)
        {
            fx.AddFrozenCard(ana, term, 9m);
        }

        ana.PromoteTerm(fx.Clock); // egresa en 2026 (reloj del fixture)
        var pdf = Substitute.For<IAcademicDocumentPdfGenerator>();
        pdf.GenerateDiploma(Arg.Any<DiplomaPdfModel>()).Returns([1]);
        var issued = Substitute.For<IIssuedDocumentRepository>();

        var result = await Handler(fx, issued, pdf).HandleAsync(new IssueDiplomaCommand(ana.Id), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.FileName.ShouldBe("Diploma-1001.pdf");
        pdf.Received(1).GenerateDiploma(Arg.Is<DiplomaPdfModel>(m =>
            m.StudentFullName == "Ana Pérez" && m.ModalityLabel == "Presencial" && m.PlanLabel == "Semestral"
            && m.Generation == "2026" && m.Folio.StartsWith("ITS-D-")));
        await issued.Received(1).AddAsync(Arg.Is<IssuedDocument>(d => d.Type == DocumentType.Diploma), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "ADR_037_Kardex_oficial_ampara_las_materias_cursadas_del_total_del_plan")]
    public async Task Kardex_cuenta_materias_del_plan()
    {
        var fx = new AcademicTestFixture();
        for (var term = 1; term <= 6; term++)
        {
            fx.AddSubject($"a{term}", $"Materia A{term}", term, 1);
            fx.AddSubject($"b{term}", $"Materia B{term}", term, 2);
        }

        fx.AddSubject("sem1", "Solo semestral", 1, 1, StudyPlan.Semester); // otro plan: no cuenta
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 6);
        for (var term = 1; term <= 6; term++)
        {
            fx.AddFrozenCard(ana, term, 9m, 8m);
        }

        var pdf = Substitute.For<IAcademicDocumentPdfGenerator>();
        pdf.GenerateStudiesCertificate(Arg.Any<StudiesCertificatePdfModel>()).Returns([1]);

        var result = await new IssueKardexCommandHandler(
                fx.Users, fx.Offerings, fx.ReportCards, Substitute.For<IIssuedDocumentRepository>(), fx.RegionScope, fx.CurrentUser, pdf, fx.Clock,
                fx.SubjectRepository)
            .HandleAsync(new IssueKardexCommand(ana.Id), Ct);

        result.IsSuccess.ShouldBeTrue();
        pdf.Received(1).GenerateStudiesCertificate(Arg.Is<StudiesCertificatePdfModel>(m =>
            m.SubjectsCovered == 12 && m.SubjectsInPlan == 12 && m.PlanLabel == "Cuatrimestral" && m.Terms[0].TermLabel == "Primer cuatrimestre"));
    }

    [Theory(DisplayName = "ADR_037_Generacion_toma_los_anios_escritos_en_el_periodo")]
    [InlineData("Enero–Abril 2023", 2023)]
    [InlineData("Sep 2022 - Dic 2023", 2022)]
    [InlineData("Primer periodo", null)]
    public void Anio_del_periodo(string periodName, int? expected) =>
        ProgramGeneration.FirstYear(periodName).ShouldBe(expected);

    private static IssueDiplomaCommandHandler Handler(AcademicTestFixture fx, IIssuedDocumentRepository issued, IAcademicDocumentPdfGenerator pdf) =>
        new(fx.Users, fx.Offerings, fx.ReportCards, issued, fx.RegionScope, fx.CurrentUser, pdf, fx.Clock);
}
