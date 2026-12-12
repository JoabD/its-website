using NSubstitute;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Documents;
using Shekinah.Application.Identity.ChangeStudentPlan;
using Shekinah.Application.Kardex.GetStudentKardex;
using Shekinah.Domain.Academics;
using Shekinah.Domain.Academics.ReportCards;
using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;
using Shouldly;
using Xunit;

namespace Shekinah.Application.UnitTests.Academics;

/// <summary>Captura histórica (RN-33) y cambio de plan (RN-34) — ADR-024. Dobles en memoria, cero Mongo.</summary>
public class HistoricalCaptureAndPlanChangeHandlerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------------- captura histórica

    [Fact(DisplayName = "Captura_historica_congela_boleta_marcada_con_piso_7_y_no_presento_sin_tocar_el_termino_actual")]
    public async Task Captura_historica_congela_boleta()
    {
        var fx = new AcademicTestFixture();
        var s1 = fx.AddSubject("sub1", "Pentateuco", 1, 1);
        var s2 = fx.AddSubject("sub2", "Hermenéutica", 1, 2);
        var s3 = fx.AddSubject("sub3", "Griego", 1, 3);
        fx.AddSubject("sub9", "Otra del 3", 3, 1);
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 3);

        var result = await Capture(fx).HandleAsync(new CaptureHistoricalTermCommand(ana.Id, 1, "Enero–Abril 2025",
            [new HistoricalGradeInput(s1.Id, 9.4m), new HistoricalGradeInput(s2.Id, 5m), new HistoricalGradeInput(s3.Id, null)]), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.NotPresentedCount.ShouldBe(1);
        result.Value.AdjustedCount.ShouldBe(1);
        result.Value.Average.ShouldBe(7.8m); // (9.4 + 7 + 7) / 3 = 7.8
        result.Value.TermLabel.ShouldBe("Primer cuatrimestre");

        var card = fx.ReportCards.Items.Single();
        card.IsHistorical.ShouldBeTrue();
        card.PeriodName.ShouldBe("Enero–Abril 2025");
        card.Lines.Single(l => l.SubjectId == s2.Id).CapturedValue.ShouldBe(5m);
        card.Lines.Single(l => l.SubjectId == s3.Id).NotPresented.ShouldBeTrue();

        // No toca el término actual ni las inscripciones vigentes.
        ana.Academic!.CurrentTerm.Value.ShouldBe(3);
        fx.Offerings.Items.ShouldBeEmpty();
        await fx.Users.DidNotReceive().UpdateAsync(Arg.Any<Shekinah.Domain.Identity.User>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Captura_historica_se_rechaza_para_el_termino_actual_y_si_ya_hay_boleta")]
    public async Task Captura_historica_rechazos()
    {
        var fx = new AcademicTestFixture();
        var s1 = fx.AddSubject("sub1", "Pentateuco", 1, 1);
        fx.AddSubject("sub3", "Del tercero", 3, 1);
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 3);
        var handler = Capture(fx);

        (await handler.HandleAsync(new CaptureHistoricalTermCommand(ana.Id, 3, "Hoy", []), Ct))
            .Error.Code.ShouldBe("HistoricalCapture.NotAPastTerm");

        (await handler.HandleAsync(new CaptureHistoricalTermCommand(ana.Id, 1, "Enero–Abril 2025", [new HistoricalGradeInput(s1.Id, 9m)]), Ct))
            .IsSuccess.ShouldBeTrue();
        var again = await handler.HandleAsync(new CaptureHistoricalTermCommand(ana.Id, 1, "Otra vez", [new HistoricalGradeInput(s1.Id, 10m)]), Ct);
        again.Error.Code.ShouldBe("HistoricalCapture.AlreadyFrozen");
        again.Error.Type.ShouldBe(ErrorType.Conflict);
        fx.ReportCards.Items.Count.ShouldBe(1);

        (await handler.HandleAsync(new CaptureHistoricalTermCommand(ana.Id, 2, "Mayo–Agosto 2025", [new HistoricalGradeInput("sub3", 9m)]), Ct))
            .Error.Code.ShouldBe("HistoricalCapture.NoSubjects"); // el término 2 no tiene materias en este escenario
    }

    [Fact(DisplayName = "Captura_historica_opciones_solo_ofrecen_terminos_anteriores_sin_boleta")]
    public async Task Captura_historica_opciones()
    {
        var fx = new AcademicTestFixture();
        fx.AddSubject("sub1", "Pentateuco", 1, 1);
        fx.AddSubject("sub2", "Hermenéutica", 2, 1);
        fx.AddSubject("sub3", "Griego", 3, 1);
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 3);
        fx.AddFrozenCard(ana, 2, 9m);

        var options = await new GetHistoricalCaptureOptionsQueryHandler(fx.Users, fx.ReportCards, fx.SubjectRepository)
            .HandleAsync(new GetHistoricalCaptureOptionsQuery(ana.Id), Ct);

        options.IsSuccess.ShouldBeTrue();
        options.Value.CurrentTermLabel.ShouldBe("Tercer cuatrimestre");
        options.Value.Terms.Select(t => t.Term).ShouldBe([1]); // 2 ya tiene boleta; 3 es el actual
        options.Value.Terms.Single().Subjects.Single().Name.ShouldBe("Pentateuco");
    }

    [Fact(DisplayName = "Captura_historica_completa_las_6_boletas_y_desbloquea_el_Kardex_oficial_RN_30")]
    public async Task Captura_historica_desbloquea_kardex()
    {
        var fx = new AcademicTestFixture();
        for (var term = 1; term <= 6; term++)
        {
            fx.AddSubject($"sub{term}", $"Materia {term}", term, 1);
        }

        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 6);
        ana.PromoteTerm(fx.Clock); // egresado: cualquiera de sus 6 términos se puede capturar
        var kardex = new GetStudentKardexQueryHandler(fx.Users, fx.Offerings, fx.ReportCards, fx.RegionScope, fx.CurrentUser);

        for (var term = 1; term <= 5; term++)
        {
            (await Capture(fx).HandleAsync(new CaptureHistoricalTermCommand(ana.Id, term, $"Periodo {term}", [new HistoricalGradeInput($"sub{term}", 9m)]), Ct))
                .IsSuccess.ShouldBeTrue();
        }

        fx.AddFrozenCard(ana, 6, 8m);
        var view = (await kardex.HandleAsync(new GetStudentKardexQuery(ana.Id), Ct)).Value;

        view.OfficialKardexAvailable.ShouldBeTrue();
        view.MissingTerms.ShouldBeEmpty();
        view.Terms.Count.ShouldBe(6);
        view.Terms.Where(t => t.IsHistorical).Select(t => t.TermNumber).ShouldBe([1, 2, 3, 4, 5]);
        view.Terms.Single(t => t.TermNumber == 1).PeriodName.ShouldBe("Periodo 1");
        view.AverageGrade.ShouldBe(8.8m); // (9×5 + 8) / 6 = 8.83 → truncado

        // El Kardex oficial se emite (y queda registrado para su QR).
        var issued = Substitute.For<IIssuedDocumentRepository>();
        var pdf = Substitute.For<IAcademicDocumentPdfGenerator>();
        pdf.GenerateStudiesCertificate(Arg.Any<StudiesCertificatePdfModel>()).Returns([1, 2, 3]);
        var file = await new IssueKardexCommandHandler(fx.Users, fx.Offerings, fx.ReportCards, issued, fx.RegionScope, fx.CurrentUser, pdf, fx.Clock)
            .HandleAsync(new IssueKardexCommand(ana.Id), Ct);
        file.IsSuccess.ShouldBeTrue();
        // ADR-037: el Kardex oficial sale con el formato de certificado de estudios.
        pdf.Received(1).GenerateStudiesCertificate(Arg.Is<StudiesCertificatePdfModel>(m => m.Terms.Count == 6 && m.Terms.Count(t => t.IsHistorical) == 5));
        await issued.Received(1).AddAsync(Arg.Any<IssuedDocument>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Captura_historica_boleta_se_verifica_por_folio_con_nota_de_captura_historica")]
    public async Task Captura_historica_verificacion()
    {
        var fx = new AcademicTestFixture();
        var s1 = fx.AddSubject("sub1", "Pentateuco", 1, 1);
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 2);
        var captured = await Capture(fx).HandleAsync(new CaptureHistoricalTermCommand(ana.Id, 1, "Enero–Abril 2025", [new HistoricalGradeInput(s1.Id, 8m)]), Ct);

        var verified = await new VerifyDocumentQueryHandler(fx.ReportCards, Substitute.For<IIssuedDocumentRepository>(), fx.Users)
            .HandleAsync(new VerifyDocumentQuery(captured.Value.Folio), Ct);

        verified.IsSuccess.ShouldBeTrue();
        verified.Value.Description.ShouldBe("Primer cuatrimestre — Enero–Abril 2025");
        verified.Value.Note!.ShouldContain("Captura histórica");
        verified.Value.Matricula.ShouldNotBeNullOrWhiteSpace(); // ADR-030: la verificación muestra la matrícula
    }

    // ------------------------------------------------------------------------------ cambio de plan

    [Fact(DisplayName = "Cambio_de_plan_retira_inscripciones_sin_calificar_conserva_calificadas_e_inscribe_en_el_nuevo_curriculo_RN_34")]
    public async Task Cambio_de_plan()
    {
        var fx = new AcademicTestFixture();
        var q1 = fx.AddSubject("q1", "Cuatri 3 A", 3, 1);
        var q2 = fx.AddSubject("q2", "Cuatri 3 B", 3, 2);
        var oldGraded = fx.AddSubject("q0", "Cuatri 2 calificada", 2, 1);
        fx.AddSubject("s1", "Semestre 3 A", 3, 1, StudyPlan.Semester);
        fx.AddSubject("s2", "Semestre 3 B", 3, 2, StudyPlan.Semester);
        fx.AddSubject("s9", "Semestre 4", 4, 1, StudyPlan.Semester);
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 3);
        var beto = fx.AddStudent("st2", 1002, "Beto Ruiz", 3);

        // Ana y Beto inscritos (sin calificar) en el currículo cuatrimestral de su término; Ana además
        // tiene una calificación vieja que debe conservarse.
        await fx.Curriculum.EnsureStudentAsync(ana, Ct);
        await fx.Curriculum.EnsureStudentAsync(beto, Ct);
        var graded = CourseOffering.CreatePending("old", new PeriodRef("p0", "20260101"), new SubjectRef(oldGraded.Id, oldGraded.Name, 2),
            new RegionRefAcademics("r1", 1, "Cuautla")).Value;
        graded.Enroll(ana.Id, 1001, "Ana Pérez", TermNumber.Create(2).Value, fx.Clock);
        graded.RecordGrade(ana.Id, Grade.Create(9m).Value, "admin", fx.Clock);
        fx.Offerings.Items.Add(graded);

        var result = await new ChangeStudentPlanCommandHandler(fx.Users, fx.ReportCards, fx.SubjectRepository, fx.Offerings, fx.Curriculum)
            .HandleAsync(new ChangeStudentPlanCommand(ana.Id, StudyPlan.Semester), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.PreviousPlan.ShouldBe(StudyPlan.Quarterly);
        result.Value.CurrentTerm.ShouldBe(3);
        result.Value.EnrollmentsRemoved.ShouldBe(2);
        result.Value.GradedEnrollmentsKept.ShouldBe(1);
        result.Value.EmptyOfferingsDeleted.ShouldBe(0); // Beto sigue en las ofertas cuatrimestrales
        result.Value.EnrollmentsCreated.ShouldBe(2);

        ana.Academic!.Plan.ShouldBe(StudyPlan.Semester);
        ana.Academic.CurrentTerm.Value.ShouldBe(3);
        var anaSubjects = fx.Offerings.Items.Where(o => o.Enrollments.Any(e => e.StudentId == ana.Id)).Select(o => o.Subject.Id).ToList();
        anaSubjects.ShouldBe(["q0", "s1", "s2"], ignoreOrder: true);
        fx.Offerings.Items.Single(o => o.Subject.Id == q1.Id).Enrollments.Single().StudentId.ShouldBe(beto.Id);
        await fx.Users.Received(1).UpdateAsync(ana, Arg.Any<CancellationToken>());

        // Beto también: ahora las ofertas cuatrimestrales quedan vacías y, al no tener profesor, se borran.
        var betoResult = await new ChangeStudentPlanCommandHandler(fx.Users, fx.ReportCards, fx.SubjectRepository, fx.Offerings, fx.Curriculum)
            .HandleAsync(new ChangeStudentPlanCommand(beto.Id, StudyPlan.Semester), Ct);
        betoResult.Value.EmptyOfferingsDeleted.ShouldBe(2);
        fx.Offerings.Items.ShouldNotContain(o => o.Subject.Id == q1.Id || o.Subject.Id == q2.Id);
    }

    [Fact(DisplayName = "Cambio_de_plan_se_rechaza_si_el_alumno_ya_tiene_boletas_congeladas_RN_34")]
    public async Task Cambio_de_plan_con_boletas()
    {
        var fx = new AcademicTestFixture();
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 3);
        fx.AddFrozenCard(ana, 1, 9m);

        var result = await new ChangeStudentPlanCommandHandler(fx.Users, fx.ReportCards, fx.SubjectRepository, fx.Offerings, fx.Curriculum)
            .HandleAsync(new ChangeStudentPlanCommand(ana.Id, StudyPlan.Semester), Ct);

        result.Error.Code.ShouldBe("User.PlanLockedByReportCards");
        ana.Academic!.Plan.ShouldBe(StudyPlan.Quarterly);
        await fx.Users.DidNotReceive().UpdateAsync(Arg.Any<Shekinah.Domain.Identity.User>(), Arg.Any<CancellationToken>());
    }

    private static CaptureHistoricalTermCommandHandler Capture(AcademicTestFixture fx) =>
        new(fx.Users, fx.ReportCards, fx.SubjectRepository, fx.CurrentUser, fx.Clock);
}
