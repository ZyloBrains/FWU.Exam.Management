using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Gap G1: approving a re-total used to change only the request. Now the revised theory
/// marks go onto the subject result, which is regraded, and the student's published result
/// record is recomputed when one exists. A confirmed form does not stop the re-total: it is
/// the official correction path, and it leaves a warning in the audit log.
/// </summary>
public class RetotalApplyTests
{
    private const int ScheduleId = MarksEntryTestSeed.ScheduleId;
    private const int OfferingId = MarksEntryTestSeed.CurrentOfferingId;
    private const int FormId = 1;
    private const int ResultId = 1;
    private const int RequestId = 1;

    /// <summary>
    /// One cleared student (REG1) with a theory-only subject row. The seeded scheme has a
    /// single pass band "S" (3.5 points); a theory mark under the pass mark of 40 fails the
    /// subject by the component rule and is graded "F".
    /// </summary>
    private static TestDb Seed(float? theoryMarks = 35, string? grade = "F", RetotalStatus status = RetotalStatus.UnderReview,
        Action<AppDbContext>? extra = null) =>
        new(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);
            // Publishing weights grade points by credit hours; without any the GPA is empty.
            foreach (var catalog in ctx.SubjectCatalogs.Local) catalog.CreditHours = 3;

            ctx.StudentRegistrations.Add(TestData.StudentRegistration(1, "stu1@test.com"));
            var voucher = TestData.Voucher(1, 1, ScheduleId);
            var form = TestData.ExamRegistration(FormId, ScheduleId, voucher.Id);
            form.Status = RegistrationStatus.CollegeVerified;
            form.StudentRegistrationId = 1;
            form.SymbolNumber = "SYM1";
            ctx.ApplicationVouchers.Add(voucher);
            ctx.ExamRegistrations.Add(form);

            var row = MarksEntryTestSeed.PinnedResult(ResultId, FormId, OfferingId, ScheduleId, TestData.Partial, theory: true);
            row.ObtainedMarksTheory = theoryMarks;
            row.ObtainedMarksTheoryConfirm = theoryMarks;
            row.ObtainedMarks = theoryMarks;
            row.GradeLetter = grade;
            row.IsSubmitted = true;
            ctx.ExamSubjectResults.Add(row);

            ctx.RetotalRequests.Add(new RetotalRequest
            {
                Id = RequestId,
                TenantId = TestData.TenantId,
                ExamSubjectResultId = ResultId,
                StudentRegistrationId = 1,
                ExamRegistrationId = FormId,
                RequestedDate = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
                Reason = "Please re-total",
                Status = status,
                IsActive = true
            });

            extra?.Invoke(ctx);
        });

    private static PublishResultsService Publisher(TestDb db) =>
        new(db.Context, new GradeCalculationService(db.Context), new TestTenantSettingsService());

    private static RetotalRequestService Service(TestDb db, TestAuditLogWriter audit, TestUserContext? user = null) =>
        new(db.Context, user ?? MarksEntryTestSeed.CollegeAdmin(), new GradeCalculationService(db.Context), Publisher(db), audit);

    private static async Task<ExamSubjectResult> ResultRow(TestDb db) =>
        await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync(r => r.Id == ResultId);

    private static async Task<RetotalRequest> Request(TestDb db) =>
        await db.Context.RetotalRequests.AsNoTracking().SingleAsync(r => r.Id == RequestId);

    // ------------------------------------------------------------------
    // The subject result changes
    // ------------------------------------------------------------------

    [Fact]
    public async Task Approve_PutsTheRevisedMarksOnTheResult_RegradesIt_AndCompletesTheRequest()
    {
        using var db = Seed();
        var audit = new TestAuditLogWriter();

        var outcome = await Service(db, audit).ApproveRetotalRequestAsync(RequestId, null, 45, "Totalling error found", "office");

        Assert.True(outcome.Success, outcome.Message);
        Assert.True(outcome.ResultUpdated);
        Assert.False(outcome.PublishedRecordUpdated);

        var row = await ResultRow(db);
        Assert.Equal(45f, row.ObtainedMarksTheory);
        Assert.Equal(45f, row.ObtainedMarksTheoryConfirm);
        Assert.Equal("S", row.GradeLetter);
        Assert.Equal(45f, row.ObtainedMarks);

        var request = await Request(db);
        Assert.Equal(RetotalStatus.Completed, request.Status);
        Assert.Equal(35f, request.OriginalObtainedMarks);
        Assert.Equal("F", request.OriginalGradeLetter);
        Assert.Equal(45f, request.RetotalledObtainedMarks);
        Assert.Equal("S", request.RetotalledGradeLetter);
        Assert.Equal("office", request.ReviewedByUsername);
        Assert.Equal("Totalling error found", request.AdminRemarks);

        var entry = Assert.Single(audit.Entries, e => e.ActivityType == ActivityTypes.RetotalApplied);
        Assert.Equal(AuditSeverity.Info, entry.Severity);
        Assert.Equal(nameof(RetotalRequest), entry.EntityName);
        Assert.Equal(RequestId.ToString(), entry.EntityId);
    }

    [Fact]
    public async Task Approve_KeepsTheOriginalMarksAndGrade_WhenTheRequestAlreadyRecordsThem()
    {
        using var db = Seed(extra: ctx =>
        {
            var request = ctx.RetotalRequests.Local.Single();
            request.OriginalObtainedMarks = 33;
            request.OriginalGradeLetter = "D";
        });

        await Service(db, new TestAuditLogWriter()).ApproveRetotalRequestAsync(RequestId, null, 45, null, "office");

        var request = await Request(db);
        Assert.Equal(33f, request.OriginalObtainedMarks);
        Assert.Equal("D", request.OriginalGradeLetter);
    }

    [Fact]
    public async Task Approve_ClearsAnAbsentToken_WhenMarksAreNowEntered()
    {
        using var db = Seed(theoryMarks: null, grade: "Abs", extra: ctx =>
        {
            var row = ctx.ExamSubjectResults.Local.Single();
            row.TheoryMarkStatus = MarkStatus.Absent;
            row.MarkStatus = MarkStatus.Absent;
        });

        var outcome = await Service(db, new TestAuditLogWriter()).ApproveRetotalRequestAsync(RequestId, null, 50, null, "office");

        Assert.True(outcome.ResultUpdated, outcome.Message);
        var row = await ResultRow(db);
        Assert.Equal(MarkStatus.Normal, row.TheoryMarkStatus);
        Assert.Equal(MarkStatus.Normal, row.MarkStatus);
        Assert.Equal(50f, row.ObtainedMarksTheory);
        Assert.Equal("S", row.GradeLetter);
    }

    [Fact]
    public async Task Approve_UsesTheComputedGrade_AndNotesTheLetterTheOfficeTyped()
    {
        using var db = Seed();

        await Service(db, new TestAuditLogWriter()).ApproveRetotalRequestAsync(RequestId, "A", 45, null, "office");

        var request = await Request(db);
        Assert.Equal("S", request.RetotalledGradeLetter);
        Assert.Equal("S", (await ResultRow(db)).GradeLetter);
        Assert.Contains("Office entered grade A", request.AdminRemarks);
    }

    // ------------------------------------------------------------------
    // The published result record follows
    // ------------------------------------------------------------------

    [Fact]
    public async Task Approve_RecomputesThePublishedRecord_WhenOneExists()
    {
        using var db = Seed();
        var published = await Publisher(db).PublishResultsAsync(ScheduleId, TestData.CollegeId, "tester");
        Assert.True(published.Success, published.Message);

        var before = await db.Context.ResultRecords.AsNoTracking().SingleAsync(r => r.ExamScheduleId == ScheduleId);
        Assert.Equal("Fail", before.Result);
        Assert.Equal("35", before.TheoryObtainedMarks);

        var audit = new TestAuditLogWriter();
        var outcome = await Service(db, audit).ApproveRetotalRequestAsync(RequestId, null, 45, null, "office");

        Assert.True(outcome.Success, outcome.Message);
        Assert.True(outcome.PublishedRecordUpdated);

        var after = await db.Context.ResultRecords.AsNoTracking().SingleAsync(r => r.ExamScheduleId == ScheduleId);
        Assert.Equal(before.Id, after.Id);
        Assert.Equal("REG1", after.RegistrationNumber);
        Assert.Equal("45", after.TheoryObtainedMarks);
        Assert.Equal("45", after.TotalObtainedMarks);
        Assert.Equal("3.50", after.Gpa);
        Assert.Equal("3.50", after.TotalGradePoints);
        Assert.Equal("Pass", after.Result);
    }

    [Fact]
    public async Task Approve_WithoutAPublishedRecord_SaysSo()
    {
        using var db = Seed();

        var outcome = await Service(db, new TestAuditLogWriter()).ApproveRetotalRequestAsync(RequestId, null, 45, null, "office");

        Assert.False(outcome.PublishedRecordUpdated);
        Assert.Contains("No published result exists", outcome.Message);
        Assert.Empty(await db.Context.ResultRecords.ToListAsync());
    }

    // ------------------------------------------------------------------
    // The confirmation lock is overridden, with a warning
    // ------------------------------------------------------------------

    [Fact]
    public async Task Approve_OnAConfirmedForm_AppliesTheRetotal_AndLogsAWarning()
    {
        using var db = Seed(extra: ctx =>
        {
            var form = ctx.ExamRegistrations.Local.Single();
            form.IsResultConfirmed = true;
            form.ResultConfirmedDate = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            form.ResultConfirmedByUsername = "office";
        });
        var audit = new TestAuditLogWriter();

        var outcome = await Service(db, audit).ApproveRetotalRequestAsync(RequestId, null, 45, null, "office");

        Assert.True(outcome.ResultUpdated, outcome.Message);
        Assert.Contains("overrode the lock", outcome.Message);
        Assert.Equal(45f, (await ResultRow(db)).ObtainedMarksTheory);

        var entry = Assert.Single(audit.Entries, e => e.ActivityType == ActivityTypes.RetotalApplied);
        Assert.Equal(AuditSeverity.Warning, entry.Severity);
        Assert.Contains("\"resultWasConfirmed\":true", entry.DetailsJson);

        // The lock itself stays: the result is still confirmed, only corrected.
        Assert.True((await db.Context.ExamRegistrations.AsNoTracking().SingleAsync()).IsResultConfirmed);
    }

    // ------------------------------------------------------------------
    // Cases that change nothing
    // ------------------------------------------------------------------

    [Fact]
    public async Task Approve_WithoutRevisedMarks_RecordsTheApprovalOnly()
    {
        using var db = Seed();
        var audit = new TestAuditLogWriter();

        var outcome = await Service(db, audit).ApproveRetotalRequestAsync(RequestId, null, null, "No change", "office");

        Assert.True(outcome.Success);
        Assert.False(outcome.ResultUpdated);
        Assert.Contains("No revised marks", outcome.Message);

        var row = await ResultRow(db);
        Assert.Equal(35f, row.ObtainedMarksTheory);
        Assert.Equal("F", row.GradeLetter);

        var request = await Request(db);
        Assert.Equal(RetotalStatus.Approved, request.Status);
        Assert.Equal("No change", request.AdminRemarks);
        Assert.DoesNotContain(audit.Entries, e => e.ActivityType == ActivityTypes.RetotalApplied);
    }

    [Fact]
    public async Task Approve_WhenTheRequestIsNotUnderReview_Fails()
    {
        using var db = Seed(status: RetotalStatus.Pending);

        var outcome = await Service(db, new TestAuditLogWriter()).ApproveRetotalRequestAsync(RequestId, null, 45, null, "office");

        Assert.False(outcome.Success);
        Assert.Contains("under review", outcome.Message);
        Assert.Equal(35f, (await ResultRow(db)).ObtainedMarksTheory);
        Assert.Equal(RetotalStatus.Pending, (await Request(db)).Status);
    }

    [Fact]
    public async Task Approve_WhenTheSubjectResultIsGone_RecordsTheApproval_AndChangesNoMarks()
    {
        using var db = Seed(extra: ctx => ctx.ExamSubjectResults.Local.Single().IsActive = false);

        var outcome = await Service(db, new TestAuditLogWriter()).ApproveRetotalRequestAsync(RequestId, null, 45, null, "office");

        Assert.True(outcome.Success);
        Assert.False(outcome.ResultUpdated);
        Assert.Contains("no longer exists", outcome.Message);
        Assert.Equal(RetotalStatus.Approved, (await Request(db)).Status);
        Assert.Equal(35f, (await db.Context.ExamSubjectResults.IgnoreQueryFilters().AsNoTracking().SingleAsync()).ObtainedMarksTheory);
    }

    [Fact]
    public async Task Approve_ByAnAdminOfAnotherCollege_FindsNothing()
    {
        using var db = Seed();
        var otherCollege = new TestUserContext().WithUser("other-admin", null, 2, [], [Role.CollegeAdmin]);

        var outcome = await Service(db, new TestAuditLogWriter(), otherCollege).ApproveRetotalRequestAsync(RequestId, null, 45, null, "other");

        Assert.False(outcome.Success);
        Assert.Contains("not found", outcome.Message);
        Assert.Equal(RetotalStatus.UnderReview, (await Request(db)).Status);
    }
}
