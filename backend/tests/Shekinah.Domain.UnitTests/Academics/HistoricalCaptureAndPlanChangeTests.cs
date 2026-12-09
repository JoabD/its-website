using Shekinah.Domain.Academics;
using Shekinah.Domain.Academics.Policies;
using Shekinah.Domain.Academics.ReportCards;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;
using Shouldly;
using Xunit;

namespace Shekinah.Domain.UnitTests.Academics;

/// <summary>RN-33 (captura histórica) y RN-34 (cambio de plan del alumno) — ADR-024.</summary>
public class HistoricalCaptureAndPlanChangeTests
{
    private static readonly string[] Curriculum = ["a", "b", "c"];

    // ------------------------------------------------------------------------------- RN-33

    [Fact(DisplayName = "RN_33_Captura_historica_solo_para_terminos_anteriores_al_actual")]
    public void RN_33_Solo_terminos_anteriores()
    {
        var clock = new TestClock();
        var third = AcademicState.StartManual(StudyPlan.Semester, TermNumber.Create(3).Value, clock).Value;

        HistoricalCapturePolicy.Check(third, 1, false, Curriculum, ["a"]).IsSuccess.ShouldBeTrue();
        HistoricalCapturePolicy.Check(third, 2, false, Curriculum, []).IsSuccess.ShouldBeTrue();
        HistoricalCapturePolicy.Check(third, 3, false, Curriculum, ["a"]).Error.Code.ShouldBe("HistoricalCapture.NotAPastTerm");
        HistoricalCapturePolicy.Check(third, 5, false, Curriculum, ["a"]).Error.Code.ShouldBe("HistoricalCapture.NotAPastTerm");
        HistoricalCapturePolicy.Check(third, 0, false, Curriculum, ["a"]).Error.Code.ShouldBe("HistoricalCapture.InvalidTerm");

        // Un egresado puede completar cualquiera de sus 6 términos.
        var graduated = AcademicState.Rehydrate(StudyPlan.Semester, TermNumber.Graduated, clock.UtcNow, clock.UtcNow);
        HistoricalCapturePolicy.Check(graduated, 6, false, Curriculum, ["a"]).IsSuccess.ShouldBeTrue();

        HistoricalCapturePolicy.Check(null, 1, false, Curriculum, ["a"]).Error.Code.ShouldBe("HistoricalCapture.NotAStudent");
    }

    [Fact(DisplayName = "RN_33_Captura_historica_se_rechaza_si_el_termino_ya_tiene_boleta_o_materias_ajenas")]
    public void RN_33_Rechazos()
    {
        var third = AcademicState.StartManual(StudyPlan.Semester, TermNumber.Create(3).Value, new TestClock()).Value;

        HistoricalCapturePolicy.Check(third, 1, reportCardExists: true, Curriculum, ["a"]).Error.Code.ShouldBe("HistoricalCapture.AlreadyFrozen");
        HistoricalCapturePolicy.Check(third, 1, false, [], []).Error.Code.ShouldBe("HistoricalCapture.NoSubjects");
        HistoricalCapturePolicy.Check(third, 1, false, Curriculum, ["a", "zz"]).Error.Code.ShouldBe("HistoricalCapture.SubjectNotInCurriculum");
        HistoricalCapturePolicy.Check(third, 1, false, Curriculum, ["a", "a"]).Error.Code.ShouldBe("HistoricalCapture.DuplicatedSubject");
    }

    [Fact(DisplayName = "RN_33_Boleta_historica_lleva_etiqueta_libre_sin_periodo_del_sistema_y_conserva_lo_capturado")]
    public void RN_33_Boleta_historica()
    {
        var clock = new TestClock();
        var adjusted = Grade.Create(5.5m).Value;
        var card = TermReportCard.CaptureHistorical(
            "c1", DocumentFolio.New(DocumentType.ReportCard, clock.UtcNow), Snapshot(), "  Enero–Abril 2025 ", 1,
            [
                new ReportCardLine("a", "Pentateuco", 1, 8.6m, false, 8.6m),
                new ReportCardLine("b", "Homilética", 2, adjusted.Value, false, adjusted.CapturedValue),
                new ReportCardLine("c", "Griego", 3, Grade.Floor, true, Grade.Floor),
            ],
            "admin", clock).Value;

        card.IsHistorical.ShouldBeTrue();
        card.PeriodId.ShouldBeEmpty();
        card.PeriodName.ShouldBe("Enero–Abril 2025");
        card.Average.ShouldBe(7.5m); // (8.6 + 7 + 7) / 3 = 7.53 → truncado
        card.Lines.Single(l => l.SubjectId == "b").IsAdjusted.ShouldBeTrue();
        card.Lines.Single(l => l.SubjectId == "b").CapturedValue.ShouldBe(5.5m);
        card.HasNotPresentedSubjects.ShouldBeTrue();
        card.Folio.ShouldStartWith("ITS-B-");

        // Después de congelada, solo cambia por corrección (RN-29), igual que cualquier boleta.
        card.Correct("c", Grade.Create(9m).Value, "Constancia de examen en expediente", "admin", clock).IsSuccess.ShouldBeTrue();
        card.Revision.ShouldBe(2);
        card.IsHistorical.ShouldBeTrue();
    }

    [Fact(DisplayName = "RN_33_Boleta_historica_exige_etiqueta_de_periodo")]
    public void RN_33_Etiqueta_requerida()
    {
        var clock = new TestClock();
        ReportCardLine[] lines = [new("a", "A", 1, 8m, false)];

        TermReportCard.CaptureHistorical("c1", "F", Snapshot(), "  ", 1, lines, "admin", clock).Error.Code.ShouldBe("TermReportCard.PeriodLabelRequired");
        TermReportCard.CaptureHistorical("c1", "F", Snapshot(), new string('x', 81), 1, lines, "admin", clock)
            .Error.Code.ShouldBe("TermReportCard.PeriodLabelTooLong");

        // Una boleta normal (por "Promover") sigue exigiendo periodo del sistema.
        TermReportCard.Freeze("c1", "F", Snapshot(), "", "P", 1, lines, "admin", clock).Error.Code.ShouldBe("TermReportCard.Incomplete");
        TermReportCard.Freeze("c1", "F", Snapshot(), "p1", "P", 1, lines, "admin", clock).Value.IsHistorical.ShouldBeFalse();
    }

    // ------------------------------------------------------------------------------- RN-34

    [Fact(DisplayName = "RN_34_Cambio_de_plan_conserva_el_termino_en_curso")]
    public void RN_34_Cambio_de_plan()
    {
        var clock = new TestClock();
        var student = NewStudent(StudyPlan.Quarterly, 3, clock);
        var enrolledAt = student.Academic!.EnrolledAtUtc;

        student.ChangeStudentPlan(StudyPlan.Semester, hasFrozenReportCards: false).IsSuccess.ShouldBeTrue();

        student.Academic!.Plan.ShouldBe(StudyPlan.Semester);
        student.Academic.CurrentTerm.Value.ShouldBe(3);
        student.Academic.EnrolledAtUtc.ShouldBe(enrolledAt);
    }

    [Fact(DisplayName = "RN_34_Cambio_de_plan_no_procede_con_boletas_congeladas_egresado_o_mismo_plan")]
    public void RN_34_Rechazos()
    {
        var clock = new TestClock();
        NewStudent(StudyPlan.Quarterly, 3, clock).ChangeStudentPlan(StudyPlan.Quarterly, false).Error.Code.ShouldBe("User.SamePlan");
        NewStudent(StudyPlan.Quarterly, 3, clock).ChangeStudentPlan(StudyPlan.Semester, true).Error.Code.ShouldBe("User.PlanLockedByReportCards");

        var graduate = NewStudent(StudyPlan.Quarterly, 6, clock);
        graduate.PromoteTerm(clock);
        graduate.ChangeStudentPlan(StudyPlan.Semester, false).Error.Code.ShouldBe("User.AlreadyGraduated");
    }

    [Fact(DisplayName = "RN_34_Al_cambiar_de_plan_solo_se_retiran_inscripciones_sin_calificacion")]
    public void RN_34_Retiro_de_inscripciones()
    {
        var clock = new TestClock();
        var offering = CourseOffering.CreatePending(
            "o1", new PeriodRef("p1", "20260101"), new SubjectRef("s1", "Pentateuco", 3), new RegionRefAcademics("r1", 1, "Región")).Value;
        offering.Enroll("st1", 1001, "Ana", TermNumber.Create(3).Value, clock);
        offering.Enroll("st2", 1002, "Luis", TermNumber.Create(3).Value, clock);
        offering.RecordGrade("st2", Grade.Create(9m).Value, "admin", clock);

        offering.RemoveUngradedEnrollment("st1").Value.ShouldBeTrue();
        offering.RemoveUngradedEnrollment("st1").Value.ShouldBeFalse(); // ya no estaba
        offering.RemoveUngradedEnrollment("st2").Error.Code.ShouldBe("CourseOffering.EnrollmentGraded");
        offering.Enrollments.Select(e => e.StudentId).ShouldBe(["st2"]);
    }

    private static User NewStudent(StudyPlan plan, int term, TestClock clock) => User.CreateStudentManually(
        "s1", EnrollmentNumber.Create(3101).Value, "ITS/P/03101", TestProfiles.Valid(), Modality.Onsite,
        new RegionRef("r1", 1, "Región"), plan, TermNumber.Create(term).Value, "hash", clock).Value;

    private static ReportCardStudentSnapshot Snapshot() =>
        new("s1", 1001, "ITS/SM/00001", "Ana Pérez", Modality.Onsite, "r1", "Morelia", StudyPlan.Semester);
}
