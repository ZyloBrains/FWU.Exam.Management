using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Entities.Subjects;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// FWUEMIS parity P2: every component of a subject must reach its own pass mark.
/// Theory, practical and internal marks are judged separately; a subject whose
/// component falls short is failed with the scheme's fail grade and 0 points even
/// when the total percentage would land in a pass band.
/// </summary>
public class ComponentPassRuleTests
{
    private static GradingScheme Scheme(int id, params (string Letter, decimal Min, decimal Max, decimal Point, bool IsPass)[] bands)
    {
        var scheme = new GradingScheme { Id = id, Name = $"Scheme {id}", IsActive = true };
        foreach (var (letter, min, max, point, isPass) in bands)
        {
            scheme.GradeDefinitions.Add(new GradeDefinition
            {
                Id = scheme.GradeDefinitions.Count + 1,
                GradeLetter = letter,
                MinPercentage = min,
                MaxPercentage = max,
                GradePoint = point,
                IsPass = isPass,
                DisplayOrder = scheme.GradeDefinitions.Count + 1,
                Remark = isPass ? "Pass" : "Fail",
                GradingSchemeId = id
            });
        }
        return scheme;
    }

    private static void SeedScheme(AppDbContext ctx)
    {
        TestData.SeedBase(ctx);
        ctx.GradingSchemes.Add(Scheme(1,
            ("A", 80, 100, 4.0m, true),
            ("B", 60, 79, 3.0m, true),
            ("C", 40, 59, 2.0m, true),
            ("F", 0, 39, 0.0m, false)));
        ctx.GradingSchemePrograms.Add(new GradingSchemeProgram { GradingSchemeId = 1, ProgramId = TestData.ProgramId, IsActive = true });
    }

    /// <summary>Theory 60 (pass 24), internal 40 (pass 16), practical 50 (pass 20).</summary>
    private static SubjectOffering Offering(bool practical = false) => new()
    {
        Id = 902,
        TenantId = TestData.TenantId,
        ProgramId = TestData.ProgramId,
        HasTheory = true,
        HasInternal = true,
        HasPractical = practical,
        TheoryFullMarks = 60,
        TheoryPassMarks = 24,
        InternalTheoryFullMarks = 40,
        InternalTheoryPassMarks = 16,
        PracticalFullMarks = practical ? 50 : null,
        PracticalPassMarks = practical ? 20 : null
    };

    [Fact]
    public void IsStudentPassing_JudgesInternalMarksAgainstTheirOwnPassMark()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx => TestData.SeedBase(ctx));
        var service = new GradeCalculationService(db.Context);

        Assert.False(service.IsStudentPassing(50, null, 10, Offering()));
        Assert.True(service.IsStudentPassing(50, null, 16, Offering()));
        // A component not yet entered is not judged.
        Assert.True(service.IsStudentPassing(50, null, null, Offering()));
        // The two-mark overload still works and ignores internal marks.
        Assert.True(service.IsStudentPassing(50, null, Offering()));
    }

    [Fact]
    public void IsStudentPassing_IgnoresInternalMarks_WhenTheSubjectHasNone()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx => TestData.SeedBase(ctx));
        var service = new GradeCalculationService(db.Context);
        var offering = Offering();
        offering.HasInternal = false;

        Assert.True(service.IsStudentPassing(50, null, 3, offering));
    }

    [Fact]
    public void AssignGrades_TheoryBelowPass_FailsEvenWhenTheTotalIsAPassBand()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedScheme);
        var service = new GradeCalculationService(db.Context);

        // 20 + 38 = 58 of 100: a C by the total, but theory 20 is under its pass mark 24.
        var result = new ExamSubjectResult { ObtainedMarksTheory = 20, ObtainedMarksTheoryInternal = 38 };
        service.AssignGrades(result, Offering());

        Assert.Equal("F", result.GradeLetter);
        Assert.Equal("Fail", result.Remarks);
        Assert.Equal(58f, result.ObtainedMarks);
        Assert.Equal(MarkStatus.Normal, result.MarkStatus);
    }

    [Fact]
    public void AssignGrades_InternalBelowPass_FailsEvenWithStrongTheoryMarks()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedScheme);
        var service = new GradeCalculationService(db.Context);

        // 55 + 10 = 65 of 100: a B by the total, but internal 10 is under its pass mark 16.
        var result = new ExamSubjectResult { ObtainedMarksTheory = 55, ObtainedMarksTheoryInternal = 10 };
        service.AssignGrades(result, Offering());

        Assert.Equal("F", result.GradeLetter);
        Assert.Equal("Fail", result.Remarks);
    }

    [Fact]
    public void AssignGrades_EveryComponentAtOrAboveItsPassMark_GradesByTheTotal()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedScheme);
        var service = new GradeCalculationService(db.Context);

        var result = new ExamSubjectResult { ObtainedMarksTheory = 24, ObtainedMarksTheoryInternal = 16 };
        service.AssignGrades(result, Offering());

        Assert.Equal("C", result.GradeLetter);
        Assert.Equal("Pass", result.Remarks);
    }

    [Fact]
    public void AssignGrades_Supplementary_InternalBelowPassFailsAndGetsTheFailGrade()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedScheme);
        var service = new GradeCalculationService(db.Context);

        var result = new ExamSubjectResult { ObtainedMarksTheory = 50, ObtainedMarksTheoryInternal = 5, IsSupplementary = true };
        service.AssignGrades(result, Offering(), isSupplementary: true);

        Assert.Equal("F", result.GradeLetter);
        Assert.Equal("Fail", result.Remarks);
    }

    [Fact]
    public void FailingGrade_IsTheSchemesLowestFailBand_OrFWithoutOne()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx => TestData.SeedBase(ctx));
        var service = new GradeCalculationService(db.Context);

        var withBands = Scheme(7,
            ("A", 80, 100, 4.0m, true),
            ("D", 20, 39, 0.0m, false),
            ("NG", 0, 19, 0.0m, false));
        var failing = service.FailingGrade(withBands);
        Assert.Equal("NG", failing.GradeLetter);
        Assert.Equal(0m, failing.GradePoint);
        Assert.False(failing.IsPass);

        var passOnly = Scheme(8, ("S", 0, 100, 3.5m, true));
        Assert.Equal("F", service.FailingGrade(passOnly).GradeLetter);
        Assert.Equal("F", service.FailingGrade(null).GradeLetter);
    }

    [Fact]
    public async Task Publish_ComponentBelowPass_FailsTheStudentWithZeroPoints()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);

            // The seeded offering 101 passes everything in its one pass band; give it
            // real pass marks so a component can fall short.
            var offering = ctx.SubjectOfferings.Local.First(so => so.Id == MarksEntryTestSeed.CurrentOfferingId);
            offering.HasTheory = true;
            offering.HasInternal = true;
            offering.TheoryFullMarks = 60;
            offering.TheoryPassMarks = 24;
            offering.InternalTheoryFullMarks = 40;
            offering.InternalTheoryPassMarks = 16;

            var sr = TestData.StudentRegistration(1, "stu1@test.com");
            sr.StudentAdmissionId = 1;
            ctx.StudentRegistrations.Add(sr);
            ctx.Users.Add(TestData.User("stu-user-1", "stu1@test.com"));
            ctx.StudentAdmissions.Add(TestData.Admission(1, "stu-user-1"));
            ctx.Set<SemesterEnrollment>().Add(TestData.Enrollment(1, 1, 1));
            ctx.ApplicationVouchers.Add(TestData.Voucher(1, 1, MarksEntryTestSeed.ScheduleId));

            var reg = TestData.ExamRegistration(1, MarksEntryTestSeed.ScheduleId, 1);
            reg.Status = RegistrationStatus.CollegeVerified;
            reg.SymbolNumber = "SYM1";
            reg.SemesterEnrollmentId = 1;
            ctx.ExamRegistrations.Add(reg);

            // Theory 20 of 60 is under the pass mark 24 although 20 + 38 = 58 would pass by the total.
            var row = MarksEntryTestSeed.PinnedResult(1, 1,
                MarksEntryTestSeed.CurrentOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial, theory: true);
            row.ObtainedMarksTheory = 20;
            row.ObtainedMarksTheoryInternal = 38;
            ctx.ExamSubjectResults.Add(row);
        });
        var service = new PublishResultsService(db.Context, new GradeCalculationService(db.Context), new TestTenantSettingsService());

        var preview = await service.GetPreviewAsync(MarksEntryTestSeed.ScheduleId, TestData.CollegeId);

        Assert.NotNull(preview);
        var student = Assert.Single(preview.Students);
        Assert.Equal("Fail", student.Result);
        var subject = Assert.Single(student.Subjects);
        Assert.Equal("F", subject.GradeLetter);
        Assert.Equal(0m, subject.GradePoint);
    }
}
