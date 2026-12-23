using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// FWUEMIS parity P3: a published result is confirmed (IsResultConfirm) and locked.
/// Publishing sets the lock; while it is set, marks entry, the result import, the raw
/// result editor and republishing refuse the form; Unlock clears it and keeps the
/// published records; Lock confirms results that were published outside this system.
/// </summary>
public class ResultConfirmationLockTests
{
    private const int ScheduleId = MarksEntryTestSeed.ScheduleId;
    private const int OfferingId = MarksEntryTestSeed.CurrentOfferingId;

    private static PublishResultsService Publisher(TestDb db) =>
        new(db.Context, new GradeCalculationService(db.Context), new TestTenantSettingsService());

    private static TheoryMarksService TheoryService(TestDb db) =>
        new(db.Context, MarksEntryTestSeed.CollegeAdmin(), new GradeCalculationService(db.Context));

    /// <summary>Two cleared students on the schedule with a graded subject row each; form 2 confirmed when asked.</summary>
    private static TestDb Seed(bool secondConfirmed = false, Action<AppDbContext>? extra = null) =>
        new(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);
            MarksEntryTestSeed.AddReExamStudents(ctx);

            foreach (var id in new[] { 1, 2 })
            {
                var row = MarksEntryTestSeed.PinnedResult(id, id, OfferingId, ScheduleId, TestData.Partial, theory: true);
                row.ObtainedMarksTheory = 60;
                row.GradeLetter = "S";
                ctx.ExamSubjectResults.Add(row);
            }

            if (secondConfirmed)
            {
                var form = ctx.ExamRegistrations.Local.Single(er => er.Id == 2);
                form.IsResultConfirmed = true;
                form.ResultConfirmedDate = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
                form.ResultConfirmedByUsername = "office";
            }

            extra?.Invoke(ctx);
        });

    // ------------------------------------------------------------------
    // Publishing confirms, confirmed blocks republishing, unlock reopens
    // ------------------------------------------------------------------

    [Fact]
    public async Task Publish_ConfirmsEveryPublishedForm()
    {
        using var db = Seed();

        var outcome = await Publisher(db).PublishResultsAsync(ScheduleId, TestData.CollegeId, "tester");

        Assert.True(outcome.Success, outcome.Message);
        var forms = await db.Context.ExamRegistrations.AsNoTracking()
            .Where(er => er.Id == 1 || er.Id == 2).ToListAsync();
        Assert.All(forms, f =>
        {
            Assert.True(f.IsResultConfirmed);
            Assert.NotNull(f.ResultConfirmedDate);
            Assert.Equal("tester", f.ResultConfirmedByUsername);
        });
        // Form 3 has no marks row but is cleared and listed: it is published and confirmed too.
        Assert.Contains("confirmed", outcome.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Publish_IsRefused_WhileAnyFormIsConfirmed()
    {
        using var db = Seed(secondConfirmed: true);

        var preview = await Publisher(db).GetPreviewAsync(ScheduleId, TestData.CollegeId);
        Assert.NotNull(preview);
        Assert.Equal(1, preview.ConfirmedCount);
        Assert.True(preview.Students.Single(s => s.ExamRegistrationId == 2).IsResultConfirmed);
        Assert.False(preview.Students.Single(s => s.ExamRegistrationId == 1).IsResultConfirmed);

        var outcome = await Publisher(db).PublishResultsAsync(ScheduleId, TestData.CollegeId, "tester");

        Assert.False(outcome.Success);
        Assert.Contains("confirmed", outcome.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, await db.Context.ResultRecords.CountAsync());
    }

    [Fact]
    public async Task Unconfirm_ClearsTheLock_AndKeepsThePublishedRecords()
    {
        using var db = Seed();
        var publisher = Publisher(db);
        Assert.True((await publisher.PublishResultsAsync(ScheduleId, TestData.CollegeId, "tester")).Success);
        var recordsBefore = await db.Context.ResultRecords.CountAsync();
        Assert.True(recordsBefore > 0);

        var unlock = await publisher.UnconfirmResultsAsync(ScheduleId, TestData.CollegeId, "boss");

        Assert.True(unlock.Success, unlock.Message);
        Assert.Equal(recordsBefore, await db.Context.ResultRecords.CountAsync());
        Assert.False(await db.Context.ExamRegistrations.AsNoTracking()
            .AnyAsync(er => er.ExamScheduleId == ScheduleId && er.IsResultConfirmed));

        // Publishing again is possible and locks again.
        var again = await publisher.PublishResultsAsync(ScheduleId, TestData.CollegeId, "tester");
        Assert.True(again.Success, again.Message);
        Assert.True(await db.Context.ExamRegistrations.AsNoTracking().AnyAsync(er => er.Id == 1 && er.IsResultConfirmed));
    }

    [Fact]
    public async Task Unconfirm_WithNothingConfirmed_ReportsIt()
    {
        using var db = Seed();

        var outcome = await Publisher(db).UnconfirmResultsAsync(ScheduleId, TestData.CollegeId, "boss");

        Assert.False(outcome.Success);
        Assert.Contains("No confirmed results", outcome.Message);
    }

    [Fact]
    public async Task Confirm_LocksClearedFormsWithoutPublishing()
    {
        using var db = Seed();

        var outcome = await Publisher(db).ConfirmResultsAsync(ScheduleId, TestData.CollegeId, "office");

        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal(0, await db.Context.ResultRecords.CountAsync());
        var forms = await db.Context.ExamRegistrations.AsNoTracking()
            .Where(er => er.ExamScheduleId == ScheduleId && er.IsActive).ToListAsync();
        Assert.All(forms, f => Assert.True(f.IsResultConfirmed));
        Assert.All(forms, f => Assert.Equal("office", f.ResultConfirmedByUsername));

        var second = await Publisher(db).ConfirmResultsAsync(ScheduleId, TestData.CollegeId, "office");
        Assert.True(second.Success);
        Assert.Equal(0, second.RecordsCreated);
    }

    // ------------------------------------------------------------------
    // Marks entry
    // ------------------------------------------------------------------

    [Fact]
    public async Task SaveTheoryMarks_RefusesAConfirmedForm_AndSavesTheOthers()
    {
        using var db = Seed(secondConfirmed: true);

        var save = await TheoryService(db).SaveTheoryMarksAsync(new TheoryMarksSaveDto
        {
            CollegeId = TestData.CollegeId,
            ExamScheduleId = ScheduleId,
            SubjectOfferingId = OfferingId,
            Students =
            [
                new StudentTheoryMarksRowDto { ExamRegistrationId = 1, Theory = 45 },
                new StudentTheoryMarksRowDto { ExamRegistrationId = 2, Theory = 45 }
            ]
        });

        Assert.False(save.Success);
        Assert.Equal(1, save.SavedCount);
        var error = Assert.Single(save.Errors);
        Assert.Contains("Student '2'", error);
        Assert.Contains("confirmed", error);

        Assert.Equal(45f, (await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync(r => r.Id == 1)).ObtainedMarksTheory);
        Assert.Equal(60f, (await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync(r => r.Id == 2)).ObtainedMarksTheory);
    }

    [Fact]
    public async Task SaveTheoryMarks_AfterUnlock_SavesTheForm()
    {
        using var db = Seed(secondConfirmed: true);
        Assert.True((await Publisher(db).UnconfirmResultsAsync(ScheduleId, TestData.CollegeId, "boss")).Success);

        var save = await TheoryService(db).SaveTheoryMarksAsync(new TheoryMarksSaveDto
        {
            CollegeId = TestData.CollegeId,
            ExamScheduleId = ScheduleId,
            SubjectOfferingId = OfferingId,
            Students = [new StudentTheoryMarksRowDto { ExamRegistrationId = 2, Theory = 45 }]
        });

        Assert.True(save.Success, string.Join("; ", save.Errors));
        Assert.Equal(45f, (await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync(r => r.Id == 2)).ObtainedMarksTheory);
    }

    // ------------------------------------------------------------------
    // Raw result editor
    // ------------------------------------------------------------------

    [Fact]
    public async Task ResultEditor_RefusesToChangeOrDeleteAConfirmedFormsRow()
    {
        using var db = Seed(secondConfirmed: true);
        var editor = new ExamSubjectResultService(db.Context, MarksEntryTestSeed.CollegeAdmin());

        var row = await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync(r => r.Id == 2);
        row.ObtainedMarksTheory = 10;
        var update = await Assert.ThrowsAsync<InvalidOperationException>(() => editor.UpdateExamSubjectResultAsync(row));
        Assert.Equal(ResultConfirmationRules.LockedMessage, update.Message);

        await Assert.ThrowsAsync<InvalidOperationException>(() => editor.DeleteExamSubjectResultAsync(2));
        Assert.True(await db.Context.ExamSubjectResults.AsNoTracking().AnyAsync(r => r.Id == 2));

        var (created, error) = await editor.CreateExamSubjectResultAsync(new ExamSubjectResult
        {
            TenantId = TestData.TenantId,
            ExamRegistrationId = 2,
            SubjectOfferingId = MarksEntryTestSeed.OldTheoryOfferingId,
            ExamTypeId = TestData.Partial,
            ExamScheduleId = ScheduleId,
            IsActive = true
        });
        Assert.False(created);
        Assert.Equal(ResultConfirmationRules.LockedMessage, error);

        // The unlocked form's row can still be changed.
        var free = await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync(r => r.Id == 1);
        free.ObtainedMarksTheory = 10;
        await editor.UpdateExamSubjectResultAsync(free);
        Assert.Equal(10f, (await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync(r => r.Id == 1)).ObtainedMarksTheory);
    }

    // ------------------------------------------------------------------
    // Result import
    // ------------------------------------------------------------------

    [Fact]
    public async Task Import_RejectsARowForAConfirmedForm_AndAcceptsAnIdenticalAlreadyImportedRow()
    {
        using var db = ExamResultImportTests.CreateDb(ctx =>
        {
            // Form 2 is confirmed; form 1 is not.
            var form = ctx.ExamRegistrations.Local.Single(er => er.Id == 2);
            form.IsResultConfirmed = true;
            form.ResultConfirmedDate = DateTime.UtcNow;
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook(
            [ExamResultImportTests.ValidRow(1, "REG1", "R101"), ExamResultImportTests.ValidRow(2, "REG2", "R102")]);

        var validation = await ExamResultImportTests.ValidateAsync(service, workbook);

        Assert.False(validation.Success);
        var error = Assert.Single(validation.Errors, e => e.Message == ResultConfirmationRules.LockedMessage);
        Assert.Equal(3, error.Row);

        // The same result already stored for the confirmed form writes nothing, so it passes.
        using var db2 = ExamResultImportTests.CreateDb(ctx =>
        {
            var form = ctx.ExamRegistrations.Local.Single(er => er.Id == 2);
            form.IsResultConfirmed = true;
            var stored = MarksEntryTestSeed.PinnedResult(50, 2, OfferingId, ScheduleId, TestData.Partial, theory: true);
            stored.ObtainedMarksTheory = 50;
            stored.GradeLetter = "S";
            ctx.ExamSubjectResults.Add(stored);
        });
        var service2 = ExamResultImportTests.CreateService(db2, cache, new TestAuditLogWriter());
        using var workbook2 = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow(2, "REG2", "R102")]);

        var validation2 = await ExamResultImportTests.ValidateAsync(service2, workbook2);

        Assert.True(validation2.Success, string.Join("; ", validation2.Errors.Select(e => e.Message)));
        Assert.True(Assert.Single(validation2.Rows).AlreadyImported);
    }

    [Fact]
    public void Permission_IsDefined_AndGrantedToTheOfficesOnly()
    {
        Assert.Contains(Domain.Entities.Permissions.Permissions.All, p => p.Name == "results.unconfirm");
        Assert.Contains("results.unconfirm", Domain.Entities.Permissions.Permissions.RolePermissions[Role.SuperAdmin]);
        Assert.Contains("results.unconfirm", Domain.Entities.Permissions.Permissions.RolePermissions[Role.FacultyAdmin]);
        Assert.DoesNotContain("results.unconfirm", Domain.Entities.Permissions.Permissions.RolePermissions[Role.CollegeAdmin]);
    }
}
