using Shekinah.Domain.Academics;
using Shekinah.Domain.Academics.Policies;
using Shekinah.Domain.Academics.ReportCards;
using Shekinah.Domain.Catalog;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;
using Shouldly;
using Xunit;

namespace Shekinah.Domain.UnitTests.Academics;

/// <summary>Reglas RN-25 a RN-32 del rediseño de calificaciones (ADR-021).</summary>
public class GradesRedesignTests
{
    [Fact(DisplayName = "RN_25_Calificacion_acepta_un_decimal_y_rechaza_dos")]
    public void RN_25_Acepta_un_decimal()
    {
        Grade.Create(8.5m).Value.Value.ShouldBe(8.5m);
        Grade.Create(10m).IsSuccess.ShouldBeTrue();
        Grade.Create(0m).IsSuccess.ShouldBeTrue();

        Grade.Create(8.55m).Error.Code.ShouldBe("Grade.TooManyDecimals");
        Grade.Create(10.1m).Error.Code.ShouldBe("Grade.OutOfRange");
        Grade.Create(-0.5m).Error.Code.ShouldBe("Grade.OutOfRange");
    }

    [Fact(DisplayName = "RN_25_Valor_menor_a_7_se_guarda_como_7_y_conserva_el_capturado")]
    public void RN_25_Piso_de_siete()
    {
        var grade = Grade.Create(5.5m).Value;

        grade.Value.ShouldBe(7m);
        grade.CapturedValue.ShouldBe(5.5m);
        grade.IsAdjusted.ShouldBeTrue();

        var normal = Grade.Create(7.2m).Value;
        normal.Value.ShouldBe(7.2m);
        normal.IsAdjusted.ShouldBeFalse();
    }

    [Fact(DisplayName = "RN_26_No_existe_reprobada_toda_calificacion_valida_cuenta_igual")]
    public void RN_26_Sin_aprobada_reprobada()
    {
        // Ya no existe Grade.IsPassing ni Grade.PassingValue: lo único que se distingue es
        // "calificada" (Grade no nulo) vs. "pendiente" (Grade nulo).
        typeof(Grade).GetProperty("IsPassing").ShouldBeNull();
        typeof(Grade).GetField("PassingValue").ShouldBeNull();

        var offering = NewOffering();
        offering.Enroll("s1", 1001, "Ana", TermNumber.First, new TestClock());
        offering.Enrollments[0].Grade.ShouldBeNull(); // pendiente

        offering.RecordGrade("s1", Grade.Create(3m).Value, "admin", new TestClock()).IsSuccess.ShouldBeTrue();
        offering.Enrollments[0].Grade!.Value.ShouldBe(7m); // calificada (ajustada), nunca "reprobada"
    }

    [Fact(DisplayName = "RN_27_Al_promover_materia_sin_calificacion_queda_en_7_no_presento")]
    public void RN_27_No_presento()
    {
        var clock = new TestClock();
        var offering = NewOffering();
        offering.Enroll("s1", 1001, "Ana", TermNumber.First, clock);
        offering.Enroll("s2", 1002, "Luis", TermNumber.First, clock);
        offering.RecordGrade("s2", Grade.Create(9m).Value, "admin", clock);

        offering.MarkNotPresented("s1", "admin", clock).Value.ShouldBeTrue();
        offering.MarkNotPresented("s2", "admin", clock).Value.ShouldBeFalse(); // ya tenía calificación: no se toca

        var s1 = offering.Enrollments.Single(e => e.StudentId == "s1");
        s1.Grade!.Value.ShouldBe(7m);
        s1.NotPresented.ShouldBeTrue();
        offering.Enrollments.Single(e => e.StudentId == "s2").Grade!.Value.ShouldBe(9m);

        // Capturar después una calificación real quita la marca.
        offering.RecordGrade("s1", Grade.Create(8m).Value, "admin", clock);
        offering.Enrollments.Single(e => e.StudentId == "s1").NotPresented.ShouldBeFalse();
    }

    [Theory(DisplayName = "RN_28_Promedio_es_media_truncada_a_un_decimal")]
    [InlineData(new[] { 8.0, 9.0, 9.0 }, 8.6)] // 8.666… ⇒ 8.6 (no 8.7)
    [InlineData(new[] { 10.0, 9.9 }, 9.9)]     // 9.95 ⇒ 9.9
    [InlineData(new[] { 7.0 }, 7.0)]
    public void RN_28_Promedio_truncado(double[] grades, double expected)
    {
        GradeAveragePolicy.Average(grades.Select(g => (decimal)g)).ShouldBe((decimal)expected);
    }

    [Fact(DisplayName = "RN_28_Sin_calificaciones_no_hay_promedio")]
    public void RN_28_Sin_promedio() => GradeAveragePolicy.Average([]).ShouldBeNull();

    [Fact(DisplayName = "RN_29_Boleta_congelada_calcula_promedio_y_solo_cambia_con_correccion_registrada")]
    public void RN_29_Boleta_congelada()
    {
        var clock = new TestClock();
        var card = TermReportCard.Freeze(
            "c1", DocumentFolio.New(DocumentType.ReportCard, clock.UtcNow), Snapshot(), "p1", "Enero–Abril 2026", 1,
            [new ReportCardLine("a", "Pentateuco", 1, 8m, false), new ReportCardLine("b", "Homilética", 2, 7m, true), new ReportCardLine("c", "Griego", 3, 9m, false)],
            "admin", clock).Value;

        card.Average.ShouldBe(8.0m);
        card.Revision.ShouldBe(1);
        card.HasNotPresentedSubjects.ShouldBeTrue();
        card.Folio.ShouldStartWith("ITS-B-");

        card.Correct("b", Grade.Create(10m).Value, "", "admin", clock).Error.Code.ShouldBe("TermReportCard.ReasonRequired");

        card.Correct("b", Grade.Create(10m).Value, "Presentó examen extemporáneo", "admin", clock).IsSuccess.ShouldBeTrue();
        card.Average.ShouldBe(9.0m);
        card.Revision.ShouldBe(2);
        card.HasNotPresentedSubjects.ShouldBeFalse();
        card.Corrections.Single().PreviousGrade.ShouldBe(7m);
        card.Corrections.Single().PreviousNotPresented.ShouldBeTrue();
    }

    [Fact(DisplayName = "RN_29_Boleta_requiere_materias_y_calificaciones_validas")]
    public void RN_29_Boleta_invalida()
    {
        var clock = new TestClock();
        TermReportCard.Freeze("c1", "F", Snapshot(), "p1", "P", 1, [], "admin", clock).Error.Code.ShouldBe("TermReportCard.NoSubjects");
        TermReportCard.Freeze("c1", "F", Snapshot(), "p1", "P", 7, [new ReportCardLine("a", "A", 1, 8m, false)], "admin", clock)
            .Error.Code.ShouldBe("TermReportCard.InvalidTerm");
        TermReportCard.Freeze("c1", "F", Snapshot(), "p1", "P", 1, [new ReportCardLine("a", "A", 1, 6m, false)], "admin", clock)
            .Error.Code.ShouldBe("TermReportCard.InvalidGrade");
    }

    [Fact(DisplayName = "RN_30_Kardex_oficial_solo_con_las_6_boletas_o_egresado")]
    public void RN_30_Kardex_oficial()
    {
        OfficialKardexPolicy.MissingTerms([1, 2, 3], isGraduated: false).ShouldBe([4, 5, 6]);
        OfficialKardexPolicy.IsAvailable([1, 2, 3, 4, 5, 6], isGraduated: false).ShouldBeTrue();
        OfficialKardexPolicy.IsAvailable([], isGraduated: true).ShouldBeTrue();
    }

    [Fact(DisplayName = "RN_31_Inscripcion_automatica_toma_solo_materias_activas_del_plan_y_termino_del_alumno")]
    public void RN_31_Curriculo_del_alumno()
    {
        var clock = new TestClock();
        var student = User.CreateStudentManually(
            "s1", EnrollmentNumber.Create(3001).Value, "ITS/T/03001", TestProfiles.Valid(), Modality.Onsite,
            new RegionRef("r1", 1, "Región"), StudyPlan.Semester, TermNumber.Create(2).Value, "hash", clock).Value;

        var inactive = Subject.CreateQuarterly("x3", "S2-03", "Inactiva", TermNumber.Create(2).Value, 3, plan: StudyPlan.Semester).Value;
        inactive.Deactivate();
        var subjects = new[]
        {
            Subject.CreateQuarterly("x1", "S2-01", "Homilética", TermNumber.Create(2).Value, 2, plan: StudyPlan.Semester).Value,
            Subject.CreateQuarterly("x2", "S2-02", "Pneumatología", TermNumber.Create(2).Value, 1, plan: StudyPlan.Semester).Value,
            inactive,
            Subject.CreateQuarterly("x4", "C2-01", "Cuatrimestral", TermNumber.Create(2).Value, 1, plan: StudyPlan.Quarterly).Value,
            Subject.CreateQuarterly("x5", "S3-01", "Otro semestre", TermNumber.Create(3).Value, 1, plan: StudyPlan.Semester).Value,
        };

        CurriculumEnrollmentPolicy.SubjectsFor(student, subjects).Select(s => s.Id).ShouldBe(["x2", "x1"]);
        CurriculumEnrollmentPolicy.PlanFor(Modality.Onsite).ShouldBe(StudyPlan.Semester);
        CurriculumEnrollmentPolicy.PlanFor(Modality.Online).ShouldBe(StudyPlan.Quarterly);
        CurriculumEnrollmentPolicy.PlanFor(Modality.Diploma).ShouldBeNull();
    }

    [Fact(DisplayName = "RN_32_Promover_sube_un_termino_6_pasa_a_egresado_y_egresado_no_se_promueve")]
    public void RN_32_Promocion()
    {
        var clock = new TestClock();
        var student = User.CreateStudentManually(
            "s1", EnrollmentNumber.Create(3002).Value, "ITS/T/03002", TestProfiles.Valid(), Modality.Online,
            new RegionRef("r1", 1, "Región"), StudyPlan.Quarterly, TermNumber.Create(6).Value, "hash", clock).Value;

        student.PromoteTerm(clock).IsSuccess.ShouldBeTrue();
        student.Academic!.IsGraduated.ShouldBeTrue();
        student.PromoteTerm(clock).Error.Code.ShouldBe("User.AlreadyGraduated");
    }

    private static CourseOffering NewOffering() => CourseOffering.CreatePending(
        Guid.NewGuid().ToString(), new PeriodRef("p1", "20260101"), new SubjectRef("s1", "Pentateuco", 1),
        new RegionRefAcademics("r1", 1, "Región")).Value;

    private static ReportCardStudentSnapshot Snapshot() =>
        new("s1", 1001, "ITS/SM/00001", "Ana Pérez", Modality.Online, "r1", "Virtual", StudyPlan.Quarterly);
}
