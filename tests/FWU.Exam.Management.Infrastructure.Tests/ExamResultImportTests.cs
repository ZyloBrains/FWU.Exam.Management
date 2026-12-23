using ClosedXML.Excel;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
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
/// End-to-end validation and commit tests for the strict 28-column result
/// import contract. Every test uses a clean two-student schedule so that
/// admission -> registration mapping is unambiguous.
/// </summary>
public class ExamResultImportTests
{
    private const int ScheduleId = ResultImportSeed.ScheduleId;
    private const int OfferingId = MarksEntryTestSeed.CurrentOfferingId;

    /// <summary>The seeded college's code (<see cref="TestData.SeedBase"/>): the wide layout's Code column.</summary>
    internal const string TestCollegeCode = "CLG";

    /// <summary>The seeded students' gender (<see cref="TestData.SeedBase"/>).</summary>
    internal const string TestGender = "Other";

    [Fact]
    public void WideHeaderContract_MatchesTheAgreedColumnListExactly()
    {
        const string expected =
            "SN\tCode\tRegistration No\tStudent Name\tType\tExam Roll No\t" +
            "SUB1\tPR1\tIR1\tTH1\tT1\tG1\tSUB2\tPR2\tIR2\tTH2\tT2\tG2\t" +
            "SUB3\tPR3\tIR3\tTH3\tT3\tG3\tSUB4\tPR4\tIR4\tTH4\tT4\tG4\t" +
            "SUB5\tPR5\tIR5\tTH5\tT5\tG5\tSUB6\tPR6\tIR6\tTH6\tT6\tG6\t" +
            "SUB7\tPR7\tIR7\tTH7\tT7\tG7\tSUB8\tPR8\tIR8\tTH8\tT8\tG8\t" +
            "SUB9\tPR9\tIR9\tTH9\tT9\tG9\tSUB10\tPR10\tIR10\tTH10\tT10\tG10\t" +
            "SUB11\tPR11\tIR11\tEM11\tTH11\tDiff11\tID11\tT11\tG11\t" +
            "SUB12\tPR12\tIR12\tEM12\tTH12\tDiff12\tID12\tT12\tG12\t" +
            "Total\tSGPA\tRemark\tIsResultConfirm\tGender";

        Assert.Equal(expected, string.Join("\t", ResultImportWideHeaders.Required));
    }

    // ------------------------------------------------------------------
    // Validation: workbook shape
    // ------------------------------------------------------------------

    [Fact]
    public async Task Validate_MissingRequiredHeader_ReportsHeaderError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var headers = ResultImportHeaders.All
            .Where(h => h != ResultImportHeaders.GradePoint)
            .ToArray();
        using var workbook = BuildWorkbook([ValidRow()], headers);

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Empty(result.Rows);
        Assert.Contains(result.Errors, e =>
            e.Row == 1
            && e.Column == ResultImportHeaders.GradePoint
            && e.Message.Contains("missing", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_DuplicateHeader_ReportsHeaderError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var headers = ResultImportHeaders.All
            .Append(ResultImportHeaders.RegistrationNo)
            .ToArray();
        using var workbook = BuildWorkbook([ValidRow()], headers);

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 1
            && e.Column == ResultImportHeaders.RegistrationNo
            && e.Message.Contains("Duplicate", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_UnexpectedHeader_ReportsHeaderError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var headers = ResultImportHeaders.All.Append("Bogus").ToArray();
        using var workbook = BuildWorkbook([ValidRow()], headers);

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 1
            && e.Message.Contains("Unexpected column 'Bogus'", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_EmptyWorkbook_ReportsError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());

        using var workbook = new XLWorkbook();
        workbook.Worksheets.Add("Results");
        using var stream = Save(workbook);

        var result = await ValidateAsync(service, stream);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            !e.Row.HasValue && e.Message.Contains("workbook is empty", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_MultipleWorksheets_ReportsError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());

        using var workbook = new XLWorkbook();
        workbook.Worksheets.Add("Results");
        workbook.Worksheets.Add("Extra");
        using var stream = Save(workbook);

        var result = await ValidateAsync(service, stream);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Message.Contains("exactly one worksheet", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_HeaderOnlyWorkbook_ReportsNoDataRows()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([]);

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Empty(result.Rows);
        Assert.Contains(result.Errors, e =>
            e.Message.Contains("no data rows", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_WrongFileExtension_IsRejected()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow()]);

        var result = await ValidateAsync(service, workbook, fileName: "results.csv");

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Message.Contains("Only .xlsx workbooks", StringComparison.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------
    // Validation: row values
    // ------------------------------------------------------------------

    [Fact]
    public async Task Validate_NonNumericMarks_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var row = ValidRow();
        row[ResultImportHeaders.TheoryMarks] = "not-a-number";
        using var workbook = BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Equal(1, result.InvalidRows);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.TheoryMarks
            && e.Message.Contains("invariant format", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_NegativeMarks_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var row = ValidRow();
        row[ResultImportHeaders.TheoryMarks] = "-1";
        using var workbook = BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.TheoryMarks
            && e.Message.Contains("Cannot be negative", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_MarksAboveFullMarks_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var row = ValidRow();
        row[ResultImportHeaders.TheoryMarks] = "150";
        using var workbook = BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.TheoryMarks
            && e.Message.Contains("exceed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_UnknownGradeLetter_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var row = ValidRow();
        row[ResultImportHeaders.GradeLetter] = "Z";
        using var workbook = BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.GradeLetter
            && e.Message.Contains("not defined", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_GradePointMismatch_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var row = ValidRow();
        row[ResultImportHeaders.GradePoint] = "2.0";
        using var workbook = BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.GradePoint
            && e.Message.Contains("does not match", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_FormulaCell_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook(
            [ValidRow()],
            mutate: ws => ws.Cell(2, 17).FormulaA1 = "=1+1");

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.TheoryMarks
            && e.Message.Contains("Formulas are not allowed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_DuplicateStudentRows_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow(), ValidRow()]);

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Equal(2, result.TotalRows);
        Assert.Equal(1, result.InvalidRows);
        Assert.Equal(1, result.ValidRows);
        Assert.Contains(result.Errors, e =>
            e.Row == 3
            && e.Column == ResultImportHeaders.StudentAdmissionID
            && e.Message.Contains("Duplicate student row", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_StudentNotRegisteredForSchedule_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow(99, "REG99", "R199")]);

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.StudentAdmissionID
            && e.Message.Contains("not registered for the selected exam schedule", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_WrongSubject_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var row = ValidRow();
        row[ResultImportHeaders.SubjectCode] = "OTHER";
        using var workbook = BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.SubjectCode
            && e.Message.Contains("does not match the resolved offering", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_RowCollegeMismatch_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var row = ValidRow();
        row[ResultImportHeaders.CollegeID] = "2";
        using var workbook = BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.CollegeID
            && e.Message.Contains("College does not match", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_SubjectOfferingOutsideSchedule_Throws()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow()]);

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            ValidateAsync(service, workbook, offeringId: 102));
    }

    [Fact]
    public async Task Validate_StudentUser_IsNotAuthorized()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var user = new TestUserContext().WithUser("student-user", null, null, [], [Role.Student]);
        var service = CreateService(db, cache, new TestAuditLogWriter(), user);
        using var workbook = BuildWorkbook([ValidRow()]);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ValidateAsync(service, workbook));
    }

    // ------------------------------------------------------------------
    // Validation: existing results
    // ------------------------------------------------------------------

    [Fact]
    public async Task Validate_ExistingResult_RejectedUnlessUpdateAuthorized()
    {
        using var db = CreateDb(ctx => ctx.ExamSubjectResults.Add(ResultImportSeed.ExistingResult()));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow()]);

        var rejected = await ValidateAsync(service, workbook);
        Assert.False(rejected.Success);
        Assert.Equal(1, rejected.ExistingRows);
        Assert.Contains(rejected.Errors, e =>
            e.Row == 2
            && e.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase));

        workbook.Position = 0;
        var allowed = await ValidateAsync(service, workbook, allowUpdate: true);
        Assert.True(allowed.Success);
        Assert.True(Assert.Single(allowed.Rows).ExistingResult);
    }

    // ------------------------------------------------------------------
    // Commit
    // ------------------------------------------------------------------

    [Fact]
    public async Task Commit_ValidMultiRowWorkbook_CreatesResultsWithAudit()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var audit = new TestAuditLogWriter();
        var service = CreateService(db, cache, audit);
        using var workbook = BuildWorkbook([ValidRow(1, "REG1", "R101"), ValidRow(2, "REG2", "R102")]);

        var validation = await ValidateAsync(service, workbook);
        Assert.True(validation.Success);
        Assert.Equal(2, validation.TotalRows);
        Assert.Equal(2, validation.ValidRows);
        Assert.False(string.IsNullOrWhiteSpace(validation.Token));

        var commit = await service.CommitAsync(validation.Token!, allowUpdate: false);

        Assert.True(commit.Success, commit.Message);
        Assert.Equal(2, commit.CreatedCount);
        Assert.Equal(0, commit.UpdatedCount);

        var results = await db.Context.ExamSubjectResults
            .AsNoTracking()
            .Where(r => r.ExamScheduleId == ScheduleId && r.SubjectOfferingId == OfferingId)
            .OrderBy(r => r.ExamRegistrationId)
            .ToListAsync();

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.Equal(50f, r.ObtainedMarksTheory));
        Assert.All(results, r => Assert.Equal("S", r.GradeLetter));
        Assert.All(results, r => Assert.Equal("Pass", r.Remarks));
        Assert.All(results, r => Assert.Equal(TestData.Partial, r.ExamTypeId));
        Assert.All(results, r => Assert.False(r.IsSubmitted));

        var registrations = await db.Context.ExamRegistrations
            .AsNoTracking()
            .OrderBy(er => er.Id)
            .ToListAsync();
        Assert.All(registrations, er => Assert.Equal("3.5", er.Sgpa));

        var replay = await service.CommitAsync(validation.Token!, allowUpdate: false);
        Assert.False(replay.Success);
        Assert.Contains("already been committed", replay.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Contains(audit.Entries, e => e.ActivityType == ActivityTypes.ResultImportValidated);
        Assert.Contains(audit.Entries, e => e.ActivityType == ActivityTypes.ResultImportCompleted);
    }

    [Fact]
    public async Task Commit_ValidWorkbook_PersistsDedicatedImportBatchAndRows()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow(1, "REG1", "R101"), ValidRow(2, "REG2", "R102")]);

        var validation = await ValidateAsync(service, workbook);
        Assert.True(validation.Success);

        var commit = await service.CommitAsync(validation.Token!, allowUpdate: false);
        Assert.True(commit.Success, commit.Message);
        Assert.NotNull(commit.ImportBatchId);
        Assert.False(string.IsNullOrWhiteSpace(commit.BatchReference));

        var batch = await db.Context.ExamResultImportBatches
            .Include(b => b.Rows)
            .AsNoTracking()
            .SingleAsync();

        Assert.Equal(commit.ImportBatchId, batch.Id);
        Assert.Equal(commit.BatchReference, batch.BatchReference);
        Assert.Equal("results.xlsx", batch.FileName);
        Assert.Equal(2, batch.RowCount);
        Assert.Equal(2, batch.CreatedCount);
        Assert.Equal(0, batch.UpdatedCount);
        Assert.Equal("Completed", batch.Status);
        Assert.Equal(ScheduleId, batch.ExamScheduleId);
        Assert.Equal(OfferingId, batch.SubjectOfferingId);

        Assert.Equal(2, batch.Rows.Count);
        Assert.All(batch.Rows, r => Assert.False(r.WasUpdate));
        Assert.All(batch.Rows, r => Assert.NotNull(r.ExamSubjectResultId));
        Assert.All(batch.Rows, r => Assert.Equal("Pass", r.ResultStatus));

        var resultIds = await db.Context.ExamSubjectResults
            .AsNoTracking()
            .Select(r => r.Id)
            .ToListAsync();
        Assert.Equal(2, resultIds.Count);
        Assert.All(batch.Rows, r => Assert.Contains(r.ExamSubjectResultId!.Value, resultIds));
    }

    [Fact]
    public async Task Commit_AuthorizedUpdate_RecordsWasUpdateInImportBatch()
    {
        using var db = CreateDb(ctx => ctx.ExamSubjectResults.Add(ResultImportSeed.ExistingResult(theory: 11)));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow()]);

        var validation = await ValidateAsync(service, workbook, allowUpdate: true);
        Assert.True(validation.Success);

        var commit = await service.CommitAsync(validation.Token!, allowUpdate: true);
        Assert.True(commit.Success, commit.Message);

        var batch = await db.Context.ExamResultImportBatches
            .Include(b => b.Rows)
            .AsNoTracking()
            .SingleAsync();
        Assert.Equal(0, batch.CreatedCount);
        Assert.Equal(1, batch.UpdatedCount);

        var row = Assert.Single(batch.Rows);
        Assert.True(row.WasUpdate);
        Assert.Equal(50f, row.TheoryMarks);
        Assert.Equal(
            await db.Context.ExamSubjectResults.AsNoTracking().Select(r => r.Id).SingleAsync(),
            row.ExamSubjectResultId);
    }

    [Fact]
    public async Task Commit_RevalidationFailure_LeavesExistingDataUntouched()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow()]);

        var validation = await ValidateAsync(service, workbook);
        Assert.True(validation.Success);

        db.Context.ExamSubjectResults.Add(ResultImportSeed.ExistingResult(theory: 11));
        await db.Context.SaveChangesAsync();

        var commit = await service.CommitAsync(validation.Token!, allowUpdate: false);

        Assert.False(commit.Success);
        Assert.Contains(commit.Errors, e =>
            e.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase));

        var results = await db.Context.ExamSubjectResults.AsNoTracking().ToListAsync();
        Assert.Single(results);
        Assert.Equal(11f, results[0].ObtainedMarksTheory);
    }

    [Fact]
    public async Task Commit_UpdateAuthorized_UpdatesAndIsIdempotent()
    {
        using var db = CreateDb(ctx => ctx.ExamSubjectResults.Add(ResultImportSeed.ExistingResult(theory: 11)));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow()]);

        var validation = await ValidateAsync(service, workbook, allowUpdate: true);
        Assert.True(validation.Success);

        var commit = await service.CommitAsync(validation.Token!, allowUpdate: true);
        Assert.True(commit.Success, commit.Message);
        Assert.Equal(0, commit.CreatedCount);
        Assert.Equal(1, commit.UpdatedCount);

        var updated = await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync();
        Assert.Equal(50f, updated.ObtainedMarksTheory);
        Assert.Equal("S", updated.GradeLetter);

        workbook.Position = 0;
        var secondValidation = await ValidateAsync(service, workbook, allowUpdate: true);
        Assert.True(secondValidation.Success);

        var secondCommit = await service.CommitAsync(secondValidation.Token!, allowUpdate: true);
        Assert.True(secondCommit.Success, secondCommit.Message);
        Assert.Equal(0, secondCommit.CreatedCount);
        Assert.Equal(1, secondCommit.UpdatedCount);
        Assert.Equal(1, await db.Context.ExamSubjectResults.CountAsync());
        Assert.Equal(1, await db.Context.ExamSubjectResults.Select(r => r.Id).Distinct().CountAsync());
    }

    [Fact]
    public async Task Commit_UpdateNotReconfirmed_IsRejected()
    {
        using var db = CreateDb(ctx => ctx.ExamSubjectResults.Add(ResultImportSeed.ExistingResult()));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow()]);

        var validation = await ValidateAsync(service, workbook, allowUpdate: true);
        Assert.True(validation.Success);

        var commit = await service.CommitAsync(validation.Token!, allowUpdate: false);

        Assert.False(commit.Success);
        Assert.Contains("re-confirmed", commit.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(10f, (await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync()).ObtainedMarksTheory);
    }

    [Fact]
    public async Task Commit_InvalidToken_IsRejected()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());

        var commit = await service.CommitAsync("not-a-real-token", allowUpdate: false);

        Assert.False(commit.Success);
        Assert.Contains("expired or is invalid", commit.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Commit_PersistenceFailure_RollsBackAllRows()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var grades = new ToggleGradeCalculationService(new GradeCalculationService(db.Context));
        var audit = new TestAuditLogWriter();
        var service = CreateService(db, cache, audit, grades: grades);
        using var workbook = BuildWorkbook([ValidRow(1, "REG1", "R101"), ValidRow(2, "REG2", "R102")]);

        var validation = await ValidateAsync(service, workbook);
        Assert.True(validation.Success);

        grades.ThrowOnAssign = true;
        var commit = await service.CommitAsync(validation.Token!, allowUpdate: false);

        Assert.False(commit.Success);
        Assert.Contains("no changes were saved", commit.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, await db.Context.ExamSubjectResults.CountAsync());
        Assert.Equal(0, await db.Context.ExamResultImportBatches.CountAsync());
        Assert.Equal(0, await db.Context.ExamResultImportRows.CountAsync());
        Assert.Contains(audit.Entries, e =>
            e.ActivityType == ActivityTypes.ResultImportFailed && e.Severity == AuditSeverity.Error);
    }

    // ------------------------------------------------------------------
    // Template / export / error report
    // ------------------------------------------------------------------

    [Fact]
    public async Task DownloadTemplate_WritesWideHeaderRowAndOneRowPerStudent()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());

        var bytes = await service.DownloadTemplateAsync(ScheduleId, OfferingId, TestData.CollegeId);

        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var ws = workbook.Worksheet("Results");

        AssertWideHeaders(ws);

        Assert.Equal(3, ws.LastRowUsed()!.RowNumber());
        Assert.Equal(TestCollegeCode, ws.Cell(2, ColumnOf(ws, "Code")).GetString());
        Assert.Equal(TestGender, ws.Cell(2, ColumnOf(ws, "Gender")).GetString());
        Assert.Equal(1d, ws.Cell(2, ColumnOf(ws, "SN")).GetDouble());
        Assert.Equal("REG1", ws.Cell(2, ColumnOf(ws, "Registration No")).GetString());
        Assert.Equal("REG2", ws.Cell(3, ColumnOf(ws, "Registration No")).GetString());
        Assert.Equal("SUB1", ws.Cell(2, ColumnOf(ws, "SUB1")).GetString());
        Assert.Equal("SUB1", ws.Cell(3, ColumnOf(ws, "SUB1")).GetString());
        Assert.True(ws.Cell(2, ColumnOf(ws, "TH1")).IsEmpty());
        Assert.True(ws.Cell(2, ColumnOf(ws, "Total")).IsEmpty());
    }

    [Fact]
    public async Task ExportResults_WritesWideHeaderAndSubjectBlocks()
    {
        using var db = CreateDb(ctx => ctx.ExamSubjectResults.Add(ResultImportSeed.ExistingResult(theory: 50)));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var audit = new TestAuditLogWriter();
        var service = CreateService(db, cache, audit);

        var bytes = await service.ExportResultsAsync(ScheduleId, OfferingId, TestData.CollegeId, null);

        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var ws = workbook.Worksheet("Results");

        AssertWideHeaders(ws);
        Assert.Equal(2, ws.LastRowUsed()!.RowNumber());

        Assert.Equal(TestCollegeCode, ws.Cell(2, ColumnOf(ws, "Code")).GetString());
        Assert.Equal(TestGender, ws.Cell(2, ColumnOf(ws, "Gender")).GetString());
        Assert.Equal("REG1", ws.Cell(2, ColumnOf(ws, "Registration No")).GetString());
        Assert.Equal("SUB1", ws.Cell(2, ColumnOf(ws, "SUB1")).GetString());
        Assert.Equal(XLDataType.Number, ws.Cell(2, ColumnOf(ws, "TH1")).DataType);
        Assert.Equal(50d, ws.Cell(2, ColumnOf(ws, "TH1")).GetDouble());
        Assert.Equal(50d, ws.Cell(2, ColumnOf(ws, "T1")).GetDouble());
        Assert.Equal("S", ws.Cell(2, ColumnOf(ws, "G1")).GetString());
        Assert.Equal(50d, ws.Cell(2, ColumnOf(ws, "Total")).GetDouble());
        Assert.Equal("Pass", ws.Cell(2, ColumnOf(ws, "Remark")).GetString());
        Assert.True(ws.AutoFilter.IsEnabled);

        Assert.Contains(audit.Entries, e => e.ActivityType == ActivityTypes.ResultExported);
    }

    [Fact]
    public async Task ExportResults_CanBeReImported()
    {
        using var db = CreateDb(ctx => ctx.ExamSubjectResults.Add(ResultImportSeed.ExistingResult(theory: 42)));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());

        var bytes = await service.ExportResultsAsync(ScheduleId, OfferingId, TestData.CollegeId, null);

        using var stream = new MemoryStream(bytes);
        var validation = await ValidateAsync(service, stream, allowUpdate: true, scheduleId: null, offeringId: null);

        Assert.True(validation.Success, string.Join("; ", validation.Errors.Select(e => e.Message)));
        var row = Assert.Single(validation.Rows);
        Assert.Equal(42f, row.TheoryMarks);
        Assert.Equal(ScheduleId, row.ExamScheduleId);
        Assert.Equal(OfferingId, row.SubjectOfferingId);
    }

    [Fact]
    public async Task Validate_WideCodeIsACollegeCode_NotAnExamScheduleId()
    {
        // The university's sheets carry the college code in Code (for example
        // SCH016). Its digits are not an exam id: the student sits exam 21, and
        // a code naming no college the student has a form at is ignored.
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());

        var wideRow = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SN"] = "1",
            ["Code"] = "SCH016",
            ["Registration No"] = "REG1",
            ["Student Name"] = "Test Student",
            ["Type"] = "Partial",
            ["Exam Roll No"] = "R101",
            ["SUB1"] = "SUB1",
            ["TH1"] = "42",
            ["T1"] = "42",
            ["G1"] = "S",
            ["Gender"] = "Male"
        };

        using var workbook = BuildWorkbook([wideRow], ResultImportWideHeaders.Required);
        var validation = await ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.True(validation.Success, string.Join("; ", validation.Errors.Select(e => e.Message)));
        var row = Assert.Single(validation.Rows);
        Assert.Equal("SCH016", row.CollegeCode);
        Assert.Equal(ScheduleId, row.ExamScheduleId);
        Assert.Equal(OfferingId, row.SubjectOfferingId);
    }

    [Fact]
    public async Task ValidateAndCommit_WideDuplicateSubjectBlocks_MergesComponentsIntoOneResult()
    {
        using var db = CreateDb(ctx =>
        {
            ResultImportSeed.AddSecondSubject(ctx);

            var offering = ctx.SubjectOfferings.Local.Single(o => o.Id == ResultImportSeed.SecondOfferingId);
            offering.HasPractical = true;
            offering.HasInternal = true;
            offering.PracticalFullMarks = 25;
            offering.PracticalPassMarks = 10;
            offering.InternalTheoryFullMarks = 25;
            offering.InternalTheoryPassMarks = 10;
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());

        // SUB1 and SUB2 both hold the same subject code (the legacy sample does
        // this); the later block complements the earlier one. The sheet Total is
        // a stale aggregate and must not block the import.
        var wideRow = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SN"] = "1",
            ["Code"] = TestCollegeCode,
            ["Registration No"] = "REG1",
            ["Student Name"] = "Test Student",
            ["Type"] = "Partial",
            ["Exam Roll No"] = "R101",
            ["SUB1"] = ResultImportSeed.SecondSubjectCode,
            ["TH1"] = "20",
            ["T1"] = "20",
            ["G1"] = "S",
            ["SUB2"] = ResultImportSeed.SecondSubjectCode,
            ["PR2"] = "18",
            ["IR2"] = "12",
            ["TH2"] = "40",
            ["T2"] = "70",
            ["G2"] = "S",
            ["Total"] = "999",
            ["Remark"] = "Pass",
            ["Gender"] = "Male",
            ["IsResultConfirm"] = "false"
        };

        using var workbook = BuildWorkbook([wideRow], ResultImportWideHeaders.Required);
        var validation = await ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.True(validation.Success, string.Join("; ", validation.Errors.Select(e => e.Message)));
        var row = Assert.Single(validation.Rows);
        Assert.True(row.MergedDuplicateBlocks);
        Assert.Equal(ResultImportSeed.SecondSubjectCode, row.SubjectCode);
        Assert.Equal(40f, row.TheoryMarks!.Value);
        Assert.Equal(18f, row.PracticalMarks!.Value);
        Assert.Equal(12f, row.InternalMarks!.Value);
        Assert.Equal("S", row.GradeLetter);

        var commit = await service.CommitAsync(validation.Token!, allowUpdate: false);

        Assert.True(commit.Success, commit.Message);
        Assert.Equal(1, commit.CreatedCount);
        Assert.Equal(0, commit.UpdatedCount);

        var result = await db.Context.ExamSubjectResults.AsNoTracking().SingleAsync();
        Assert.Equal(40f, result.ObtainedMarksTheory);
        Assert.Equal(18f, result.ObtainedMarksPractical);
        Assert.Equal(12f, result.ObtainedMarksTheoryInternal);

        var importRow = await db.Context.ExamResultImportRows.AsNoTracking().SingleAsync();
        Assert.Equal(ResultImportSeed.SecondSubjectCode, importRow.SubjectCode);
        Assert.Equal(40f, importRow.TheoryMarks);
        Assert.False(importRow.WasUpdate);
    }

    [Fact]
    public async Task DownloadErrorReport_WritesRowLevelErrors()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow(99, "REG99", "R199")]);

        var validation = await ValidateAsync(service, workbook);
        Assert.False(validation.Success);
        Assert.False(string.IsNullOrWhiteSpace(validation.Token));

        var bytes = await service.DownloadErrorReportAsync(validation.Token!);

        using var report = new XLWorkbook(new MemoryStream(bytes));
        var ws = report.Worksheet("Errors");
        Assert.Equal("Stage", ws.Cell(1, 1).GetString());
        Assert.Equal("Excel Row", ws.Cell(1, 2).GetString());
        Assert.Equal("Column", ws.Cell(1, 3).GetString());
        Assert.Equal("Reason", ws.Cell(1, 4).GetString());

        var reasons = ws.Column(4).CellsUsed().Skip(1).Select(c => c.GetString()).ToList();
        Assert.Contains(reasons, r => r.Contains("not registered", StringComparison.OrdinalIgnoreCase));

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            service.DownloadErrorReportAsync("missing-token"));
    }

    // ------------------------------------------------------------------
    // Validation: auto-resolution without a selection
    // ------------------------------------------------------------------

    [Fact]
    public async Task Validate_WithoutSelection_AutoResolvesRegistrationAndOffering()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow()]);

        var result = await ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.True(result.AutoResolved);
        Assert.Contains("resolved", result.ContextSummary, StringComparison.OrdinalIgnoreCase);

        var row = Assert.Single(result.Rows);
        Assert.Equal(1, row.ExamRegistrationId);
        Assert.Equal(ScheduleId, row.ExamScheduleId);
        Assert.Equal(OfferingId, row.SubjectOfferingId);
        Assert.Equal(1, result.ValidRows);
    }

    [Fact]
    public async Task Validate_WithoutSelection_MissingExamType_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var row = ValidRow();
        row[ResultImportHeaders.ExamTypeID] = "";
        using var workbook = BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.ExamTypeID
            && e.Message.Contains("Exam type is required", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_WithoutSelection_MissingAcademicYear_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var row = ValidRow();
        row[ResultImportHeaders.AcademicYearID] = "";
        using var workbook = BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.AcademicYearID
            && e.Message.Contains("Academic year is required", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_WithoutSelection_UnknownSubjectCode_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var row = ValidRow();
        row[ResultImportHeaders.SubjectCode] = "NOPE";
        using var workbook = BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.SubjectCode
            && e.Message.Contains("not offered", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_WithoutSelection_AmbiguousRegistration_ReportsRowError()
    {
        using var db = CreateDb(ctx =>
        {
            MarksEntryTestSeed.AddPartialSchedule(ctx, 22);

            var duplicate = TestData.ExamRegistration(10, 22, voucherId: 1, semesterEnrollmentId: 1);
            duplicate.ApplicationVoucherId = null;
            duplicate.Status = RegistrationStatus.CollegeVerified;
            ctx.ExamRegistrations.Add(duplicate);
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var row = ValidRow();

        // The second sitting has no roll, so the roll is the only value that can
        // separate the two registrations. Clearing it makes the row ambiguous.
        row[ResultImportHeaders.ExamRollNo] = "";
        using var workbook = BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.StudentAdmissionID
            && e.Message.Contains("More than one exam registration", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_WithoutSelection_RollOnlyRow_ResolvesLegacyStyleRegistration()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var row = ValidRow();

        // Exported legacy rows have no admission, registration number, or name.
        row[ResultImportHeaders.StudentAdmissionID] = "";
        row[ResultImportHeaders.RegistrationNo] = "";
        row[ResultImportHeaders.FullName] = "";
        row[ResultImportHeaders.ExamRollNo] = "R102";
        using var workbook = BuildWorkbook([row]);

        var validation = await ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.True(validation.Success, string.Join("; ", validation.Errors.Select(e => e.Message)));
        var resolved = Assert.Single(validation.Rows);
        Assert.Equal(2, resolved.ExamRegistrationId);
        Assert.Equal(0, resolved.StudentAdmissionId);

        var commit = await service.CommitAsync(validation.Token!, allowUpdate: false);

        Assert.True(commit.Success, commit.Message);
        Assert.Equal(1, commit.CreatedCount);
        Assert.Equal(1, await db.Context.ExamSubjectResults.CountAsync());
    }

    [Fact]
    public async Task Validate_RowWithoutAdmissionOrRoll_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var row = ValidRow();
        row[ResultImportHeaders.StudentAdmissionID] = "";
        row[ResultImportHeaders.ExamRollNo] = "";
        using var workbook = BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.ExamRollNo
            && e.Message.Contains("Provide StudentAdmissionID or ExamRollNo", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_WithoutSelection_InactiveOfferingWithSameCode_IsIgnored()
    {
        using var db = CreateDb(ctx => ctx.SubjectOfferings.Add(new SubjectOffering
        {
            Id = 503,
            TenantId = TestData.TenantId,
            SubjectCatalogId = 1,
            ProgramId = TestData.ProgramId,
            SemesterId = 1,
            CurriculumVersionId = MarksEntryTestSeed.NewVersionId,
            IsActive = false,
            IsCompulsory = true,
            DisplayOrder = 2,
            HasTheory = true,
            HasPractical = false,
            HasInternal = false,
            TheoryFullMarks = 100,
            TheoryPassMarks = 40
        }));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow()]);

        var result = await ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(OfferingId, Assert.Single(result.Rows).SubjectOfferingId);
    }

    [Fact]
    public async Task Validate_WithoutSelection_SubjectCodeSelectsBetweenSchedules()
    {
        using var db = CreateDb(ctx =>
        {
            ctx.SubjectCatalogs.Add(new SubjectCatalog
            {
                Id = 3,
                TenantId = TestData.TenantId,
                SubjectCode = "SUB9",
                SubjectName = "Subject 9",
                SubjectTypeId = 1,
                IsActive = true
            });
            ctx.SubjectOfferings.Add(new SubjectOffering
            {
                Id = 502,
                TenantId = TestData.TenantId,
                SubjectCatalogId = 3,
                ProgramId = TestData.ProgramId,
                SemesterId = 2,
                IsActive = true,
                IsCompulsory = true,
                DisplayOrder = 2,
                HasTheory = true,
                HasPractical = false,
                HasInternal = false,
                TheoryFullMarks = 100,
                TheoryPassMarks = 40
            });

            MarksEntryTestSeed.AddPartialSchedule(ctx, 23, semesterInstanceId: 2);

            var secondSitting = TestData.ExamRegistration(11, 23, voucherId: 1, semesterEnrollmentId: 1);
            secondSitting.ApplicationVoucherId = null;
            secondSitting.Status = RegistrationStatus.CollegeVerified;
            secondSitting.ExamRollNumber = "R101";
            ctx.ExamRegistrations.Add(secondSitting);
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        var row = ValidRow();

        // Admission 1 now has two registrations; only schedule 23 offers SUB9.
        row[ResultImportHeaders.SubjectCode] = "SUB9";
        row[ResultImportHeaders.SubjectName] = "Subject 9";
        using var workbook = BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        var resolved = Assert.Single(result.Rows);
        Assert.Equal(23, resolved.ExamScheduleId);
        Assert.Equal(502, resolved.SubjectOfferingId);
    }

    [Fact]
    public async Task Validate_SoftDeletedDuplicateResult_DoesNotBlockImport()
    {
        using var db = CreateDb(ctx =>
        {
            var deleted = ResultImportSeed.ExistingResult(id: 101);
            deleted.IsActive = false;
            ctx.ExamSubjectResults.Add(deleted);
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow()]);

        var validation = await ValidateAsync(service, workbook, allowUpdate: false);

        Assert.True(validation.Success, string.Join("; ", validation.Errors.Select(e => e.Message)));
        Assert.False(Assert.Single(validation.Rows).ExistingResult);

        var commit = await service.CommitAsync(validation.Token!, allowUpdate: false);

        Assert.True(commit.Success, commit.Message);
        Assert.Equal(1, commit.CreatedCount);
        var active = await db.Context.ExamSubjectResults.AsNoTracking()
            .Where(r => r.IsActive)
            .ToListAsync();
        Assert.Single(active);
    }

    [Fact]
    public async Task Validate_WithoutSelection_CollegeOutsideScope_ReportsRowError()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var user = ResultImportSeed.FacultyAdmin(collegeIds: [2]);
        var service = CreateService(db, cache, new TestAuditLogWriter(), user);
        using var workbook = BuildWorkbook([ValidRow()]);

        var result = await ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.CollegeID
            && e.Message.Contains("outside your faculty", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_WithoutSelection_ResolvesEachSubjectPerRow()
    {
        using var db = CreateDb(ResultImportSeed.AddSecondSubject);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([
            ValidRow(1, "REG1", "R101"),
            SecondSubjectRow(1, "REG1", "R101"),
            ValidRow(2, "REG2", "R102"),
            SecondSubjectRow(2, "REG2", "R102")
        ]);

        var result = await ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(4, result.ValidRows);
        Assert.All(result.Rows, r => Assert.Equal(ScheduleId, r.ExamScheduleId));

        var firstSubject = result.Rows.Single(r => r.StudentAdmissionId == 1 && r.SubjectCode == "SUB1");
        Assert.Equal(OfferingId, firstSubject.SubjectOfferingId);

        var secondSubject = result.Rows.Single(r => r.StudentAdmissionId == 1 && r.SubjectCode == "SUB2");
        Assert.Equal(ResultImportSeed.SecondOfferingId, secondSubject.SubjectOfferingId);
    }

    [Fact]
    public async Task Commit_WithoutSelection_AutoResolvedRows_ArePersisted()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow(1, "REG1", "R101"), ValidRow(2, "REG2", "R102")]);

        var validation = await ValidateAsync(service, workbook, scheduleId: null, offeringId: null);
        Assert.True(validation.Success, string.Join("; ", validation.Errors.Select(e => e.Message)));

        var commit = await service.CommitAsync(validation.Token!, allowUpdate: false);

        Assert.True(commit.Success, commit.Message);
        Assert.Equal(2, commit.CreatedCount);

        var results = await db.Context.ExamSubjectResults
            .AsNoTracking()
            .Where(r => r.ExamScheduleId == ScheduleId && r.SubjectOfferingId == OfferingId)
            .ToListAsync();
        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.Equal(50f, r.ObtainedMarksTheory));
    }

    [Fact]
    public async Task DownloadTemplate_WithoutSelection_WritesHeadersOnly()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());

        var bytes = await service.DownloadTemplateAsync(null, null, null);

        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var ws = workbook.Worksheet("Results");

        Assert.Equal(1, ws.LastRowUsed()!.RowNumber());
        AssertWideHeaders(ws);
    }

    [Fact]
    public async Task ExportResults_ByToken_AfterCommit_ExportsTheUploadedRows()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow(1, "REG1", "R101"), ValidRow(2, "REG2", "R102")]);

        var validation = await ValidateAsync(service, workbook, scheduleId: null, offeringId: null);
        Assert.True(validation.Success, string.Join("; ", validation.Errors.Select(e => e.Message)));

        var commit = await service.CommitAsync(validation.Token!, allowUpdate: false);
        Assert.True(commit.Success, commit.Message);

        var bytes = await service.ExportResultsAsync(null, null, null, validation.Token);

        using var exported = new XLWorkbook(new MemoryStream(bytes));
        var ws = exported.Worksheet("Results");

        AssertWideHeaders(ws);
        Assert.Equal(3, ws.LastRowUsed()!.RowNumber());
        Assert.Equal("REG1", ws.Cell(2, ColumnOf(ws, "Registration No")).GetString());
        Assert.Equal("REG2", ws.Cell(3, ColumnOf(ws, "Registration No")).GetString());
        Assert.Equal(50d, ws.Cell(2, ColumnOf(ws, "TH1")).GetDouble());
        Assert.Equal(50d, ws.Cell(3, ColumnOf(ws, "TH1")).GetDouble());
    }

    [Fact]
    public async Task ExportResults_ByToken_WithoutCommit_ExportsOnlyExistingResults()
    {
        using var db = CreateDb(ctx => ctx.ExamSubjectResults.Add(ResultImportSeed.ExistingResult(theory: 42)));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = BuildWorkbook([ValidRow(1, "REG1", "R101"), ValidRow(2, "REG2", "R102")]);

        var validation = await ValidateAsync(service, workbook, allowUpdate: true, scheduleId: null, offeringId: null);
        Assert.True(validation.Success, string.Join("; ", validation.Errors.Select(e => e.Message)));
        Assert.True(validation.Rows.Single(r => r.StudentAdmissionId == 1).ExistingResult);

        var bytes = await service.ExportResultsAsync(null, null, null, validation.Token);

        using var exported = new XLWorkbook(new MemoryStream(bytes));
        var ws = exported.Worksheet("Results");
        Assert.Equal(2, ws.LastRowUsed()!.RowNumber());
        Assert.Equal("REG1", ws.Cell(2, ColumnOf(ws, "Registration No")).GetString());
        Assert.Equal(42d, ws.Cell(2, ColumnOf(ws, "TH1")).GetDouble());
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    internal static TestDb CreateDb(Action<AppDbContext>? extra = null) =>
        new(TestTenantContext.Standard(), ctx =>
        {
            ResultImportSeed.Seed(ctx);
            extra?.Invoke(ctx);
        });

    internal static ExamResultImportService CreateService(
        TestDb db,
        IMemoryCache cache,
        TestAuditLogWriter audit,
        TestUserContext? user = null,
        IGradeCalculationService? grades = null) =>
        new(
            db.Context,
            user ?? ResultImportSeed.FacultyAdmin(),
            grades ?? new GradeCalculationService(db.Context),
            audit,
            cache);

    internal static Task<ResultImportValidationResultDto> ValidateAsync(
        ExamResultImportService service,
        Stream workbook,
        bool allowUpdate = false,
        int? scheduleId = ScheduleId,
        int? offeringId = OfferingId,
        string fileName = "results.xlsx",
        long? fileLength = null) =>
        service.ValidateAsync(
            workbook,
            fileName,
            fileLength ?? workbook.Length,
            scheduleId,
            offeringId,
            TestData.CollegeId,
            allowUpdate);

    internal static Dictionary<string, string> ValidRow(
        int admissionId = 1,
        string registrationNo = "REG1",
        string examRollNo = "R101") =>
        new(StringComparer.Ordinal)
        {
            [ResultImportHeaders.RegistrationNo] = registrationNo,
            [ResultImportHeaders.StudentAdmissionID] = admissionId.ToString(),
            [ResultImportHeaders.FullName] = "Test Student",
            [ResultImportHeaders.AcademicYearID] = TestData.AcademicYearId.ToString(),
            [ResultImportHeaders.Year] = "1",
            [ResultImportHeaders.Part] = "1",
            [ResultImportHeaders.ExamTypeID] = TestData.Partial.ToString(),
            [ResultImportHeaders.SubjectCode] = "SUB1",
            [ResultImportHeaders.SubjectName] = "Subject 1",
            [ResultImportHeaders.CreditHour] = "",
            [ResultImportHeaders.TheoryFullMark] = "100",
            [ResultImportHeaders.PracticalFullMark] = "",
            [ResultImportHeaders.InternalFullMark] = "",
            [ResultImportHeaders.TheoryPassMark] = "40",
            [ResultImportHeaders.PracticalPassMark] = "",
            [ResultImportHeaders.InternalPassMark] = "",
            [ResultImportHeaders.TheoryMarks] = "50",
            [ResultImportHeaders.PracticalMarks] = "",
            [ResultImportHeaders.InternalMarks] = "",
            [ResultImportHeaders.GradeLetter] = "S",
            [ResultImportHeaders.GradePoint] = "3.5",
            [ResultImportHeaders.Sgpa] = "3.5",
            [ResultImportHeaders.ResultStatus] = "Pass",
            [ResultImportHeaders.ExamRollNo] = examRollNo,
            [ResultImportHeaders.ExamRollNoCoding] = "",
            [ResultImportHeaders.CollegeID] = TestData.CollegeId.ToString(),
            [ResultImportHeaders.ProgramID] = TestData.ProgramId.ToString(),
            [ResultImportHeaders.LevelID] = TestData.LevelId.ToString()
        };

    private static Dictionary<string, string> SecondSubjectRow(
        int admissionId = 1,
        string registrationNo = "REG1",
        string examRollNo = "R101")
    {
        var row = ValidRow(admissionId, registrationNo, examRollNo);
        row[ResultImportHeaders.SubjectCode] = ResultImportSeed.SecondSubjectCode;
        row[ResultImportHeaders.SubjectName] = ResultImportSeed.SecondSubjectName;
        return row;
    }

    private static void AssertWideHeaders(IXLWorksheet ws, int headerRow = 1)
    {
        var headers = ResultImportWideHeaders.Required;
        Assert.Equal(headers.Length, ws.LastColumnUsed()!.ColumnNumber());
        for (var column = 0; column < headers.Length; column++)
            Assert.Equal(headers[column], ws.Cell(headerRow, column + 1).GetString());
    }

    private static int ColumnOf(IXLWorksheet ws, string header)
    {
        var lastColumn = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
        for (var column = 1; column <= lastColumn; column++)
        {
            if (string.Equals(ws.Cell(1, column).GetString(), header, StringComparison.OrdinalIgnoreCase))
                return column;
        }

        throw new InvalidOperationException($"Column '{header}' was not found.");
    }

    internal static MemoryStream BuildWorkbook(
        IReadOnlyList<Dictionary<string, string>> rows,
        string[]? headers = null,
        Action<IXLWorksheet>? mutate = null)
    {
        headers ??= ResultImportHeaders.All;

        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Results");

        for (var column = 0; column < headers.Length; column++)
            ws.Cell(1, column + 1).Value = headers[column];

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var rowNumber = rowIndex + 2;
            for (var column = 0; column < headers.Length; column++)
            {
                if (rows[rowIndex].TryGetValue(headers[column], out var value) && !string.IsNullOrEmpty(value))
                    ws.Cell(rowNumber, column + 1).Value = value;
            }
        }

        mutate?.Invoke(ws);
        return Save(workbook);
    }

    private static MemoryStream Save(XLWorkbook workbook)
    {
        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    /// <summary>
    /// Wraps the real grade service so a test can fail the commit loop after
    /// validation has succeeded, proving the transaction rolls back.
    /// </summary>
    private sealed class ToggleGradeCalculationService(IGradeCalculationService inner) : IGradeCalculationService
    {
        public bool ThrowOnAssign { get; set; }

        public GradingScheme? ResolveSchemeForProgram(int programId, int? academicYearId = null) =>
            inner.ResolveSchemeForProgram(programId, academicYearId);

        public GradeResult CalculateGrade(float totalMarks, SubjectOffering subjectOffering, GradingScheme? gradingScheme = null) =>
            inner.CalculateGrade(totalMarks, subjectOffering, gradingScheme);

        public GradeResult CalculateTheoryGrade(float? theoryMarks, float? theoryInternalMarks, SubjectOffering offering, GradingScheme? gradingScheme = null) =>
            inner.CalculateTheoryGrade(theoryMarks, theoryInternalMarks, offering, gradingScheme);

        public GradeResult CalculatePracticalGrade(float? practicalMarks, SubjectOffering offering, GradingScheme? gradingScheme = null) =>
            inner.CalculatePracticalGrade(practicalMarks, offering, gradingScheme);

        public decimal? GetGradePointValue(string gradeLetter, GradingScheme gradingScheme) =>
            inner.GetGradePointValue(gradeLetter, gradingScheme);

        public bool IsStudentPassing(float? theoryMarks, float? practicalMarks, SubjectOffering offering, bool isSupplementary = false) =>
            inner.IsStudentPassing(theoryMarks, practicalMarks, offering, isSupplementary);

        public bool IsStudentPassing(ExamSubjectResult result, SubjectOffering offering, bool isSupplementary = false) =>
            inner.IsStudentPassing(result, offering, isSupplementary);

        public bool IsStudentPassing(float? theoryMarks, float? practicalMarks, float? theoryInternalMarks, SubjectOffering offering, bool isSupplementary = false) =>
            inner.IsStudentPassing(theoryMarks, practicalMarks, theoryInternalMarks, offering, isSupplementary);

        public GradeResult FailingGrade(GradingScheme? gradingScheme) =>
            inner.FailingGrade(gradingScheme);

        public float CalculateTotalMarks(float? theory, float? practical, float? theoryInternal, float? practicalInternal) =>
            inner.CalculateTotalMarks(theory, practical, theoryInternal, practicalInternal);

        public void AssignGrades(ExamSubjectResult result, SubjectOffering offering, bool isSupplementary = false)
        {
            // Validation grades a scratch entity (no registration); the commit
            // loop only grades persisted-row candidates with a registration id.
            if (ThrowOnAssign && result.ExamRegistrationId > 0)
                throw new InvalidOperationException("Simulated persistence failure.");

            inner.AssignGrades(result, offering, isSupplementary);
        }
    }
}

/// <summary>
/// Two clean admissions/registrations on a partial schedule (21). Reuses the
/// marks-entry curriculum and grading seed so grade resolution matches the
/// production path without the ambiguous voucher mappings used by re-exam tests.
/// </summary>
internal static class ResultImportSeed
{
    public const int ScheduleId = MarksEntryTestSeed.ScheduleId;
    public const int SecondOfferingId = 501;
    public const string SecondSubjectCode = "SUB2";
    public const string SecondSubjectName = "Subject 2";
    public const string AdminUserId = "result-import-admin";

    /// <summary>The seeded faculty (from <see cref="TestData.SeedCollegeForStandardTenant"/>); both programs belong to it.</summary>
    public const int FacultyId = 99;

    /// <summary>The exam office of the seeded faculty: the default user of the import tests.</summary>
    public static TestUserContext FacultyAdmin(int facultyId = FacultyId, int[]? collegeIds = null) =>
        new TestUserContext().WithUser(AdminUserId, facultyId, null, collegeIds ?? [TestData.CollegeId], [Role.FacultyAdmin]);

    public static TestUserContext CollegeAdmin() =>
        new TestUserContext().WithUser(AdminUserId, null, TestData.CollegeId, [], [Role.CollegeAdmin]);

    public static void Seed(AppDbContext ctx)
    {
        MarksEntryTestSeed.SeedPartialContext(ctx);
        MarksEntryTestSeed.AddPartialSchedule(ctx);

        foreach (var program in ctx.Programs.Local)
            program.FacultyId = FacultyId;

        for (var id = 1; id <= 2; id++)
        {
            var registration = TestData.StudentRegistration(id, $"result-student{id}@test.com");
            registration.StudentAdmissionId = id;
            ctx.StudentRegistrations.Add(registration);

            ctx.Users.Add(TestData.User($"result-student-user-{id}", $"result-student{id}@test.com"));
            ctx.StudentAdmissions.Add(TestData.Admission(id, $"result-student-user-{id}"));
            ctx.Set<SemesterEnrollment>().Add(TestData.Enrollment(id, id, 1));

            var examRegistration = TestData.ExamRegistration(id, ScheduleId, voucherId: id);
            examRegistration.ApplicationVoucherId = null;
            examRegistration.Status = RegistrationStatus.CollegeVerified;
            examRegistration.SemesterEnrollmentId = id;
            examRegistration.ExamRollNumber = $"R10{id}";
            examRegistration.SymbolNumber = $"SYM10{id}";
            ctx.ExamRegistrations.Add(examRegistration);
        }
    }

    public static ExamSubjectResult ExistingResult(
        int id = 100,
        int examRegistrationId = 1,
        float theory = 10) =>
        new()
        {
            Id = id,
            TenantId = TestData.TenantId,
            ExamRegistrationId = examRegistrationId,
            ExamTypeId = TestData.Partial,
            SubjectOfferingId = MarksEntryTestSeed.CurrentOfferingId,
            ExamScheduleId = ScheduleId,
            ObtainedMarksTheory = theory,
            GradeLetter = "S",
            Remarks = "Pass",
            GradingSchemeId = MarksEntryTestSeed.ScheduleSchemeId,
            IsActive = true,
            IsSubmitted = true
        };

    /// <summary>Second semester-1 subject on the same curriculum version as the
    /// schedule, used to prove per-row subject resolution in auto mode.</summary>
    public static void AddSecondSubject(AppDbContext ctx)
    {
        ctx.SubjectCatalogs.Add(new SubjectCatalog
        {
            Id = 2,
            TenantId = TestData.TenantId,
            SubjectCode = SecondSubjectCode,
            SubjectName = SecondSubjectName,
            SubjectTypeId = 1,
            IsActive = true
        });

        ctx.SubjectOfferings.Add(new SubjectOffering
        {
            Id = SecondOfferingId,
            TenantId = TestData.TenantId,
            SubjectCatalogId = 2,
            ProgramId = TestData.ProgramId,
            SemesterId = 1,
            CurriculumVersionId = MarksEntryTestSeed.NewVersionId,
            IsActive = true,
            IsCompulsory = true,
            DisplayOrder = 2,
            HasTheory = true,
            HasPractical = false,
            HasInternal = false,
            TheoryFullMarks = 100,
            TheoryPassMarks = 40
        });
    }
}
