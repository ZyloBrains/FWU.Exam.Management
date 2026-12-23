using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Product review R2: only a cleared exam form (college verified, admin verified or
/// registered) gets a symbol number or a published result. Pending, withheld and
/// rejected forms, and forms with no status, do not. The old checks used
/// Status &gt;= CollegeVerified, which let Withheld (5) and Rejected (6) through.
/// </summary>
public class RegistrationStatusRulesTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData((int)RegistrationStatus.Pending, false)]
    [InlineData((int)RegistrationStatus.CollegeVerified, true)]
    [InlineData((int)RegistrationStatus.AdminVerified, true)]
    [InlineData((int)RegistrationStatus.Registered, true)]
    [InlineData((int)RegistrationStatus.Withheld, false)]
    [InlineData((int)RegistrationStatus.Rejected, false)]
    public void IsCleared_AndTheQueryForm_AgreeOnEveryStatus(int status, bool cleared)
    {
        var value = (RegistrationStatus)status;
        var inQuery = RegistrationStatusRules.Cleared.Compile();

        Assert.Equal(cleared, RegistrationStatusRules.IsCleared(value));
        Assert.Equal(cleared, inQuery(new ExamRegistration { Status = value }));
        Assert.Equal(cleared, RegistrationStatusRules.ClearedStatuses.Contains(value));
    }

    // ---- Symbol numbers -------------------------------------------------------

    private const int SymbolScheduleId = 22;

    /// <summary>One form per status, ids 1..6 matching the enum values.</summary>
    private static readonly RegistrationStatus[] EveryStatus =
    [
        RegistrationStatus.Pending,
        RegistrationStatus.CollegeVerified,
        RegistrationStatus.AdminVerified,
        RegistrationStatus.Registered,
        RegistrationStatus.Withheld,
        RegistrationStatus.Rejected
    ];

    private static void SeedOneFormPerStatus(AppDbContext ctx)
    {
        TestData.SeedBase(ctx);
        ctx.Faculties.Add(new Faculty { Id = 1, Name = "Management", OfficeCode = "L001", ShortName = "MG", TenantId = TestData.TenantId });
        ctx.CollegeFaculties.Add(new CollegeFaculty { TenantId = TestData.TenantId, CollegeId = TestData.CollegeId, FacultyId = 1 });
        ctx.ExamSchedules.Add(TestData.Schedule(SymbolScheduleId, 1, TestData.Regular,
            DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(1)), DateTime.UtcNow.AddMonths(2)));

        foreach (var status in EveryStatus)
        {
            var id = (int)status;
            ctx.StudentRegistrations.Add(TestData.StudentRegistration(id, $"stu{id}@test.com"));
            ctx.ApplicationVouchers.Add(TestData.Voucher(id, id, SymbolScheduleId));
            var form = TestData.ExamRegistration(id, SymbolScheduleId, id);
            form.Status = status;
            ctx.ExamRegistrations.Add(form);
        }
    }

    [Fact]
    public async Task SymbolNumbers_GoOnlyToClearedForms()
    {
        using var db = new TestDb(TestTenantContext.Standard(TestData.TenantId), SeedOneFormPerStatus);
        var service = new SymbolNumberService(db.Context);

        var result = await service.GenerateAsync(SymbolScheduleId);

        Assert.Equal(3, result.Assigned);

        var withSymbol = await db.Context.ExamRegistrations
            .Where(er => er.ExamScheduleId == SymbolScheduleId && er.SymbolNumber != null)
            .Select(er => er.Status)
            .ToListAsync();

        Assert.Equal(
            [RegistrationStatus.CollegeVerified, RegistrationStatus.AdminVerified, RegistrationStatus.Registered],
            withSymbol.OrderBy(s => s));
    }

    // ---- Marks ------------------------------------------------------------------

    [Theory]
    [InlineData((int)RegistrationStatus.Withheld)]
    [InlineData((int)RegistrationStatus.Rejected)]
    public async Task TheoryMarks_AreNotSavedForAWithheldOrRejectedForm(int status)
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddOldTheoryOffering(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);
            MarksEntryTestSeed.AddReExamStudents(ctx);
            ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(1, 1,
                MarksEntryTestSeed.OldTheoryOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial, theory: true));
            ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(2, 2,
                MarksEntryTestSeed.OldTheoryOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial, theory: true));
        });

        // Form 2 is withheld or rejected after its marks row was created; form 1 stays verified.
        var form2 = await db.Context.ExamRegistrations.SingleAsync(er => er.Id == 2);
        form2.Status = (RegistrationStatus)status;
        await db.Context.SaveChangesAsync();

        var service = new TheoryMarksService(db.Context, MarksEntryTestSeed.CollegeAdmin(), new GradeCalculationService(db.Context));
        var result = await service.SaveTheoryMarksAsync(new TheoryMarksSaveDto
        {
            CollegeId = TestData.CollegeId,
            ExamScheduleId = MarksEntryTestSeed.ScheduleId,
            SubjectOfferingId = MarksEntryTestSeed.OldTheoryOfferingId,
            Students =
            [
                new StudentTheoryMarksRowDto { ExamRegistrationId = 1, Theory = 30 },
                new StudentTheoryMarksRowDto { ExamRegistrationId = 2, Theory = 30 }
            ]
        });

        Assert.True(result.Success);
        Assert.Equal(1, result.SavedCount);

        var marks = await db.Context.ExamSubjectResults
            .Where(esr => esr.ExamScheduleId == MarksEntryTestSeed.ScheduleId && esr.IsActive)
            .ToDictionaryAsync(esr => esr.ExamRegistrationId, esr => esr.ObtainedMarksTheory);
        Assert.Equal(30, marks[1]);
        Assert.Null(marks[2]);
    }

    // ---- Publishing ------------------------------------------------------------

    private const int ClearedFormId = 1;

    /// <summary>
    /// One fully linked, college-verified student with marks (form 1), and a pending,
    /// a withheld and a rejected form in the same schedule and college (forms 2..4).
    /// </summary>
    private static void SeedPublishable(AppDbContext ctx)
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

        var cleared = TestData.ExamRegistration(ClearedFormId, MarksEntryTestSeed.ScheduleId, 1);
        cleared.Status = RegistrationStatus.CollegeVerified;
        cleared.SymbolNumber = "SYM1";
        cleared.SemesterEnrollmentId = 1;
        ctx.ExamRegistrations.Add(cleared);
        ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(1, ClearedFormId,
            MarksEntryTestSeed.CurrentOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial));

        var others = new[] { RegistrationStatus.Pending, RegistrationStatus.Withheld, RegistrationStatus.Rejected };
        for (var i = 0; i < others.Length; i++)
        {
            var id = i + 2;
            ctx.StudentRegistrations.Add(TestData.StudentRegistration(id, $"stu{id}@test.com"));
            ctx.ApplicationVouchers.Add(TestData.Voucher(id, id, MarksEntryTestSeed.ScheduleId));
            var form = TestData.ExamRegistration(id, MarksEntryTestSeed.ScheduleId, id);
            form.Status = others[i];
            form.SymbolNumber = $"SYM{id}";
            ctx.ExamRegistrations.Add(form);
            ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(id, id,
                MarksEntryTestSeed.CurrentOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial));
        }
    }

    private static PublishResultsService Publisher(TestDb db) =>
        new(db.Context, new GradeCalculationService(db.Context), new TestTenantSettingsService());

    [Fact]
    public async Task PublishPreview_ListsOnlyTheClearedForm_AndCountsTheOthers()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedPublishable);

        var preview = await Publisher(db).GetPreviewAsync(MarksEntryTestSeed.ScheduleId, TestData.CollegeId);

        Assert.NotNull(preview);
        var student = Assert.Single(preview.Students);
        Assert.Equal(ClearedFormId, student.ExamRegistrationId);
        Assert.Equal(1, preview.TotalStudents);
        Assert.Equal(3, preview.NotClearedCount);
    }

    [Fact]
    public async Task Publish_WritesOnlyTheClearedForm_AndRemovesAnOlderRecordForARejectedOne()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedPublishable);

        // A result this system published for the rejected form (symbol SYM4) before this
        // rule existed; master id 0 marks a result published here (see R10).
        db.Context.ResultRecords.Add(new ResultRecord
        {
            ResultRecordMasterId = 0,
            TenantId = TestData.TenantId,
            AcademicYearId = TestData.AcademicYearId,
            ProgramsId = TestData.ProgramId,
            ExamTypeId = TestData.Partial,
            CollegeId = TestData.CollegeId,
            Year = "0",
            Part = "0",
            RegistrationNumber = "REG4",
            SymbolNumber = "SYM4",
            DateOfBirthBs = "2050-01-01",
            ExamScheduleId = MarksEntryTestSeed.ScheduleId,
            Result = "Pass"
        });
        await db.Context.SaveChangesAsync();

        var outcome = await Publisher(db).PublishResultsAsync(MarksEntryTestSeed.ScheduleId, TestData.CollegeId, "tester");

        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal(1, outcome.RecordsCreated);

        var symbols = await db.Context.ResultRecords
            .Where(r => r.ExamScheduleId == MarksEntryTestSeed.ScheduleId)
            .Select(r => r.SymbolNumber)
            .ToListAsync();
        Assert.Equal(["SYM1"], symbols);
    }
}
