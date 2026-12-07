using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Subjects;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// The result import ties every row to a student. An exam form that names no
/// student gets the student of the row's registration number. A student with no
/// form for a finished exam gets one, with the student attached, when the upload
/// asks for it and the user runs an exam office.
/// </summary>
public class ExamResultImportStudentLinkTests
{
    /// <summary>A finished Regular exam of semester 2; no student has a form on it.</summary>
    private const int FinishedScheduleId = 30;

    /// <summary>A registered student with no admission, no enrolment and no exam form.</summary>
    private const int NewStudentId = 3;

    private const int FinishedOfferingId = 102;
    private const int FinishedSecondOfferingId = 502;

    private static TestUserContext FacultyAdmin() => ResultImportSeed.FacultyAdmin();

    private static TestDb CreateDb(Action<AppDbContext>? extra = null) =>
        ExamResultImportTests.CreateDb(ctx =>
        {
            ctx.ExamSchedules.Add(TestData.Schedule(
                FinishedScheduleId, semesterInstanceId: 2, TestData.Regular,
                DateOnly.FromDateTime(DateTime.UtcNow.AddYears(-1)), null));

            ctx.StudentRegistrations.Add(TestData.StudentRegistration(NewStudentId, "past-student@test.com"));

            extra?.Invoke(ctx);
        });

    /// <summary>A row of the new student for the finished exam: Regular, Year 1 Part 2.</summary>
    private static Dictionary<string, string> PastExamRow(
        string registrationNo = "REG3",
        string examRollNo = "AG2021001")
    {
        var row = ExamResultImportTests.ValidRow(admissionId: 0, registrationNo, examRollNo);
        row[ResultImportHeaders.ExamTypeID] = TestData.Regular.ToString();
        row[ResultImportHeaders.Part] = "2";
        return row;
    }

    private static Task<ResultImportValidationResultDto> ValidateAsync(
        ExamResultImportService service,
        Stream workbook,
        bool createMissingForms,
        bool allowUpdate = false) =>
        service.ValidateAsync(
            workbook, "results.xlsx", workbook.Length,
            examScheduleId: null, subjectOfferingId: null, collegeId: null,
            allowUpdate, createMissingForms: createMissingForms);

    // ------------------------------------------------------------------
    // Existing exam forms
    // ------------------------------------------------------------------

    [Fact]
    public async Task ExistingForm_ThatNamesNoStudent_GetsTheStudentOfTheRow()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);

        var result = await ValidateAsync(service, workbook, createMissingForms: false);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(1, result.StudentsMatched);
        Assert.Equal(1, result.FormsToLink);
        Assert.Equal(0, result.FormsToCreate);
        Assert.True(result.Rows.Single().LinksStudent);
        Assert.Equal(1, result.Rows.Single().StudentRegistrationId);

        var commit = await service.CommitAsync(result.Token!, allowUpdate: false);

        Assert.True(commit.Success, commit.Message);
        Assert.Equal(1, commit.FormsLinkedCount);
        Assert.Equal(0, commit.FormsCreatedCount);

        db.Context.ChangeTracker.Clear();
        var form = await db.Context.ExamRegistrations.SingleAsync(er => er.Id == 1);
        Assert.Equal(1, form.StudentRegistrationId);

        var batch = await db.Context.ExamResultImportBatches.SingleAsync();
        Assert.Equal(1, batch.FormsLinkedCount);
        var importRow = await db.Context.ExamResultImportRows.SingleAsync();
        Assert.Equal(1, importRow.StudentRegistrationId);
        Assert.False(importRow.CreatedExamForm);
    }

    [Fact]
    public async Task ExistingForm_ThatAlreadyNamesItsStudent_IsLeftAsItIs()
    {
        using var db = CreateDb(ctx =>
            ctx.ExamRegistrations.Local.Single(er => er.Id == 1).StudentRegistrationId = 1);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);

        var result = await ValidateAsync(service, workbook, createMissingForms: false);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(1, result.FormsAlreadyLinked);
        Assert.Equal(0, result.FormsToLink);
        Assert.False(result.Rows.Single().LinksStudent);
    }

    [Fact]
    public async Task ExistingForm_ThatNamesAnotherStudent_IsRejected()
    {
        // Form 1 is found through admission 1, but it names student 2.
        using var db = CreateDb(ctx =>
            ctx.ExamRegistrations.Local.Single(er => er.Id == 1).StudentRegistrationId = 2);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);

        var result = await ValidateAsync(service, workbook, createMissingForms: false);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Column == ResultImportHeaders.RegistrationNo
            && e.Message.Contains("belongs to another student", StringComparison.OrdinalIgnoreCase)
            && e.Message.Contains("REG2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExistingForm_WhoseStudentIsUnknown_IsImportedAndCountedAsWithoutStudent()
    {
        // A legacy form with no link to any student, found by its roll number only.
        using var db = CreateDb(ctx =>
        {
            var legacy = TestData.ExamRegistration(9, ResultImportSeed.ScheduleId, voucherId: 0);
            legacy.ApplicationVoucherId = null;
            legacy.Status = RegistrationStatus.Registered;
            legacy.SymbolNumber = "LEG9";
            ctx.ExamRegistrations.Add(legacy);
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook(
            [ExamResultImportTests.ValidRow(admissionId: 0, registrationNo: "NOT-A-STUDENT", examRollNo: "LEG9")]);

        var result = await ValidateAsync(service, workbook, createMissingForms: false);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(0, result.StudentsMatched);
        Assert.Equal(0, result.FormsToLink);
        Assert.Equal(1, result.FormsWithoutStudent);
    }

    // ------------------------------------------------------------------
    // Creating a missing exam form
    // ------------------------------------------------------------------

    [Fact]
    public async Task StudentWithoutForm_IsRejected_WhenFormsAreNotCreated()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), FacultyAdmin());
        using var workbook = ExamResultImportTests.BuildWorkbook([PastExamRow()]);

        var result = await ValidateAsync(service, workbook, createMissingForms: false);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("was not found", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, result.FormsToCreate);
    }

    [Fact]
    public async Task CreatingForms_IsRefused_ForACollegeAdmin()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(
            db, cache, new TestAuditLogWriter(), ResultImportSeed.CollegeAdmin());
        using var workbook = ExamResultImportTests.BuildWorkbook([PastExamRow()]);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => ValidateAsync(service, workbook, createMissingForms: true));

        Assert.Equal(2, await db.Context.ExamRegistrations.CountAsync());
    }

    [Fact]
    public async Task StudentWithoutForm_GetsOneFormWithTheStudentAttached_AndItsResults()
    {
        using var db = CreateDb(AddSecondSubjectToTheFinishedExam);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var audit = new TestAuditLogWriter();
        var service = ExamResultImportTests.CreateService(db, cache, audit, FacultyAdmin());

        var second = PastExamRow();
        second[ResultImportHeaders.SubjectCode] = ResultImportSeed.SecondSubjectCode;
        second[ResultImportHeaders.SubjectName] = ResultImportSeed.SecondSubjectName;
        using var workbook = ExamResultImportTests.BuildWorkbook([PastExamRow(), second]);

        var result = await ValidateAsync(service, workbook, createMissingForms: true);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(1, result.StudentsMatched);
        Assert.Equal(1, result.FormsToCreate);
        Assert.All(result.Rows, row =>
        {
            Assert.True(row.CreatesExamForm);
            Assert.True(row.ExamRegistrationId < 0);
            Assert.Equal(FinishedScheduleId, row.ExamScheduleId);
            Assert.Equal(NewStudentId, row.StudentRegistrationId);
        });
        // Validation writes nothing.
        Assert.Equal(2, await db.Context.ExamRegistrations.CountAsync());

        var commit = await service.CommitAsync(result.Token!, allowUpdate: false);

        Assert.True(commit.Success, commit.Message);
        Assert.Equal(1, commit.FormsCreatedCount);
        Assert.Equal(2, commit.CreatedCount);

        db.Context.ChangeTracker.Clear();
        var form = await db.Context.ExamRegistrations.SingleAsync(er => er.ExamScheduleId == FinishedScheduleId);
        Assert.Equal(NewStudentId, form.StudentRegistrationId);
        Assert.Equal("AG2021001", form.SymbolNumber);
        Assert.Equal(RegistrationStatus.Registered, form.Status);
        Assert.True(form.IsActive);
        Assert.False(form.IsAppliedByStudent);
        Assert.Null(form.ApplicationVoucherId);
        Assert.Equal(TestData.TenantId, form.TenantId);
        Assert.Equal(TestData.CollegeId, form.CollegeId);
        Assert.Equal(TestData.ProgramId, form.ProgramsId);
        Assert.Equal(TestData.AcademicYearId, form.AcademicYearId);
        Assert.Equal("3.5", form.Sgpa);
        Assert.Contains(commit.BatchReference!, form.Remarks!);

        var results = await db.Context.ExamSubjectResults
            .Where(esr => esr.ExamRegistrationId == form.Id)
            .ToListAsync();
        Assert.Equal(
            new[] { FinishedOfferingId, FinishedSecondOfferingId },
            results.Select(r => r.SubjectOfferingId).Order().ToArray());
        Assert.All(results, r => Assert.Equal(FinishedScheduleId, r.ExamScheduleId));

        var batch = await db.Context.ExamResultImportBatches.SingleAsync();
        Assert.Equal(1, batch.FormsCreatedCount);
        var importRows = await db.Context.ExamResultImportRows.ToListAsync();
        Assert.All(importRows, r =>
        {
            Assert.True(r.CreatedExamForm);
            Assert.Equal(form.Id, r.ExamRegistrationId);
            Assert.Equal(NewStudentId, r.StudentRegistrationId);
        });

        Assert.Contains(audit.Entries, e => e.ActivityType == ActivityTypes.ResultImportCompleted);
    }

    [Fact]
    public async Task ImportingTheSameWorkbookAgain_FindsTheCreatedForm_AndCreatesNoSecondOne()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), FacultyAdmin());

        using (var first = ExamResultImportTests.BuildWorkbook([PastExamRow()]))
        {
            var validated = await ValidateAsync(service, first, createMissingForms: true);
            Assert.True((await service.CommitAsync(validated.Token!, allowUpdate: false)).Success);
        }

        using var again = ExamResultImportTests.BuildWorkbook([PastExamRow()]);
        var result = await ValidateAsync(service, again, createMissingForms: true, allowUpdate: true);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(0, result.FormsToCreate);
        Assert.Equal(1, result.FormsAlreadyLinked);
        Assert.Equal(1, result.ExistingRows);
        Assert.True(result.Rows.Single().ExamRegistrationId > 0);
        Assert.Equal(1, await db.Context.ExamRegistrations.CountAsync(er => er.ExamScheduleId == FinishedScheduleId));
    }

    [Fact]
    public async Task UploadingTheSameWorkbookAgainOnThePage_IsAlreadyImported_AndWritesNothing()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), FacultyAdmin());

        using (var first = ExamResultImportTests.BuildWorkbook([PastExamRow()]))
        {
            var validated = await ValidateAsync(service, first, createMissingForms: true);
            Assert.True((await service.CommitAsync(validated.Token!, allowUpdate: false)).Success);
        }

        // The page never asks to replace results, so the second upload does not either.
        using var again = ExamResultImportTests.BuildWorkbook([PastExamRow()]);
        var result = await ValidateAsync(service, again, createMissingForms: true);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(0, result.FormsToCreate);
        Assert.Equal(1, result.AlreadyImportedRows);

        var commit = await service.CommitAsync(result.Token!, allowUpdate: false);

        Assert.True(commit.Success, commit.Message);
        Assert.Equal(0, commit.CreatedCount);
        Assert.Equal(0, commit.UpdatedCount);
        Assert.Equal(1, commit.UnchangedCount);
        Assert.Equal(0, commit.FormsCreatedCount);
        Assert.Equal(1, await db.Context.ExamRegistrations.CountAsync(er => er.ExamScheduleId == FinishedScheduleId));
        Assert.Equal(1, await db.Context.ExamSubjectResults.CountAsync());
    }

    [Fact]
    public async Task CreatingAForm_IsRejected_ForAnExamThatHasNotFinished()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), FacultyAdmin());

        // The seeded Partial exam of semester 1 ends next month.
        var row = ExamResultImportTests.ValidRow(admissionId: 0, registrationNo: "REG3", examRollNo: "AG2021001");
        using var workbook = ExamResultImportTests.BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook, createMissingForms: true);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Message.Contains("has not finished", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, result.FormsToCreate);
    }

    [Fact]
    public async Task CreatingAForm_IsRejected_WhenTheRegistrationNumberIsNotAStudent()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), FacultyAdmin());
        using var workbook = ExamResultImportTests.BuildWorkbook([PastExamRow(registrationNo: "REG999")]);

        var result = await ValidateAsync(service, workbook, createMissingForms: true);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Column == ResultImportHeaders.RegistrationNo
            && e.Message.Contains("No student with registration number 'REG999'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CreatingAForm_IsRejected_WhenTheRollIsAnotherFormsSymbolNumber()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), FacultyAdmin());
        // SYM101 is the symbol number of student 1's form on the other exam.
        using var workbook = ExamResultImportTests.BuildWorkbook([PastExamRow(examRollNo: "SYM101")]);

        var result = await ValidateAsync(service, workbook, createMissingForms: true);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Column == ResultImportHeaders.ExamRollNo
            && e.Message.Contains("already the symbol number", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CreatingAForm_IsRejected_WhenTwoStudentsShareOneRollInTheWorkbook()
    {
        using var db = CreateDb(ctx =>
            ctx.StudentRegistrations.Add(TestData.StudentRegistration(4, "past-student-4@test.com")));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), FacultyAdmin());
        using var workbook = ExamResultImportTests.BuildWorkbook(
            [PastExamRow("REG3", "AG2021001"), PastExamRow("REG4", "AG2021001")]);

        var result = await ValidateAsync(service, workbook, createMissingForms: true);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 3 && e.Message.Contains("two different exam forms", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CreatingAForm_IsRejected_WhenTheStudentIsRegisteredInAnotherProgram()
    {
        using var db = CreateDb(ctx =>
            ctx.StudentRegistrations.Add(
                TestData.StudentRegistration(5, "other-program@test.com", TestData.ProgramIdOther)));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), FacultyAdmin());
        using var workbook = ExamResultImportTests.BuildWorkbook([PastExamRow(registrationNo: "REG5")]);

        var result = await ValidateAsync(service, workbook, createMissingForms: true);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Column == ResultImportHeaders.ProgramID
            && e.Message.Contains("registered in another program", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CreatingAForm_IsRejected_WhenNoExamExistsForTheRow()
    {
        using var db = CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), FacultyAdmin());

        // Year 2 Part 1 is semester 3: no Regular exam exists for it.
        var row = PastExamRow();
        row[ResultImportHeaders.Year] = "2";
        row[ResultImportHeaders.Part] = "1";
        using var workbook = ExamResultImportTests.BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook, createMissingForms: true);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Message.Contains("No exam exists", StringComparison.OrdinalIgnoreCase)
            && e.Message.Contains("semester 3", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AStudentWithAFormOnTheExam_NeverGetsASecondOne()
    {
        // Student 3 already has a form on the finished exam; the row's subject code is wrong.
        using var db = CreateDb(ctx =>
        {
            var existing = TestData.ExamRegistration(7, FinishedScheduleId, voucherId: 0);
            existing.ApplicationVoucherId = null;
            existing.Status = RegistrationStatus.Registered;
            existing.StudentRegistrationId = NewStudentId;
            existing.SymbolNumber = "AG2021001";
            ctx.ExamRegistrations.Add(existing);
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), FacultyAdmin());

        var row = PastExamRow();
        row[ResultImportHeaders.SubjectCode] = "NOPE";
        using var workbook = ExamResultImportTests.BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook, createMissingForms: true);

        Assert.False(result.Success);
        Assert.Equal(0, result.FormsToCreate);
        Assert.Contains(result.Errors, e =>
            e.Column == ResultImportHeaders.SubjectCode
            && e.Message.Contains("is not offered", StringComparison.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------
    // A student whose forms of other exams an earlier upload linked (I3)
    // ------------------------------------------------------------------

    [Fact]
    public async Task StudentLinkedToAFormOfAnotherExam_IsFoundByTheRoll_ForThisExam()
    {
        using var db = CreateDb(ctx => LinkedByAnEarlierUpload(ctx));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook(
            [ExamResultImportTests.ValidRow(admissionId: 0, registrationNo: "REG3", examRollNo: "LEG3")]);

        var result = await ValidateAsync(service, workbook, createMissingForms: false);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        var row = result.Rows.Single();
        Assert.Equal(LegacyFormId, row.ExamRegistrationId);
        Assert.Equal(ResultImportSeed.ScheduleId, row.ExamScheduleId);
        Assert.Equal(NewStudentId, row.StudentRegistrationId);
        Assert.True(row.LinksStudent);
        Assert.Equal(1, result.FormsToLink);

        var commit = await service.CommitAsync(result.Token!, allowUpdate: false);

        Assert.True(commit.Success, commit.Message);
        Assert.Equal(1, commit.CreatedCount);
        Assert.Equal(1, commit.FormsLinkedCount);
        Assert.Equal(0, commit.FormsCreatedCount);

        db.Context.ChangeTracker.Clear();
        var legacy = await db.Context.ExamRegistrations.SingleAsync(er => er.Id == LegacyFormId);
        Assert.Equal(NewStudentId, legacy.StudentRegistrationId);
        var stored = Assert.Single(await db.Context.ExamSubjectResults.ToListAsync());
        Assert.Equal(LegacyFormId, stored.ExamRegistrationId);
        Assert.Equal(ResultImportSeed.ScheduleId, stored.ExamScheduleId);
    }

    [Fact]
    public async Task StudentAdmissionWithFormsOfOtherExamsOnly_IsFoundByTheRoll_ForThisExam()
    {
        // Admission 1 reaches form 1, on the Partial exam. The row is for the finished
        // Regular exam, where the student's form is a legacy one with no student.
        using var db = CreateDb(ctx => ctx.ExamRegistrations.Add(LegacyForm(12, FinishedScheduleId, "LEG1")));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());

        var row = PastExamRow(registrationNo: "REG1", examRollNo: "LEG1");
        row[ResultImportHeaders.StudentAdmissionID] = "1";
        using var workbook = ExamResultImportTests.BuildWorkbook([row]);

        var result = await ValidateAsync(service, workbook, createMissingForms: false);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(12, result.Rows.Single().ExamRegistrationId);
        Assert.Equal(FinishedScheduleId, result.Rows.Single().ExamScheduleId);
        Assert.Equal(1, result.Rows.Single().StudentRegistrationId);
    }

    [Fact]
    public async Task RollOfAFormThatNamesAnotherStudent_IsRejected_ForAStudentLinkedElsewhere()
    {
        using var db = CreateDb(ctx => LinkedByAnEarlierUpload(ctx, legacyOwnerId: 2));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook(
            [ExamResultImportTests.ValidRow(admissionId: 0, registrationNo: "REG3", examRollNo: "LEG3")]);

        var result = await ValidateAsync(service, workbook, createMissingForms: false);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Column == ResultImportHeaders.RegistrationNo
            && e.Message.Contains("belongs to another student", StringComparison.OrdinalIgnoreCase)
            && e.Message.Contains("REG2", StringComparison.Ordinal));
        Assert.Empty(await db.Context.ExamSubjectResults.ToListAsync());
    }

    [Fact]
    public async Task StudentLinkedElsewhere_WithNoFormForThisExam_IsStillReported()
    {
        using var db = CreateDb(ctx => LinkedByAnEarlierUpload(ctx, withLegacyForm: false));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook(
            [ExamResultImportTests.ValidRow(admissionId: 0, registrationNo: "REG3", examRollNo: "LEG3")]);

        var result = await ValidateAsync(service, workbook, createMissingForms: false);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Message.Contains("has no exam registration for exam type", StringComparison.OrdinalIgnoreCase));
    }

    private const int LegacyFormId = 11;

    /// <summary>
    /// Student 3 as an earlier upload leaves them: their form on another exam (the
    /// finished Regular exam) names them. Their form for the row's exam (the Partial
    /// exam) is a legacy one that names no student, or <paramref name="legacyOwnerId"/>,
    /// and is found by its roll only.
    /// </summary>
    private static void LinkedByAnEarlierUpload(AppDbContext ctx, int? legacyOwnerId = null, bool withLegacyForm = true)
    {
        var earlier = LegacyForm(10, FinishedScheduleId, "OLD3");
        earlier.StudentRegistrationId = NewStudentId;
        ctx.ExamRegistrations.Add(earlier);

        if (!withLegacyForm) return;

        var legacy = LegacyForm(LegacyFormId, ResultImportSeed.ScheduleId, "LEG3");
        legacy.StudentRegistrationId = legacyOwnerId;
        ctx.ExamRegistrations.Add(legacy);
    }

    /// <summary>A registered form with no voucher, enrolment or student: found by its symbol number only.</summary>
    private static ExamRegistration LegacyForm(int id, int scheduleId, string symbolNumber)
    {
        var form = TestData.ExamRegistration(id, scheduleId, voucherId: 0);
        form.ApplicationVoucherId = null;
        form.Status = RegistrationStatus.Registered;
        form.SymbolNumber = symbolNumber;
        return form;
    }

    /// <summary>A second subject in semester 2, so one student has two rows for the finished exam.</summary>
    private static void AddSecondSubjectToTheFinishedExam(AppDbContext ctx)
    {
        ctx.SubjectCatalogs.Add(new SubjectCatalog
        {
            Id = 2,
            TenantId = TestData.TenantId,
            SubjectCode = ResultImportSeed.SecondSubjectCode,
            SubjectName = ResultImportSeed.SecondSubjectName,
            SubjectTypeId = 1,
            IsActive = true
        });

        ctx.SubjectOfferings.Add(new SubjectOffering
        {
            Id = FinishedSecondOfferingId,
            TenantId = TestData.TenantId,
            SubjectCatalogId = 2,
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
    }
}
