using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// A workbook row whose result is already stored with the same marks and grade
/// counts as already imported. It is not an error, the commit writes no result
/// for it, and the commit still attaches the student to the exam form. A stored
/// result that differs is still rejected.
/// </summary>
public class ExamResultImportAlreadyImportedTests
{
    /// <summary>The result the seeded workbook row describes: theory 50, grade S.</summary>
    private static ExamSubjectResult StoredSameResult(int id = 100, int examRegistrationId = 1)
    {
        var stored = ResultImportSeed.ExistingResult(id, examRegistrationId, theory: 50);
        // An update would overwrite this with the workbook's "Pass".
        stored.Remarks = "Legacy";
        return stored;
    }

    private static Task<ResultImportValidationResultDto> ValidatePageUploadAsync(
        ExamResultImportService service, Stream workbook) =>
        // The page sends no schedule, no subject and never asks to replace results.
        ExamResultImportTests.ValidateAsync(service, workbook, allowUpdate: false, scheduleId: null, offeringId: null);

    [Fact]
    public async Task RowWithTheStoredMarksAndGrade_IsAlreadyImported_NotAnError()
    {
        using var db = ExamResultImportTests.CreateDb(ctx => ctx.ExamSubjectResults.Add(StoredSameResult()));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);

        var result = await ValidatePageUploadAsync(service, workbook);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Empty(result.Errors);
        Assert.Equal(1, result.ValidRows);
        Assert.Equal(0, result.InvalidRows);
        Assert.Equal(1, result.ExistingRows);
        Assert.Equal(1, result.AlreadyImportedRows);

        var row = Assert.Single(result.Rows);
        Assert.True(row.AlreadyImported);
        Assert.True(row.ExistingResult);
    }

    [Fact]
    public async Task Commit_WritesNoResultForAnAlreadyImportedRow_AndStillAttachesTheStudent()
    {
        using var db = ExamResultImportTests.CreateDb(ctx => ctx.ExamSubjectResults.Add(StoredSameResult()));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var audit = new TestAuditLogWriter();
        var service = ExamResultImportTests.CreateService(db, cache, audit);
        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);

        var result = await ValidatePageUploadAsync(service, workbook);
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(1, result.FormsToLink);
        Assert.True(result.Rows.Single().LinksStudent);

        var commit = await service.CommitAsync(result.Token!, allowUpdate: false);

        Assert.True(commit.Success, commit.Message);
        Assert.Equal(0, commit.CreatedCount);
        Assert.Equal(0, commit.UpdatedCount);
        Assert.Equal(1, commit.UnchangedCount);
        Assert.Equal(1, commit.FormsLinkedCount);
        Assert.Contains("already stored", commit.Message, StringComparison.OrdinalIgnoreCase);

        db.Context.ChangeTracker.Clear();

        // The stored result is exactly as it was.
        var stored = await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync();
        Assert.Equal(100, stored.Id);
        Assert.Equal(50f, stored.ObtainedMarksTheory);
        Assert.Equal("S", stored.GradeLetter);
        Assert.Equal("Legacy", stored.Remarks);
        Assert.True(stored.IsSubmitted);

        // The form got its student; the workbook's SGPA was not written for a row that wrote no result.
        var form = await db.Context.ExamRegistrations.AsNoTracking().SingleAsync(er => er.Id == 1);
        Assert.Equal(1, form.StudentRegistrationId);
        Assert.Null(form.Sgpa);

        var batch = await db.Context.ExamResultImportBatches.AsNoTracking().SingleAsync();
        Assert.Equal(0, batch.RowCount);
        Assert.Equal(0, batch.CreatedCount);
        Assert.Equal(0, batch.UpdatedCount);
        Assert.Equal(1, batch.FormsLinkedCount);
        Assert.Equal(0, await db.Context.ExamResultImportRows.CountAsync());
    }

    [Fact]
    public async Task Commit_WritesOnlyTheNewRows_WhenTheWorkbookMixesNewAndAlreadyImportedRows()
    {
        using var db = ExamResultImportTests.CreateDb(ctx => ctx.ExamSubjectResults.Add(StoredSameResult()));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook(
        [
            ExamResultImportTests.ValidRow(1, "REG1", "R101"),
            ExamResultImportTests.ValidRow(2, "REG2", "R102")
        ]);

        var result = await ValidatePageUploadAsync(service, workbook);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(2, result.ValidRows);
        Assert.Equal(1, result.AlreadyImportedRows);
        Assert.True(result.Rows.Single(r => r.StudentAdmissionId == 1).AlreadyImported);
        Assert.False(result.Rows.Single(r => r.StudentAdmissionId == 2).AlreadyImported);

        var commit = await service.CommitAsync(result.Token!, allowUpdate: false);

        Assert.True(commit.Success, commit.Message);
        Assert.Equal(1, commit.CreatedCount);
        Assert.Equal(0, commit.UpdatedCount);
        Assert.Equal(1, commit.UnchangedCount);

        db.Context.ChangeTracker.Clear();
        var results = await db.Context.ExamSubjectResults.AsNoTracking().OrderBy(r => r.ExamRegistrationId).ToListAsync();
        Assert.Equal(2, results.Count);
        Assert.Equal("Legacy", results[0].Remarks);
        Assert.Equal("Pass", results[1].Remarks);

        var batch = await db.Context.ExamResultImportBatches.AsNoTracking().SingleAsync();
        Assert.Equal(1, batch.RowCount);
        var importRow = await db.Context.ExamResultImportRows.AsNoTracking().SingleAsync();
        Assert.Equal(2, importRow.ExamRegistrationId);
        Assert.Equal(results[1].Id, importRow.ExamSubjectResultId);
    }

    [Theory]
    [InlineData(49.5f, null, "S")]   // another theory mark
    [InlineData(50f, 0f, "S")]       // a zero where the workbook has no mark
    [InlineData(50f, null, "A")]     // another grade
    public async Task RowThatDiffersFromTheStoredResult_IsStillRejected(float theory, float? practical, string grade)
    {
        using var db = ExamResultImportTests.CreateDb(ctx =>
        {
            var stored = ResultImportSeed.ExistingResult(theory: theory);
            stored.ObtainedMarksPractical = practical;
            stored.GradeLetter = grade;
            ctx.ExamSubjectResults.Add(stored);
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);

        var result = await ValidatePageUploadAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Equal(0, result.AlreadyImportedRows);
        Assert.False(Assert.Single(result.Rows).AlreadyImported);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase)
            && e.Message.Contains("different marks or grade", StringComparison.OrdinalIgnoreCase));

        var commit = await service.CommitAsync(result.Token!, allowUpdate: false);
        Assert.False(commit.Success);
        Assert.Null((await db.Context.ExamRegistrations.AsNoTracking().SingleAsync(er => er.Id == 1)).StudentRegistrationId);
    }

    [Fact]
    public async Task AlreadyImportedRow_IsNotCheckedAgainstTheGradeRules_ButANewRowIs()
    {
        // "Z" is not a grade of the scheme, so a new row carrying it is rejected.
        var row = ExamResultImportTests.ValidRow();
        row[ResultImportHeaders.GradeLetter] = "Z";

        using (var empty = ExamResultImportTests.CreateDb())
        using (var emptyCache = new MemoryCache(new MemoryCacheOptions()))
        using (var newWorkbook = ExamResultImportTests.BuildWorkbook([row]))
        {
            var newService = ExamResultImportTests.CreateService(empty, emptyCache, new TestAuditLogWriter());
            var rejected = await ValidatePageUploadAsync(newService, newWorkbook);

            Assert.False(rejected.Success);
            Assert.Contains(rejected.Errors, e => e.Column == ResultImportHeaders.GradeLetter);
        }

        // The same row, when that very result is already stored, writes nothing and passes.
        using var db = ExamResultImportTests.CreateDb(ctx =>
        {
            var stored = StoredSameResult();
            stored.GradeLetter = "Z";
            ctx.ExamSubjectResults.Add(stored);
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([row]);

        var result = await ValidatePageUploadAsync(service, workbook);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.True(Assert.Single(result.Rows).AlreadyImported);

        var commit = await service.CommitAsync(result.Token!, allowUpdate: false);
        Assert.True(commit.Success, commit.Message);
        Assert.Equal(1, commit.UnchangedCount);
        Assert.Equal("Z", (await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync()).GradeLetter);
    }

    [Fact]
    public async Task AlreadyImportedRow_StillFails_WhenItNamesAnotherSubjectName()
    {
        using var db = ExamResultImportTests.CreateDb(ctx => ctx.ExamSubjectResults.Add(StoredSameResult()));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        var row = ExamResultImportTests.ValidRow();
        row[ResultImportHeaders.SubjectName] = "Some Other Subject";
        using var workbook = ExamResultImportTests.BuildWorkbook([row]);

        var result = await ValidatePageUploadAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Equal(0, result.AlreadyImportedRows);
        Assert.Contains(result.Errors, e => e.Column == ResultImportHeaders.SubjectName);
    }

    [Fact]
    public async Task Commit_IsRefused_WhenTheStoredResultChangedAfterValidation()
    {
        using var db = ExamResultImportTests.CreateDb(ctx => ctx.ExamSubjectResults.Add(StoredSameResult()));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);

        var result = await ValidatePageUploadAsync(service, workbook);
        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));

        var stored = await db.Context.ExamSubjectResults.SingleAsync();
        stored.ObtainedMarksTheory = 60;
        await db.Context.SaveChangesAsync();
        db.Context.ChangeTracker.Clear();

        var commit = await service.CommitAsync(result.Token!, allowUpdate: false);

        Assert.False(commit.Success);
        Assert.Contains(commit.Errors, e =>
            e.Message.Contains("different marks or grade", StringComparison.OrdinalIgnoreCase));

        db.Context.ChangeTracker.Clear();
        Assert.Equal(60f, (await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync()).ObtainedMarksTheory);
        Assert.Null((await db.Context.ExamRegistrations.AsNoTracking().SingleAsync(er => er.Id == 1)).StudentRegistrationId);
        Assert.Equal(0, await db.Context.ExamResultImportBatches.CountAsync());
    }

    [Fact]
    public async Task SelectedScheduleAndSubject_RowWithTheStoredMarksAndGrade_IsAlreadyImported()
    {
        using var db = ExamResultImportTests.CreateDb(ctx => ctx.ExamSubjectResults.Add(StoredSameResult()));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);

        // Schedule and subject selected: the other validation path.
        var result = await ExamResultImportTests.ValidateAsync(service, workbook);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(1, result.AlreadyImportedRows);
        Assert.True(Assert.Single(result.Rows).AlreadyImported);

        var commit = await service.CommitAsync(result.Token!, allowUpdate: false);

        Assert.True(commit.Success, commit.Message);
        Assert.Equal(1, commit.UnchangedCount);
        Assert.Equal(0, commit.CreatedCount);
        Assert.Equal("Legacy", (await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync()).Remarks);
    }

    [Fact]
    public async Task SelectedScheduleAndSubject_FormOfAnotherCollege_IsNotComparedWithTheRow()
    {
        // Form 1 belongs to college 2; the office admin validates for college 1.
        using var db = ExamResultImportTests.CreateDb(ctx =>
        {
            ctx.Colleges.Add(new College
            {
                Id = 2,
                Code = "CL2",
                Name = "Other College",
                Email = "c2@c.com",
                PrincipalName = "Principal",
                PrincipalContactNumber = "000",
                CollegeTypeId = 1,
                IsActive = true
            });
            ctx.ExamRegistrations.Local.Single(er => er.Id == 1).CollegeId = 2;
            ctx.ExamSubjectResults.Add(StoredSameResult());
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var officeAdmin = new TestUserContext().WithUser("office-admin", null, null, [TestData.CollegeId], [Role.FacultyAdmin]);
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), officeAdmin);
        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);

        var result = await ExamResultImportTests.ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.False(Assert.Single(result.Rows).AlreadyImported);
        Assert.Contains(result.Errors, e =>
            e.Message.Contains("does not belong to the selected college", StringComparison.OrdinalIgnoreCase));
        // The row is told only that a result exists, not whether its marks match.
        Assert.Contains(result.Errors, e =>
            e.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase)
            && !e.Message.Contains("different", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ReplacingResults_StillRewritesAnIdenticalRow_WhenTheUploadAsksForIt()
    {
        using var db = ExamResultImportTests.CreateDb(ctx => ctx.ExamSubjectResults.Add(StoredSameResult()));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);

        var result = await ExamResultImportTests.ValidateAsync(service, workbook, allowUpdate: true);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(0, result.AlreadyImportedRows);
        Assert.False(Assert.Single(result.Rows).AlreadyImported);

        var commit = await service.CommitAsync(result.Token!, allowUpdate: true);

        Assert.True(commit.Success, commit.Message);
        Assert.Equal(1, commit.UpdatedCount);
        Assert.Equal(0, commit.UnchangedCount);
        Assert.Equal("Pass", (await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync()).Remarks);
    }
}
