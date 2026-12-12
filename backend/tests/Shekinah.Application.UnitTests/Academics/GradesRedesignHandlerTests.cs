using NSubstitute;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Academics.Grading;
using Shekinah.Application.Academics.Promotion;
using Shekinah.Application.Documents;
using Shekinah.Domain.Academics.ReportCards;
using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;
using Shouldly;
using Xunit;

namespace Shekinah.Application.UnitTests.Academics;

/// <summary>Handlers del rediseño de calificaciones (ADR-021), con dobles en memoria — cero Mongo.</summary>
public class GradesRedesignHandlerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------------------------------- matriz

    [Fact(DisplayName = "Matriz_guarda_decimales_ajusta_menores_a_7_y_reporta_errores_por_celda")]
    public async Task Matriz_guarda_y_ajusta()
    {
        var fx = new AcademicTestFixture();
        var pentateuco = fx.AddSubject("sub1", "Pentateuco", 1, 1);
        var hermeneutica = fx.AddSubject("sub2", "Hermenéutica", 1, 2);
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 1);
        var handler = new SaveGradeMatrixCommandHandler(fx.Resolver, fx.Offerings, fx.Curriculum, fx.CurrentUser, fx.Clock);

        var result = await handler.HandleAsync(new SaveGradeMatrixCommand(Modality.Online, "r1", 1,
        [
            new GradeMatrixEntry(ana.Id, pentateuco.Id, 8.5m),
            new GradeMatrixEntry(ana.Id, hermeneutica.Id, 5m),
            new GradeMatrixEntry(ana.Id, "no-existe", 9m),
            new GradeMatrixEntry("otro-alumno", pentateuco.Id, 9m),
        ]), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Saved.ShouldBe(2);
        result.Value.Adjusted.ShouldBe(1);
        result.Value.Errors.Select(e => e.Code).ShouldBe(["SUBJECT_NOT_IN_GROUP", "STUDENT_NOT_IN_GROUP"], ignoreOrder: true);

        // RN-31: la inscripción se creó al vuelo en ofertas "pendientes" (sin profesor) del periodo activo.
        fx.Offerings.Items.Count.ShouldBe(2);
        var adjusted = fx.Offerings.Items.Single(o => o.Subject.Id == hermeneutica.Id).Enrollments.Single();
        adjusted.Grade!.Value.ShouldBe(7m);
        adjusted.Grade.CapturedValue.ShouldBe(5m);

        // Volver a guardar lo mismo no cambia nada.
        var again = await handler.HandleAsync(new SaveGradeMatrixCommand(Modality.Online, "r1", 1,
            [new GradeMatrixEntry(ana.Id, pentateuco.Id, 8.5m), new GradeMatrixEntry(ana.Id, hermeneutica.Id, 5m)]), Ct);
        again.Value.Saved.ShouldBe(0);
        again.Value.Unchanged.ShouldBe(2);
    }

    [Fact(DisplayName = "Matriz_lectura_trae_celdas_marca_ajustada_y_promedio_truncado_RN_28")]
    public async Task Matriz_lectura()
    {
        var fx = new AcademicTestFixture();
        var s1 = fx.AddSubject("sub1", "Pentateuco", 1, 1);
        var s2 = fx.AddSubject("sub2", "Hermenéutica", 1, 2);
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 1);
        fx.AddStudent("st2", 1002, "Beto Ruiz", 1);
        var save = new SaveGradeMatrixCommandHandler(fx.Resolver, fx.Offerings, fx.Curriculum, fx.CurrentUser, fx.Clock);
        await save.HandleAsync(new SaveGradeMatrixCommand(Modality.Online, "r1", 1,
            [new GradeMatrixEntry(ana.Id, s1.Id, 8.5m), new GradeMatrixEntry(ana.Id, s2.Id, 6m)]), Ct);

        var matrix = await new GetGradeMatrixQueryHandler(fx.Resolver, fx.Offerings, fx.ReportCards)
            .HandleAsync(new GetGradeMatrixQuery(Modality.Online, "r1", 1), Ct);

        matrix.IsSuccess.ShouldBeTrue();
        matrix.Value.Subjects.Select(s => s.Name).ShouldBe(["Pentateuco", "Hermenéutica"]);
        matrix.Value.TermLabel.ShouldBe("Primer cuatrimestre");
        var row = matrix.Value.Rows.Single(r => r.StudentId == ana.Id);
        row.Cells[1].IsAdjusted.ShouldBeTrue();
        row.Average.ShouldBe(7.7m); // (8.5 + 7) / 2 = 7.75 → truncado a 7.7
        matrix.Value.Rows.Single(r => r.StudentId == "st2").GradedCount.ShouldBe(0);
    }

    [Fact(DisplayName = "ADR_026_Plan_es_filtro_propio_Presencial_cuatrimestral_aparece_y_el_otro_plan_solo_se_avisa")]
    public async Task Plan_es_filtro_propio()
    {
        var fx = new AcademicTestFixture();
        fx.AddSubject("q1", "Pentateuco", 1, 1, StudyPlan.Quarterly);
        fx.AddSubject("q2", "Hermenéutica", 1, 2, StudyPlan.Quarterly);
        fx.AddSubject("sm1", "Introducción bíblica", 1, 1, StudyPlan.Semester);
        fx.AddStudent("nuevo", 1001, "Nuevo Ingreso Presencial", 1, StudyPlan.Quarterly, Modality.Onsite);
        fx.AddStudent("semestral", 1002, "Alta Manual Semestral", 1, StudyPlan.Semester, Modality.Onsite);
        fx.AddStudent("virtual", 1003, "Alumno Virtual", 1, StudyPlan.Quarterly, Modality.Online);
        var handler = new GetGradeMatrixQueryHandler(fx.Resolver, fx.Offerings, fx.ReportCards);

        // Sin plan explícito = Cuatrimestral: el Presencial de nuevo ingreso SÍ aparece (antes se excluía).
        var quarterly = (await handler.HandleAsync(new GetGradeMatrixQuery(Modality.Onsite, "r1", 1), Ct)).Value;
        quarterly.Plan.ShouldBe(StudyPlan.Quarterly);
        quarterly.TermLabel.ShouldContain("cuatrimestre", Case.Insensitive);
        quarterly.Rows.Select(r => r.StudentId).ShouldBe(["nuevo"]);
        quarterly.Subjects.Select(s => s.Id).ShouldBe(["q1", "q2"]);
        quarterly.StudentsInOtherPlan.ShouldBe(1);

        var semester = (await handler.HandleAsync(new GetGradeMatrixQuery(Modality.Onsite, "r1", 1, StudyPlan.Semester), Ct)).Value;
        semester.TermLabel.ShouldContain("semestre", Case.Insensitive);
        semester.Rows.Select(r => r.StudentId).ShouldBe(["semestral"]);
        semester.Subjects.Select(s => s.Id).ShouldBe(["sm1"]);
        semester.StudentsInOtherPlan.ShouldBe(1);

        // Promover sin región respeta también modalidad + plan.
        var preview = (await new PreviewPromotionQueryHandler(fx.Resolver, fx.Offerings)
            .HandleAsync(new PreviewPromotionQuery(Modality.Onsite, null, 1), Ct)).Value;
        preview.Students.Select(s => s.StudentId).ShouldBe(["nuevo"]);
        preview.StudentsInOtherPlan.ShouldBe(1);
    }

    [Fact(DisplayName = "ADR_027_Virtual_sin_region_lista_todos_los_virtuales_y_Presencial_sigue_exigiendo_region")]
    public async Task Virtual_sin_region()
    {
        var fx = new AcademicTestFixture();
        var s1 = fx.AddSubject("q1", "Pentateuco", 1, 1);
        fx.AddStudent("v1", 1001, "Ana Virtual", 1);
        fx.AddStudent("v2", 1002, "Beto Virtual", 1);
        fx.AddStudent("p1", 1003, "Carla Presencial", 1, StudyPlan.Quarterly, Modality.Onsite);
        var handler = new GetGradeMatrixQueryHandler(fx.Resolver, fx.Offerings, fx.ReportCards);

        var virtualGroup = (await handler.HandleAsync(new GetGradeMatrixQuery(Modality.Online, null, 1), Ct)).Value;
        virtualGroup.RegionId.ShouldBeNull();
        virtualGroup.RegionName.ShouldBe("Virtual");
        virtualGroup.Rows.Select(r => r.StudentId).ShouldBe(["v1", "v2"]);

        (await handler.HandleAsync(new GetGradeMatrixQuery(Modality.Onsite, null, 1), Ct)).Error.Code.ShouldBe("Grades.RegionRequired");

        // Guardar (modal por alumno / importación) también funciona sin región en Virtual.
        var save = await new SaveGradeMatrixCommandHandler(fx.Resolver, fx.Offerings, fx.Curriculum, fx.CurrentUser, fx.Clock)
            .HandleAsync(new SaveGradeMatrixCommand(Modality.Online, null, 1, [new GradeMatrixEntry("v2", s1.Id, 8.4m)]), Ct);
        save.Value.Saved.ShouldBe(1);
        save.Value.Errors.ShouldBeEmpty();

        var validator = new SaveGradeMatrixCommandValidator();
        validator.Validate(new SaveGradeMatrixCommand(Modality.Online, null, 1, [])).IsValid.ShouldBeTrue();
        validator.Validate(new SaveGradeMatrixCommand(Modality.Onsite, null, 1, [])).IsValid.ShouldBeFalse();
    }

    [Fact(DisplayName = "ADR_029_Boleta_sin_congelar_con_todas_las_calificaciones_se_emite_con_folio_verificable")]
    public async Task Boleta_completa_se_emite()
    {
        var fx = new AcademicTestFixture();
        var s1 = fx.AddSubject("q1", "Pentateuco", 1, 1);
        var s2 = fx.AddSubject("q2", "Hermenéutica", 1, 2);
        var ana = fx.AddStudent("v1", 1001, "Ana Virtual", 1);
        await SaveGradesAsync(fx, new GradeMatrixEntry(ana.Id, s1.Id, 8.4m), new GradeMatrixEntry(ana.Id, s2.Id, 9.1m));
        var issued = Substitute.For<IIssuedDocumentRepository>();
        var pdf = Substitute.For<IAcademicDocumentPdfGenerator>();
        pdf.GenerateReportCard(Arg.Any<ReportCardPdfModel>()).Returns([1, 2, 3]);

        var result = await StudentReportCardHandler(fx, issued, pdf).HandleAsync(new IssueStudentTermReportCardCommand(ana.Id, 1), Ct);

        result.IsSuccess.ShouldBeTrue();
        pdf.Received(1).GenerateReportCard(Arg.Is<ReportCardPdfModel>(m =>
            m.Folio.StartsWith("ITS-B-") && m.Lines.Count == 2 && m.Average == 8.7m && m.TermLabel == "Primer cuatrimestre"));
        await issued.Received(1).AddAsync(Arg.Is<IssuedDocument>(d => d.Type == DocumentType.ReportCard && d.StudentId == ana.Id), Arg.Any<CancellationToken>());
        fx.ReportCards.Items.ShouldBeEmpty(); // no se congela: eso sigue siendo solo al Promover
    }

    [Fact(DisplayName = "ADR_030_Verificacion_de_boleta_emitida_muestra_la_matricula_del_alumno")]
    public async Task Verificacion_muestra_matricula()
    {
        var fx = new AcademicTestFixture();
        var s1 = fx.AddSubject("q1", "Pentateuco", 1, 1);
        var ana = fx.AddStudent("v1", 1001, "Ana Virtual", 1);
        await SaveGradesAsync(fx, new GradeMatrixEntry(ana.Id, s1.Id, 9m));
        var issued = Substitute.For<IIssuedDocumentRepository>();
        IssuedDocument? saved = null;
        await issued.AddAsync(Arg.Do<IssuedDocument>(d => saved = d), Arg.Any<CancellationToken>());
        var pdf = Substitute.For<IAcademicDocumentPdfGenerator>();
        pdf.GenerateReportCard(Arg.Any<ReportCardPdfModel>()).Returns([1]);
        (await StudentReportCardHandler(fx, issued, pdf).HandleAsync(new IssueStudentTermReportCardCommand(ana.Id, 1), Ct)).IsSuccess.ShouldBeTrue();
        issued.GetByFolioAsync(saved!.Folio, Arg.Any<CancellationToken>()).Returns(saved);

        var verified = await new VerifyDocumentQueryHandler(fx.ReportCards, issued, fx.Users).HandleAsync(new VerifyDocumentQuery(saved.Folio), Ct);

        verified.IsSuccess.ShouldBeTrue();
        verified.Value.DocumentType.ShouldBe("Boleta de calificaciones");
        verified.Value.Matricula.ShouldBe(ana.Matricula ?? ana.EnrollmentNumber.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact(DisplayName = "ADR_029_Boleta_con_calificaciones_pendientes_no_se_emite_y_dice_cuales_faltan")]
    public async Task Boleta_incompleta_falla()
    {
        var fx = new AcademicTestFixture();
        var s1 = fx.AddSubject("q1", "Pentateuco", 1, 1);
        fx.AddSubject("q2", "Hermenéutica", 1, 2);
        fx.AddSubject("q3", "Homilética", 1, 3);
        var ana = fx.AddStudent("v1", 1001, "Ana Virtual", 1);
        await SaveGradesAsync(fx, new GradeMatrixEntry(ana.Id, s1.Id, 8.4m));
        var issued = Substitute.For<IIssuedDocumentRepository>();
        var pdf = Substitute.For<IAcademicDocumentPdfGenerator>();

        var result = await StudentReportCardHandler(fx, issued, pdf).HandleAsync(new IssueStudentTermReportCardCommand(ana.Id, 1), Ct);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("ReportCard.Incomplete");
        result.Error.Message.ShouldContain("Faltan 2 calificaciones: Hermenéutica, Homilética");
        pdf.DidNotReceive().GenerateReportCard(Arg.Any<ReportCardPdfModel>());
        await issued.DidNotReceive().AddAsync(Arg.Any<IssuedDocument>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "ADR_029_Boleta_con_termino_congelado_es_la_congelada_y_la_matriz_la_senala")]
    public async Task Boleta_congelada()
    {
        var fx = new AcademicTestFixture();
        fx.AddSubject("q1", "Pentateuco", 1, 1);
        var ana = fx.AddStudent("v1", 1001, "Ana Virtual", 1);
        var card = fx.AddFrozenCard(ana, 1, 9m);
        var issued = Substitute.For<IIssuedDocumentRepository>();
        var pdf = Substitute.For<IAcademicDocumentPdfGenerator>();
        pdf.GenerateReportCard(Arg.Any<ReportCardPdfModel>()).Returns([1]);

        var result = await StudentReportCardHandler(fx, issued, pdf).HandleAsync(new IssueStudentTermReportCardCommand(ana.Id, 1), Ct);

        result.IsSuccess.ShouldBeTrue();
        pdf.Received(1).GenerateReportCard(Arg.Is<ReportCardPdfModel>(m => m.Folio == card.Folio));
        await issued.DidNotReceive().AddAsync(Arg.Any<IssuedDocument>(), Arg.Any<CancellationToken>()); // reusa el folio congelado

        var matrix = await new GetGradeMatrixQueryHandler(fx.Resolver, fx.Offerings, fx.ReportCards)
            .HandleAsync(new GetGradeMatrixQuery(Modality.Online, null, 1), Ct);
        matrix.Value.Rows.Single().ReportCardId.ShouldBe(card.Id);
    }

    [Fact(DisplayName = "ADR_029_Boleta_de_un_termino_que_el_alumno_no_cursa_ni_tiene_congelado_falla")]
    public async Task Boleta_de_termino_ajeno()
    {
        var fx = new AcademicTestFixture();
        fx.AddSubject("q1", "Pentateuco", 1, 1);
        var ana = fx.AddStudent("v1", 1001, "Ana Virtual", 2);

        var result = await StudentReportCardHandler(fx, Substitute.For<IIssuedDocumentRepository>(), Substitute.For<IAcademicDocumentPdfGenerator>())
            .HandleAsync(new IssueStudentTermReportCardCommand(ana.Id, 1), Ct);

        result.Error.Code.ShouldBe("ReportCard.NotInTerm");
    }

    [Fact(DisplayName = "ADR_029_Boletas_masivas_incluyen_congeladas_y_completas_y_omiten_incompletas")]
    public async Task Boletas_masivas()
    {
        var fx = new AcademicTestFixture();
        var s1 = fx.AddSubject("q1", "Pentateuco", 1, 1);
        var promoted = fx.AddStudent("v1", 1001, "Ana Virtual", 2);
        fx.AddFrozenCard(promoted, 1, 9m);
        var complete = fx.AddStudent("v2", 1002, "Beto Virtual", 1);
        fx.AddStudent("v3", 1003, "Carla Virtual", 1); // sin calificaciones: se omite
        await SaveGradesAsync(fx, new GradeMatrixEntry(complete.Id, s1.Id, 9.5m));
        var issued = Substitute.For<IIssuedDocumentRepository>();
        var pdf = Substitute.For<IAcademicDocumentPdfGenerator>();
        pdf.GenerateReportCards(Arg.Any<IReadOnlyList<ReportCardPdfModel>>()).Returns([1]);

        var result = await BulkHandler(fx, issued, pdf).HandleAsync(new IssueBulkReportCardsCommand(Modality.Online, null, 1), Ct);

        result.IsSuccess.ShouldBeTrue();
        pdf.Received(1).GenerateReportCards(Arg.Is<IReadOnlyList<ReportCardPdfModel>>(models =>
            models.Count == 2 && models[0].Student.FullName == "Ana Virtual" && models[1].Student.FullName == "Beto Virtual" && models[1].Average == 9.5m));
        await issued.Received(1).AddAsync(Arg.Is<IssuedDocument>(d => d.StudentId == complete.Id), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "ADR_029_Boletas_masivas_sin_ningun_alumno_completo_dan_error_claro_y_no_un_PDF_vacio")]
    public async Task Boletas_masivas_sin_completos()
    {
        var fx = new AcademicTestFixture();
        fx.AddSubject("q1", "Pentateuco", 1, 1);
        fx.AddStudent("v1", 1001, "Ana Virtual", 1);
        var pdf = Substitute.For<IAcademicDocumentPdfGenerator>();

        var result = await BulkHandler(fx, Substitute.For<IIssuedDocumentRepository>(), pdf).HandleAsync(new IssueBulkReportCardsCommand(Modality.Online, null, 1), Ct);

        result.Error.Code.ShouldBe("ReportCard.NoneComplete");
        result.Error.Message.ShouldContain("1 con calificaciones pendientes");
        pdf.DidNotReceive().GenerateReportCards(Arg.Any<IReadOnlyList<ReportCardPdfModel>>());
    }

    private static IssueStudentTermReportCardCommandHandler StudentReportCardHandler(
        AcademicTestFixture fx, IIssuedDocumentRepository issued, IAcademicDocumentPdfGenerator pdf) =>
        new(fx.Users, fx.ReportCards, issued, fx.Resolver, fx.Offerings, fx.RegionScope, fx.CurrentUser, pdf, fx.Clock);

    private static IssueBulkReportCardsCommandHandler BulkHandler(AcademicTestFixture fx, IIssuedDocumentRepository issued, IAcademicDocumentPdfGenerator pdf) =>
        new(fx.ReportCards, issued, fx.Resolver, fx.Offerings, fx.CurrentUser, pdf, fx.Clock);

    private static async Task SaveGradesAsync(AcademicTestFixture fx, params GradeMatrixEntry[] entries)
    {
        var saved = await new SaveGradeMatrixCommandHandler(fx.Resolver, fx.Offerings, fx.Curriculum, fx.CurrentUser, fx.Clock)
            .HandleAsync(new SaveGradeMatrixCommand(Modality.Online, null, 1, entries), Ct);
        saved.Value.Errors.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Matriz_sin_periodo_activo_falla_con_error_de_negocio")]
    public async Task Matriz_sin_periodo()
    {
        var fx = new AcademicTestFixture();
        fx.Periods.GetActiveAsync(Arg.Any<CancellationToken>()).Returns((Domain.Academics.AcademicPeriod?)null);

        var result = await new GetGradeMatrixQueryHandler(fx.Resolver, fx.Offerings, fx.ReportCards)
            .HandleAsync(new GetGradeMatrixQuery(Modality.Online, "r1", 1), Ct);

        result.Error.Code.ShouldBe("Grades.NoActivePeriod");
    }

    // ------------------------------------------------------------------------------- importación

    [Fact(DisplayName = "Importacion_vista_previa_valida_por_celda_y_no_guarda_nada")]
    public async Task Importacion_vista_previa()
    {
        var fx = new AcademicTestFixture();
        var s1 = fx.AddSubject("sub1", "Pentateuco", 1, 1);
        var s2 = fx.AddSubject("sub2", "Hermenéutica", 1, 2);
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 1);
        var beto = fx.AddStudent("st2", 1002, "Beto Ruiz", 1);

        var workbook = Substitute.For<IGradeWorkbook>();
        workbook.Read(Arg.Any<Stream>(), Arg.Any<string>()).Returns(Result.Success(new GradeWorkbookContent(
            new GradeWorkbookContext("p1", Modality.Online, "r1", 1, [s1.Id, s2.Id]),
            [
                new GradeWorkbookRow(3, ana.Matricula!, "Ana Pérez", ["9", "6,5"]),
                new GradeWorkbookRow(4, beto.Matricula!, "Beto Ruiz", ["abc", "8.55"]),
                new GradeWorkbookRow(5, "ITS/V/99999", "Nadie", ["9", null]),
                new GradeWorkbookRow(6, ana.Matricula!, "Ana Pérez (otra vez)", ["10", null]),
            ])));

        var result = await new PreviewGradeImportQueryHandler(fx.Resolver, fx.Offerings, workbook)
            .HandleAsync(new PreviewGradeImportQuery(Modality.Online, "r1", 1, "plantilla.xlsx", Stream.Null), Ct);

        result.IsSuccess.ShouldBeTrue();
        var preview = result.Value;
        preview.TotalRows.ShouldBe(4);
        preview.ToSave.ShouldBe(2);
        preview.Adjusted.ShouldBe(1);
        preview.RowsWithErrors.ShouldBe(3);
        preview.Entries.ShouldContain(new GradeMatrixEntry(ana.Id, s2.Id, 6.5m)); // se manda el capturado; el servidor ajusta otra vez
        preview.Rows.Single(r => r.RowNumber == 4).Errors.Select(e => e.Code).ShouldBe(["NO_NUMERICO", "MAS_DE_UN_DECIMAL"]);
        preview.Rows.Single(r => r.RowNumber == 5).Errors.Single().Code.ShouldBe("MATRICULA_DESCONOCIDA");
        preview.Rows.Single(r => r.RowNumber == 6).Errors.Single().Code.ShouldBe("MATRICULA_DUPLICADA");
        fx.Offerings.Items.ShouldBeEmpty(); // paso 1 no escribe
    }

    [Fact(DisplayName = "Importacion_de_plantilla_sin_tocar_no_cambia_calificaciones_ajustadas_RN_25")]
    public async Task Importacion_plantilla_sin_cambios_conserva_capturado()
    {
        var fx = new AcademicTestFixture();
        var s1 = fx.AddSubject("sub1", "Pentateuco", 1, 1);
        var s2 = fx.AddSubject("sub2", "Hermenéutica", 1, 2);
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 1);
        await new SaveGradeMatrixCommandHandler(fx.Resolver, fx.Offerings, fx.Curriculum, fx.CurrentUser, fx.Clock)
            .HandleAsync(new SaveGradeMatrixCommand(Modality.Online, "r1", 1, [new GradeMatrixEntry(ana.Id, s1.Id, 5.5m), new GradeMatrixEntry(ana.Id, s2.Id, 9.6m)]), Ct);

        // La plantilla exporta lo registrado: 7 (ajustada desde 5.5) y 9.6.
        var workbook = Substitute.For<IGradeWorkbook>();
        workbook.Read(Arg.Any<Stream>(), Arg.Any<string>()).Returns(Result.Success(new GradeWorkbookContent(
            new GradeWorkbookContext("p1", Modality.Online, "r1", 1, [s1.Id, s2.Id]),
            [new GradeWorkbookRow(3, ana.Matricula!, "Ana Pérez", ["7", "9.6"])])));

        var result = await new PreviewGradeImportQueryHandler(fx.Resolver, fx.Offerings, workbook)
            .HandleAsync(new PreviewGradeImportQuery(Modality.Online, "r1", 1, "plantilla.xlsx", Stream.Null), Ct);

        result.Value.ToSave.ShouldBe(0);
        result.Value.Unchanged.ShouldBe(2);
        result.Value.Entries.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Importacion_rechaza_plantilla_de_otro_grupo")]
    public async Task Importacion_otro_grupo()
    {
        var fx = new AcademicTestFixture();
        var s1 = fx.AddSubject("sub1", "Pentateuco", 1, 1);
        var workbook = Substitute.For<IGradeWorkbook>();
        workbook.Read(Arg.Any<Stream>(), Arg.Any<string>()).Returns(Result.Success(new GradeWorkbookContent(
            new GradeWorkbookContext("p1", Modality.Online, "r1", 2, [s1.Id]), [])));

        var result = await new PreviewGradeImportQueryHandler(fx.Resolver, fx.Offerings, workbook)
            .HandleAsync(new PreviewGradeImportQuery(Modality.Online, "r1", 1, "plantilla.xlsx", Stream.Null), Ct);

        result.Error.Code.ShouldBe("GradeImport.WrongGroup");
    }

    // -------------------------------------------------------------------------------- promoción

    [Fact(DisplayName = "Promocion_marca_no_presento_congela_boleta_promueve_e_inscribe_al_siguiente")]
    public async Task Promocion_completa()
    {
        var fx = new AcademicTestFixture();
        var s1 = fx.AddSubject("sub1", "Pentateuco", 1, 1);
        var s2 = fx.AddSubject("sub2", "Hermenéutica", 1, 2);
        fx.AddSubject("sub3", "Libros históricos", 2, 1);
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 1);
        await new SaveGradeMatrixCommandHandler(fx.Resolver, fx.Offerings, fx.Curriculum, fx.CurrentUser, fx.Clock)
            .HandleAsync(new SaveGradeMatrixCommand(Modality.Online, "r1", 1, [new GradeMatrixEntry(ana.Id, s1.Id, 9.2m)]), Ct);

        var preview = await new PreviewPromotionQueryHandler(fx.Resolver, fx.Offerings)
            .HandleAsync(new PreviewPromotionQuery(Modality.Online, "r1", 1), Ct);
        preview.Value.TotalNotPresented.ShouldBe(1);
        fx.ReportCards.Items.ShouldBeEmpty(); // la vista previa no escribe

        var handler = new PromoteGroupCommandHandler(fx.Resolver, fx.Offerings, fx.ReportCards, fx.Users, fx.Curriculum, fx.CurrentUser, fx.Clock);
        var result = await handler.HandleAsync(new PromoteGroupCommand(Modality.Online, "r1", 1), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Promoted.ShouldBe(1);
        result.Value.NotPresentedMarked.ShouldBe(1);
        result.Value.ReportCardsCreated.ShouldBe(1);
        result.Value.EnrollmentsCreated.ShouldBe(1);

        ana.Academic!.CurrentTerm.Value.ShouldBe(2);
        var card = fx.ReportCards.Items.Single();
        card.Term.ShouldBe(1);
        card.Lines.Single(l => l.SubjectId == s2.Id).NotPresented.ShouldBeTrue();
        card.Lines.Single(l => l.SubjectId == s2.Id).Grade.ShouldBe(7m);
        card.Average.ShouldBe(8.1m); // (9.2 + 7) / 2 = 8.1
        fx.Offerings.Items.Single(o => o.Subject.Id == "sub3").Enrollments.Single().StudentId.ShouldBe(ana.Id);
    }

    [Fact(DisplayName = "Promocion_reutiliza_boleta_existente_si_una_ejecucion_previa_se_interrumpio")]
    public async Task Promocion_reanudable()
    {
        var fx = new AcademicTestFixture();
        fx.AddSubject("sub1", "Pentateuco", 1, 1);
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 1);
        fx.AddFrozenCard(ana, 1, 9m);

        var result = await new PromoteGroupCommandHandler(fx.Resolver, fx.Offerings, fx.ReportCards, fx.Users, fx.Curriculum, fx.CurrentUser, fx.Clock)
            .HandleAsync(new PromoteGroupCommand(Modality.Online, "r1", 1), Ct);

        result.Value.ReportCardsCreated.ShouldBe(0);
        result.Value.Promoted.ShouldBe(1);
        fx.ReportCards.Items.Count.ShouldBe(1);
    }

    [Fact(DisplayName = "Promocion_del_sexto_termino_egresa_y_no_inscribe")]
    public async Task Promocion_egreso()
    {
        var fx = new AcademicTestFixture();
        fx.AddSubject("sub6", "Escatología", 6, 1);
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 6);

        var result = await new PromoteGroupCommandHandler(fx.Resolver, fx.Offerings, fx.ReportCards, fx.Users, fx.Curriculum, fx.CurrentUser, fx.Clock)
            .HandleAsync(new PromoteGroupCommand(Modality.Online, null, 6), Ct);

        result.Value.Graduated.ShouldBe(1);
        result.Value.EnrollmentsCreated.ShouldBe(0);
        ana.Academic!.IsGraduated.ShouldBeTrue();
    }

    // ------------------------------------------------------------------- boleta congelada (RN-29)

    [Fact(DisplayName = "Boleta_congelada_solo_cambia_por_correccion_con_motivo_y_sube_revision")]
    public async Task Correccion_de_boleta()
    {
        var fx = new AcademicTestFixture();
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 2);
        var card = fx.AddFrozenCard(ana, 1, 8m, 9m);
        var handler = new CorrectReportCardGradeCommandHandler(fx.ReportCards, fx.Offerings, fx.CurrentUser, fx.Clock);

        var withoutReason = await handler.HandleAsync(new CorrectReportCardGradeCommand(card.Id, "t1s0", 9.5m, " "), Ct);
        withoutReason.IsFailure.ShouldBeTrue();

        var ok = await handler.HandleAsync(new CorrectReportCardGradeCommand(card.Id, "t1s0", 9.5m, "Error de captura"), Ct);
        ok.IsSuccess.ShouldBeTrue();
        card.Revision.ShouldBe(2);
        card.Corrections.Single().PreviousGrade.ShouldBe(8m);
        card.Average.ShouldBe(9.2m); // (9.5 + 9) / 2 = 9.25 → 9.2
    }

    // ------------------------------------------------------------------------ Kardex (RN-30)

    [Fact(DisplayName = "Kardex_oficial_falla_si_faltan_terminos_congelados")]
    public async Task Kardex_incompleto()
    {
        var fx = new AcademicTestFixture();
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 4);
        for (var t = 1; t <= 3; t++)
        {
            fx.AddFrozenCard(ana, t, 9m);
        }

        var issued = Substitute.For<IIssuedDocumentRepository>();
        var result = await KardexHandler(fx, issued).HandleAsync(new IssueKardexCommand(ana.Id), Ct);

        result.Error.Code.ShouldBe("Kardex.Incomplete");
        await issued.DidNotReceive().AddAsync(Arg.Any<IssuedDocument>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Kardex_oficial_se_emite_con_los_6_terminos_y_registra_folio_verificable")]
    public async Task Kardex_completo()
    {
        var fx = new AcademicTestFixture();
        var ana = fx.AddStudent("st1", 1001, "Ana Pérez", 6);
        for (var t = 1; t <= 6; t++)
        {
            fx.AddFrozenCard(ana, t, 8m + (t * 0.3m));
        }

        var issued = Substitute.For<IIssuedDocumentRepository>();
        var pdf = Substitute.For<IAcademicDocumentPdfGenerator>();
        pdf.GenerateStudiesCertificate(Arg.Any<StudiesCertificatePdfModel>()).Returns([1, 2, 3]);

        var result = await KardexHandler(fx, issued, pdf).HandleAsync(new IssueKardexCommand(ana.Id), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ContentType.ShouldBe("application/pdf");
        pdf.Received(1).GenerateStudiesCertificate(Arg.Is<StudiesCertificatePdfModel>(m => m.Terms.Count == 6 && m.Folio.StartsWith("ITS-K-"))); // ADR-037
        await issued.Received(1).AddAsync(Arg.Is<IssuedDocument>(d => d.Type == DocumentType.Kardex && d.StudentId == ana.Id), Arg.Any<CancellationToken>());
    }

    private static IssueKardexCommandHandler KardexHandler(
        AcademicTestFixture fx, IIssuedDocumentRepository issued, IAcademicDocumentPdfGenerator? pdf = null) =>
        new(fx.Users, fx.Offerings, fx.ReportCards, issued, fx.RegionScope, fx.CurrentUser,
            pdf ?? Substitute.For<IAcademicDocumentPdfGenerator>(), fx.Clock);
}
