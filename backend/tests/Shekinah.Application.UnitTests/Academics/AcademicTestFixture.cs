using NSubstitute;
using Shekinah.Application.Abstractions;
using Shekinah.Application.Academics;
using Shekinah.Application.Academics.Grading;
using Shekinah.Domain.Academics;
using Shekinah.Domain.Academics.ReportCards;
using Shekinah.Domain.Catalog;
using Shekinah.Domain.Common;
using Shekinah.Domain.Identity;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Application.UnitTests.Academics;

/// <summary>
/// Escenario en memoria para los handlers del rediseño de calificaciones (ADR-021): una región
/// Virtual, un periodo activo, materias cuatrimestrales por término y alumnos. Ofertas y boletas
/// viven en repositorios en memoria con estado; el resto son dobles de NSubstitute. Cero Mongo.
/// </summary>
internal sealed class AcademicTestFixture
{
    public AcademicTestFixture()
    {
        Region = Region.Create("r1", 1, "Cuautla", [Modality.Online, Modality.Onsite]).Value;
        Period = AcademicPeriod.Open(
            "p1", PeriodCode.Create("20260901").Value, "Septiembre–Diciembre 2026",
            DateRange.Create(new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc)).Value,
            "admin", Clock).Value;

        Users.GetActiveStudentsInRegionAsync(Arg.Any<string>(), Arg.Any<TermNumber?>(), Arg.Any<CancellationToken>())
            .Returns(ci => (IReadOnlyList<User>)Students
                .Where(s => s.Region!.Id == ci.ArgAt<string>(0) && !s.Academic!.IsGraduated
                            && (ci.ArgAt<TermNumber?>(1) is not { } t || s.Academic.CurrentTerm.Value == t.Value))
                .ToList());
        Users.GetActiveStudentsByPlanAndTermAsync(Arg.Any<StudyPlan>(), Arg.Any<TermNumber>(), Arg.Any<CancellationToken>())
            .Returns(ci => (IReadOnlyList<User>)Students
                .Where(s => s.Academic!.Plan == ci.ArgAt<StudyPlan>(0) && !s.Academic.IsGraduated && s.Academic.CurrentTerm.Value == ci.ArgAt<TermNumber>(1).Value)
                .ToList());
        Users.GetByIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci => Students.FirstOrDefault(s => s.Id == ci.ArgAt<string>(0)));

        SubjectRepository.GetByTermAndPlanAsync(Arg.Any<TermNumber>(), Arg.Any<StudyPlan>(), Arg.Any<CancellationToken>())
            .Returns(ci => (IReadOnlyList<Subject>)Subjects
                .Where(s => s.TermNumber?.Value == ci.ArgAt<TermNumber>(0).Value && s.Plan == ci.ArgAt<StudyPlan>(1))
                .ToList());

        SubjectRepository.GetByPlanAsync(Arg.Any<StudyPlan>(), Arg.Any<CancellationToken>())
            .Returns(ci => (IReadOnlyList<Subject>)Subjects.Where(s => s.Plan == ci.ArgAt<StudyPlan>(0)).ToList());

        Regions.GetByIdAsync("r1", Arg.Any<CancellationToken>()).Returns(Region);
        Periods.GetActiveAsync(Arg.Any<CancellationToken>()).Returns(_ => Period);

        CurrentUser.UserId.Returns("admin");
        CurrentUser.Role.Returns(UserRole.Administrator);
        CurrentUser.ExtraRoles.Returns([]);
        RegionScope.ResolveMandatoryRegionId().Returns((string?)null);
    }

    public FixedClock Clock { get; } = new();

    public Region Region { get; }

    public AcademicPeriod Period { get; }

    public List<Subject> Subjects { get; } = [];

    public List<User> Students { get; } = [];

    public IUserRepository Users { get; } = Substitute.For<IUserRepository>();

    public ISubjectRepository SubjectRepository { get; } = Substitute.For<ISubjectRepository>();

    public IRegionRepository Regions { get; } = Substitute.For<IRegionRepository>();

    public IAcademicPeriodRepository Periods { get; } = Substitute.For<IAcademicPeriodRepository>();

    public ICurrentUser CurrentUser { get; } = Substitute.For<ICurrentUser>();

    public IRegionScopeResolver RegionScope { get; } = Substitute.For<IRegionScopeResolver>();

    public InMemoryOfferingRepository Offerings { get; } = new();

    public InMemoryReportCardRepository ReportCards { get; } = new();

    public GradeGroupResolver Resolver => new(Users, SubjectRepository, Regions, Periods);

    public CurriculumEnrollmentService Curriculum => new(Offerings, SubjectRepository, Periods, Users, Clock);

    public Subject AddSubject(string id, string name, int term, int order, StudyPlan plan = StudyPlan.Quarterly)
    {
        var prefix = plan == StudyPlan.Semester ? "S" : "C";
        var subject = Subject.CreateQuarterly(id, $"{prefix}{term}-{order:00}", name, TermNumber.Create(term).Value, order, plan: plan).Value;
        Subjects.Add(subject);
        return subject;
    }

    public User AddStudent(string id, int enrollmentNumber, string fullName, int term, StudyPlan plan = StudyPlan.Quarterly, Modality modality = Modality.Online)
    {
        var profile = PersonalProfile.Create(
            PersonName.Create(fullName).Value, Email.Create($"{id}@example.com").Value, PhoneNumber.Create("5512345678").Value,
            new DateOnly(1990, 1, 1), "Soltero", Address.Create("Calle 1", "Centro", "Loc", "Municipio").Value,
            ChurchInfo.Create("Iglesia", Address.Create("Calle 2", "Centro", "Loc", "Municipio").Value, "Pastor", "1 año", MinistryRole.None).Value,
            EducationLevel.Create(SchoolingLevel.HighSchool, null).Value, "Ninguna", "Servir").Value;
        var student = User.CreateStudentManually(
            id, EnrollmentNumber.Create(enrollmentNumber).Value, $"ITS/V/{enrollmentNumber:00000}", profile, modality,
            new RegionRef(Region.Id, Region.LegacyCode, Region.Name), plan, TermNumber.Create(term).Value, "hash", Clock).Value;
        Students.Add(student);
        return student;
    }

    /// <summary>Boleta congelada directa (sin pasar por la promoción), para armar historiales.</summary>
    public TermReportCard AddFrozenCard(User student, int term, params decimal[] grades)
    {
        var lines = grades.Select((g, i) => new ReportCardLine($"t{term}s{i}", $"Materia {term}.{i}", i, g, false)).ToList();
        var card = TermReportCard.Freeze(
            $"card-{student.Id}-{term}", DocumentFolio.New(DocumentType.ReportCard, Clock.UtcNow),
            new ReportCardStudentSnapshot(student.Id, student.EnrollmentNumber.Value, student.Matricula, student.Profile.FullName.FullName,
                student.Modality, student.Region!.Id, student.Region.Name, StudyPlan.Quarterly),
            Period.Id, Period.Name, term, lines, "admin", Clock).Value;
        ReportCards.Items.Add(card);
        return card;
    }
}

internal sealed class FixedClock : IClock
{
    public DateTime UtcNow => new(2026, 12, 15, 18, 0, 0, DateTimeKind.Utc);
}

/// <summary>Repositorio de ofertas en memoria: guarda las mismas instancias (como haría Mongo con un documento por oferta).</summary>
internal sealed class InMemoryOfferingRepository : ICourseOfferingRepository
{
    public List<CourseOffering> Items { get; } = [];

    public int Updates { get; private set; }

    public Task<CourseOffering?> GetByIdAsync(string id, CancellationToken ct) => Task.FromResult(Items.FirstOrDefault(o => o.Id == id));

    public Task<CourseOffering?> FindAsync(string periodId, string subjectId, string regionId, CancellationToken ct) =>
        Task.FromResult(Items.FirstOrDefault(o => o.Period.Id == periodId && o.Subject.Id == subjectId && o.Region.Id == regionId));

    public Task<IReadOnlyList<CourseOffering>> GetByPeriodAsync(string periodId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<CourseOffering>>(Items.Where(o => o.Period.Id == periodId).ToList());

    public Task<IReadOnlyList<CourseOffering>> GetByTeacherAndPeriodAsync(string teacherId, string periodId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<CourseOffering>>([]);

    public Task<IReadOnlyList<CourseOffering>> GetByStudentAndPeriodAsync(string studentId, string periodId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<CourseOffering>>(Items.Where(o => o.Period.Id == periodId && o.Enrollments.Any(e => e.StudentId == studentId)).ToList());

    public Task<IReadOnlyList<CourseOffering>> GetByStudentAsync(string studentId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<CourseOffering>>(Items.Where(o => o.Enrollments.Any(e => e.StudentId == studentId)).ToList());

    public Task<IReadOnlyList<CourseOffering>> GetBySubjectsAndRegionAsync(IReadOnlyCollection<string> subjectIds, string regionId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<CourseOffering>>(Items.Where(o => subjectIds.Contains(o.Subject.Id) && o.Region.Id == regionId).ToList());

    public Task<bool> AnyGradeForSubjectAsync(string subjectId, CancellationToken ct) =>
        Task.FromResult(Items.Any(o => o.Subject.Id == subjectId && o.Enrollments.Any(e => e.Grade is not null)));

    public Task AddAsync(CourseOffering offering, CancellationToken ct)
    {
        Items.Add(offering);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(CourseOffering offering, CancellationToken ct)
    {
        Updates++;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string id, CancellationToken ct)
    {
        Items.RemoveAll(o => o.Id == id);
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryReportCardRepository : ITermReportCardRepository
{
    public List<TermReportCard> Items { get; } = [];

    public Task<TermReportCard?> GetByIdAsync(string id, CancellationToken ct) => Task.FromResult(Items.FirstOrDefault(c => c.Id == id));

    public Task<TermReportCard?> GetByFolioAsync(string folio, CancellationToken ct) => Task.FromResult(Items.FirstOrDefault(c => c.Folio == folio));

    public Task<TermReportCard?> GetByStudentAndTermAsync(string studentId, int term, CancellationToken ct) =>
        Task.FromResult(Items.FirstOrDefault(c => c.Student.StudentId == studentId && c.Term == term));

    public Task<IReadOnlyList<TermReportCard>> GetByStudentAsync(string studentId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<TermReportCard>>(Items.Where(c => c.Student.StudentId == studentId).ToList());

    public Task<IReadOnlyList<TermReportCard>> GetByTermAsync(int term, Modality modality, StudyPlan plan, string? regionId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<TermReportCard>>(Items.Where(c => c.Term == term && c.Student.Modality == modality && c.Student.Plan == plan && (regionId is null || c.Student.RegionId == regionId)).ToList());

    public Task AddAsync(TermReportCard card, CancellationToken ct)
    {
        Items.Add(card);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(TermReportCard card, CancellationToken ct) => Task.CompletedTask;
}
