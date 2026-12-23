using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Entities.Subjects;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// FWUEMIS parity P1: a mark may be a status instead of a number. Absent (Abs),
/// Expelled (Exp), Not qualified (NQ) and Withheld (WH) become the grade letter,
/// carry grade point 0, fail the subject, and are read and written by marks entry,
/// publishing and the result import as FWUEMIS wrote them.
/// </summary>
public class MarkStatusTokenTests
{
    // ------------------------------------------------------------------
    // Rules
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("Abs", MarkStatus.Absent)]
    [InlineData("abs", MarkStatus.Absent)]
    [InlineData("AB", MarkStatus.Absent)]
    [InlineData("Absent", MarkStatus.Absent)]
    [InlineData("Exp", MarkStatus.Expelled)]
    [InlineData("ex", MarkStatus.Expelled)]
    [InlineData("NQ", MarkStatus.NotQualified)]
    [InlineData("nq", MarkStatus.NotQualified)]
    [InlineData("WH", MarkStatus.Withheld)]
    [InlineData(" wh ", MarkStatus.Withheld)]
    public void TryParse_ReadsTheLegacySpellings(string text, MarkStatus expected)
    {
        Assert.True(MarkStatusRules.TryParse(text, out var status));
        Assert.Equal(expected, status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("42")]
    [InlineData("F")]
    [InlineData("A+")]
    public void TryParse_RejectsBlanksNumbersAndGrades(string text)
    {
        Assert.False(MarkStatusRules.TryParse(text, out _));
        Assert.False(MarkStatusRules.IsToken(text));
    }

    [Fact]
    public void Token_IsTheFwuemisGradeLetter()
    {
        Assert.Equal("Abs", MarkStatusRules.Token(MarkStatus.Absent));
        Assert.Equal("Exp", MarkStatusRules.Token(MarkStatus.Expelled));
        Assert.Equal("NQ", MarkStatusRules.Token(MarkStatus.NotQualified));
        Assert.Equal("WH", MarkStatusRules.Token(MarkStatus.Withheld));
        Assert.Null(MarkStatusRules.Token(MarkStatus.Normal));
    }

    [Fact]
    public void Combine_FollowsTheFwuemisPrecedence_WithheldOverNotQualifiedOverExpelledOverAbsent()
    {
        Assert.Equal(MarkStatus.Normal, MarkStatusRules.Combine(MarkStatus.Normal, MarkStatus.Normal, MarkStatus.Normal));
        Assert.Equal(MarkStatus.Absent, MarkStatusRules.Combine(MarkStatus.Absent, MarkStatus.Normal, MarkStatus.Normal));
        Assert.Equal(MarkStatus.Expelled, MarkStatusRules.Combine(MarkStatus.Expelled, MarkStatus.Absent, MarkStatus.Normal));
        Assert.Equal(MarkStatus.NotQualified, MarkStatusRules.Combine(MarkStatus.Expelled, MarkStatus.Normal, MarkStatus.NotQualified));
        Assert.Equal(MarkStatus.Withheld, MarkStatusRules.Combine(MarkStatus.Absent, MarkStatus.Withheld, MarkStatus.NotQualified));
    }

    [Fact]
    public void AllowedFor_MatchesWhereFwuemisRecordedEachToken()
    {
        Assert.True(MarkStatusRules.IsAllowed(MarkComponent.Theory, MarkStatus.Expelled));
        Assert.False(MarkStatusRules.IsAllowed(MarkComponent.Theory, MarkStatus.NotQualified));
        Assert.True(MarkStatusRules.IsAllowed(MarkComponent.Practical, MarkStatus.NotQualified));
        Assert.False(MarkStatusRules.IsAllowed(MarkComponent.Practical, MarkStatus.Expelled));
        Assert.True(MarkStatusRules.IsAllowed(MarkComponent.Internal, MarkStatus.Withheld));
        Assert.True(MarkStatusRules.IsAllowed(MarkComponent.Internal, MarkStatus.Normal));
        Assert.Throws<InvalidOperationException>(() => MarkStatusRules.EnsureAllowed(MarkComponent.Theory, MarkStatus.NotQualified));
    }

    // ------------------------------------------------------------------
    // Grading
    // ------------------------------------------------------------------

    private static SubjectOffering Offering(bool internalMarks = true, bool practical = false) => new()
    {
        Id = 901,
        TenantId = TestData.TenantId,
        ProgramId = TestData.ProgramId,
        HasTheory = true,
        HasPractical = practical,
        HasInternal = internalMarks,
        TheoryFullMarks = 60,
        TheoryPassMarks = 24,
        InternalTheoryFullMarks = internalMarks ? 40 : null,
        PracticalFullMarks = practical ? 50 : null,
        PracticalPassMarks = practical ? 20 : null
    };

    [Fact]
    public void AssignGrades_TheoryAbsent_GradeIsTheTokenAndTheTypedNumberIsDropped()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx => TestData.SeedBase(ctx));
        var service = new GradeCalculationService(db.Context);

        var result = new ExamSubjectResult
        {
            ObtainedMarksTheory = 45,
            ObtainedMarksTheoryConfirm = 45,
            ObtainedMarksTheoryInternal = 30,
            TheoryMarkStatus = MarkStatus.Absent
        };

        service.AssignGrades(result, Offering());

        Assert.Null(result.ObtainedMarksTheory);
        Assert.Null(result.ObtainedMarksTheoryConfirm);
        Assert.Equal(30f, result.ObtainedMarksTheoryInternal);
        Assert.Equal(MarkStatus.Absent, result.MarkStatus);
        Assert.Equal("Abs", result.GradeLetter);
        Assert.Equal("Abs", result.GradeLetterTheory);
        Assert.Equal("Fail", result.Remarks);
        // The total keeps the numbers the other components still have, as the FWUEMIS ledger did.
        Assert.Equal(30f, result.ObtainedMarks);
        Assert.False(service.IsStudentPassing(result, Offering()));
    }

    [Fact]
    public void AssignGrades_InternalNotQualified_FailsTheSubjectEvenWithGoodTheoryMarks()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx => TestData.SeedBase(ctx));
        var service = new GradeCalculationService(db.Context);

        var result = new ExamSubjectResult
        {
            ObtainedMarksTheory = 55,
            ObtainedMarksTheoryInternal = 35,
            InternalMarkStatus = MarkStatus.NotQualified
        };

        service.AssignGrades(result, Offering());

        Assert.Equal(55f, result.ObtainedMarksTheory);
        Assert.Null(result.ObtainedMarksTheoryInternal);
        Assert.Equal(MarkStatus.NotQualified, result.MarkStatus);
        Assert.Equal("NQ", result.GradeLetter);
        Assert.Equal("Fail", result.Remarks);
        // The theory paper itself still gets its own letter from the number.
        Assert.False(string.IsNullOrEmpty(result.GradeLetterTheory));
        Assert.NotEqual("NQ", result.GradeLetterTheory);
    }

    [Fact]
    public void AssignGrades_NoStatus_GradesAsBefore()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx => TestData.SeedBase(ctx));
        var service = new GradeCalculationService(db.Context);

        var result = new ExamSubjectResult { ObtainedMarksTheory = 45, ObtainedMarksTheoryInternal = 30 };

        service.AssignGrades(result, Offering());

        Assert.Equal(MarkStatus.Normal, result.MarkStatus);
        Assert.Equal(75f, result.ObtainedMarks);
        Assert.False(MarkStatusRules.IsToken(result.GradeLetter));
        Assert.True(service.IsStudentPassing(result, Offering()));
    }

    // ------------------------------------------------------------------
    // Theory marks entry
    // ------------------------------------------------------------------

    private static TheoryMarksService TheoryService(TestDb db) =>
        new(db.Context, MarksEntryTestSeed.CollegeAdmin(), new GradeCalculationService(db.Context));

    /// <summary>Partial schedule with two old-cohort students; ER 1 holds rows for two subjects.</summary>
    private static void SeedTheoryEntry(AppDbContext ctx)
    {
        MarksEntryTestSeed.SeedPartialContext(ctx);
        MarksEntryTestSeed.AddOldTheoryOffering(ctx);
        MarksEntryTestSeed.AddPartialSchedule(ctx);
        MarksEntryTestSeed.AddReExamStudents(ctx);

        ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(1, 1,
            MarksEntryTestSeed.CurrentOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial, theory: true));
        var second = MarksEntryTestSeed.PinnedResult(3, 1,
            MarksEntryTestSeed.OldTheoryOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial, theory: true);
        second.ObtainedMarksTheory = 33;
        ctx.ExamSubjectResults.Add(second);
        ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(2, 2,
            MarksEntryTestSeed.CurrentOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial, theory: true));
    }

    [Fact]
    public async Task SaveTheoryMarks_AbsentStatus_StoresTheTokenAndNoNumber()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedTheoryEntry);

        var save = await TheoryService(db).SaveTheoryMarksAsync(new TheoryMarksSaveDto
        {
            CollegeId = TestData.CollegeId,
            ExamScheduleId = MarksEntryTestSeed.ScheduleId,
            SubjectOfferingId = MarksEntryTestSeed.CurrentOfferingId,
            Students =
            [
                new StudentTheoryMarksRowDto { ExamRegistrationId = 1, Theory = 58, TheoryStatus = MarkStatus.Absent },
                new StudentTheoryMarksRowDto { ExamRegistrationId = 2, Theory = 41 }
            ]
        });

        Assert.True(save.Success, string.Join("; ", save.Errors));
        Assert.Equal(2, save.SavedCount);

        var absent = await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync(r => r.Id == 1);
        Assert.Equal(MarkStatus.Absent, absent.TheoryMarkStatus);
        Assert.Equal(MarkStatus.Absent, absent.MarkStatus);
        Assert.Null(absent.ObtainedMarksTheory);
        Assert.Equal("Abs", absent.GradeLetter);
        Assert.Equal("Fail", absent.Remarks);

        var present = await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync(r => r.Id == 2);
        Assert.Equal(MarkStatus.Normal, present.MarkStatus);
        Assert.Equal(41f, present.ObtainedMarksTheory);

        var rows = await TheoryService(db).GetStudentsForTheoryMarksAsync(
            MarksEntryTestSeed.ScheduleId, MarksEntryTestSeed.CurrentOfferingId, TestData.CollegeId);
        Assert.Equal(MarkStatus.Absent, rows.Students.Single(s => s.ExamRegistrationId == 1).TheoryStatus);
        Assert.Equal(MarkStatus.Normal, rows.Students.Single(s => s.ExamRegistrationId == 2).TheoryStatus);
    }

    [Fact]
    public async Task SaveTheoryMarks_BackToMarks_ClearsTheStatus()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            SeedTheoryEntry(ctx);
            var row = ctx.ExamSubjectResults.Local.Single(r => r.Id == 1);
            row.TheoryMarkStatus = MarkStatus.Absent;
            row.MarkStatus = MarkStatus.Absent;
            row.GradeLetter = "Abs";
        });

        var save = await TheoryService(db).SaveTheoryMarksAsync(new TheoryMarksSaveDto
        {
            CollegeId = TestData.CollegeId,
            ExamScheduleId = MarksEntryTestSeed.ScheduleId,
            SubjectOfferingId = MarksEntryTestSeed.CurrentOfferingId,
            Students = [new StudentTheoryMarksRowDto { ExamRegistrationId = 1, Theory = 50, TheoryStatus = MarkStatus.Normal }]
        });

        Assert.True(save.Success, string.Join("; ", save.Errors));
        var row = await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync(r => r.Id == 1);
        Assert.Equal(MarkStatus.Normal, row.TheoryMarkStatus);
        Assert.Equal(MarkStatus.Normal, row.MarkStatus);
        Assert.Equal(50f, row.ObtainedMarksTheory);
        Assert.NotEqual("Abs", row.GradeLetter);
    }

    [Fact]
    public async Task SaveTheoryMarks_Expelled_VoidsEverySubjectOfTheExamForm()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedTheoryEntry);

        var save = await TheoryService(db).SaveTheoryMarksAsync(new TheoryMarksSaveDto
        {
            CollegeId = TestData.CollegeId,
            ExamScheduleId = MarksEntryTestSeed.ScheduleId,
            SubjectOfferingId = MarksEntryTestSeed.CurrentOfferingId,
            Students = [new StudentTheoryMarksRowDto { ExamRegistrationId = 1, TheoryStatus = MarkStatus.Expelled }]
        });

        Assert.True(save.Success, string.Join("; ", save.Errors));

        var form = await db.Context.ExamSubjectResults.AsNoTracking()
            .Where(r => r.ExamRegistrationId == 1).OrderBy(r => r.Id).ToListAsync();
        Assert.Equal(2, form.Count);
        Assert.All(form, r =>
        {
            Assert.Equal(MarkStatus.Expelled, r.TheoryMarkStatus);
            Assert.Equal("Exp", r.GradeLetter);
            Assert.Null(r.ObtainedMarksTheory);
            Assert.Equal("Fail", r.Remarks);
        });

        // Another student's row on the same schedule is untouched.
        var other = await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync(r => r.Id == 2);
        Assert.Equal(MarkStatus.Normal, other.TheoryMarkStatus);
    }

    [Fact]
    public async Task SaveTheoryMarks_NotQualifiedOnTheory_IsRefusedForThatStudentOnly()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedTheoryEntry);

        var save = await TheoryService(db).SaveTheoryMarksAsync(new TheoryMarksSaveDto
        {
            CollegeId = TestData.CollegeId,
            ExamScheduleId = MarksEntryTestSeed.ScheduleId,
            SubjectOfferingId = MarksEntryTestSeed.CurrentOfferingId,
            Students =
            [
                new StudentTheoryMarksRowDto { ExamRegistrationId = 1, TheoryStatus = MarkStatus.NotQualified },
                new StudentTheoryMarksRowDto { ExamRegistrationId = 2, Theory = 41 }
            ]
        });

        Assert.False(save.Success);
        Assert.Equal(1, save.SavedCount);
        Assert.Single(save.Errors);
        Assert.Contains("cannot be recorded on the theory marks", save.Errors[0]);

        var untouched = await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync(r => r.Id == 1);
        Assert.Equal(MarkStatus.Normal, untouched.TheoryMarkStatus);
    }

    // ------------------------------------------------------------------
    // Practical and internal marks entry
    // ------------------------------------------------------------------

    [Fact]
    public async Task SavePracticalMarks_NotQualified_StoresTheToken()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddOldPracticalOffering(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);
            MarksEntryTestSeed.AddReExamStudents(ctx);
            ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(2, 2,
                MarksEntryTestSeed.OldPracticalOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial,
                theory: false, practical: true));
        });
        var service = new PracticalMarksService(db.Context, MarksEntryTestSeed.CollegeAdmin(), new GradeCalculationService(db.Context));

        var save = await service.SavePracticalMarksAsync(new PracticalMarksSaveDto
        {
            CollegeId = TestData.CollegeId,
            ExamScheduleId = MarksEntryTestSeed.ScheduleId,
            SubjectOfferingId = MarksEntryTestSeed.OldPracticalOfferingId,
            Students = [new StudentPracticalMarksRowDto { ExamRegistrationId = 2, Practical = 30, PracticalStatus = MarkStatus.NotQualified }]
        });

        Assert.True(save.Success, string.Join("; ", save.Errors));
        var row = await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync(r => r.Id == 2);
        Assert.Equal(MarkStatus.NotQualified, row.PracticalMarkStatus);
        Assert.Null(row.ObtainedMarksPractical);
        Assert.Equal("NQ", row.GradeLetter);
        Assert.Equal("NQ", row.GradeLetterPractical);

        var rows = await service.GetStudentsForPracticalMarksAsync(
            MarksEntryTestSeed.ScheduleId, MarksEntryTestSeed.OldPracticalOfferingId, TestData.CollegeId);
        Assert.Equal(MarkStatus.NotQualified, Assert.Single(rows.Students).PracticalStatus);
    }

    // ------------------------------------------------------------------
    // Publishing
    // ------------------------------------------------------------------

    [Fact]
    public async Task Publish_AbsentSubject_GradesAbsWithZeroPointsAndFailsTheStudent()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);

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

            var row = MarksEntryTestSeed.PinnedResult(1, 1,
                MarksEntryTestSeed.CurrentOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial, theory: true);
            row.TheoryMarkStatus = MarkStatus.Absent;
            row.MarkStatus = MarkStatus.Absent;
            row.GradeLetter = "Abs";
            ctx.ExamSubjectResults.Add(row);
        });
        var service = new PublishResultsService(db.Context, new GradeCalculationService(db.Context), new TestTenantSettingsService());

        var preview = await service.GetPreviewAsync(MarksEntryTestSeed.ScheduleId, TestData.CollegeId);

        Assert.NotNull(preview);
        var student = Assert.Single(preview.Students);
        Assert.Equal("Fail", student.Result);
        var subject = Assert.Single(student.Subjects);
        Assert.Equal(MarkStatus.Absent, subject.MarkStatus);
        Assert.Equal(MarkStatus.Absent, subject.TheoryStatus);
        Assert.Equal("Abs", subject.GradeLetter);
        Assert.Equal(0m, subject.GradePoint);
        Assert.Equal("Abs", subject.StoredGradeLetter);
        Assert.Equal(0m, subject.StoredGradePoint);
        Assert.False(subject.StoredGradeIsPass);
        Assert.False(subject.StoredGradeDiffers);
    }

    // ------------------------------------------------------------------
    // Result import
    // ------------------------------------------------------------------

    private static Dictionary<string, string> TokenRow(string theory, string grade, string gradePoint = "0")
    {
        var row = ExamResultImportTests.ValidRow();
        row[ResultImportHeaders.TheoryMarks] = theory;
        row[ResultImportHeaders.GradeLetter] = grade;
        row[ResultImportHeaders.GradePoint] = gradePoint;
        row[ResultImportHeaders.ResultStatus] = "Fail";
        return row;
    }

    [Fact]
    public async Task Import_AbsInTheTheoryColumn_IsStoredAsAbsentWithTheTokenGrade()
    {
        using var db = ExamResultImportTests.CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([TokenRow("Abs", "Abs")]);

        var validation = await ExamResultImportTests.ValidateAsync(service, workbook);
        Assert.True(validation.Success, string.Join("; ", validation.Errors.Select(e => e.Message)));
        var row = Assert.Single(validation.Rows);
        Assert.Equal(MarkStatus.Absent, row.TheoryStatus);
        Assert.Null(row.TheoryMarks);
        Assert.Equal("Abs", row.GradeLetter);

        var commit = await service.CommitAsync(validation.Token!, allowUpdate: false);
        Assert.True(commit.Success, commit.Message);

        var stored = await db.Context.ExamSubjectResults.AsNoTracking()
            .SingleAsync(r => r.ExamScheduleId == ResultImportSeed.ScheduleId && r.ExamRegistrationId == 1);
        Assert.Equal(MarkStatus.Absent, stored.TheoryMarkStatus);
        Assert.Equal(MarkStatus.Absent, stored.MarkStatus);
        Assert.Null(stored.ObtainedMarksTheory);
        Assert.Equal("Abs", stored.GradeLetter);
        Assert.Equal("Fail", stored.Remarks);
    }

    [Fact]
    public async Task Import_LowerCaseTokenWithBlankGrade_IsAcceptedAndNormalised()
    {
        using var db = ExamResultImportTests.CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        var row = TokenRow("abs", "ABS");
        using var workbook = ExamResultImportTests.BuildWorkbook([row]);

        var validation = await ExamResultImportTests.ValidateAsync(service, workbook);

        Assert.True(validation.Success, string.Join("; ", validation.Errors.Select(e => e.Message)));
        Assert.Equal("Abs", Assert.Single(validation.Rows).GradeLetter);
    }

    [Fact]
    public async Task Import_TokenMarkWithALetterGrade_IsRejected()
    {
        using var db = ExamResultImportTests.CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([TokenRow("Abs", "F")]);

        var validation = await ExamResultImportTests.ValidateAsync(service, workbook);

        Assert.False(validation.Success);
        Assert.Contains(validation.Errors, e =>
            e.Column == ResultImportHeaders.GradeLetter
            && e.Message.Contains("does not match the mark 'Abs'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Import_TokenNotAllowedOnTheComponent_IsRejected()
    {
        using var db = ExamResultImportTests.CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([TokenRow("NQ", "NQ")]);

        var validation = await ExamResultImportTests.ValidateAsync(service, workbook);

        Assert.False(validation.Success);
        Assert.Contains(validation.Errors, e =>
            e.Column == ResultImportHeaders.TheoryMarks
            && e.Message.Contains("cannot be recorded on the theory marks", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Import_TokenGradeWithoutATokenMark_IsRejected()
    {
        using var db = ExamResultImportTests.CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([TokenRow("50", "Abs")]);

        var validation = await ExamResultImportTests.ValidateAsync(service, workbook);

        Assert.False(validation.Success);
        Assert.Contains(validation.Errors, e =>
            e.Column == ResultImportHeaders.GradeLetter
            && e.Message.Contains("needs the same token in a mark column", StringComparison.Ordinal));
    }
}
