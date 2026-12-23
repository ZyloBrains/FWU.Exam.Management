using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// FWUEMIS parity P5: the certificate issue register. Issue numbers run per document type
/// and office and are never reused; transcripts need a published result and are unlimited;
/// provisional, migration and original certificates are one live copy per student; reprints,
/// returns and cancellations are recorded; everything stays inside the user's college scope.
/// </summary>
public class CertificateRegisterServiceTests
{
    private const int ScheduleId = MarksEntryTestSeed.ScheduleId;
    private const int OfferingId = MarksEntryTestSeed.CurrentOfferingId;

    private static TestUserContext SuperAdmin() =>
        new TestUserContext().WithUser("admin", null, null, [], [Role.SuperAdmin]);

    private static CertificateRegisterService Service(TestDb db, TestUserContext? user = null, TestAuditLogWriter? audit = null) =>
        new(db.Context, user ?? SuperAdmin(), db.Tenant, new GradeCalculationService(db.Context), audit ?? new TestAuditLogWriter(), new TestTenantSettingsService());

    private static ResultRecord Published(string registrationNumber, int scheduleId = ScheduleId) => new()
    {
        TenantId = TestData.TenantId,
        AcademicYearId = TestData.AcademicYearId,
        ProgramsId = TestData.ProgramId,
        ExamTypeId = TestData.Partial,
        CollegeId = TestData.CollegeId,
        Year = "1",
        Part = "1",
        RegistrationNumber = registrationNumber,
        SymbolNumber = "SYM1",
        DateOfBirthBs = "2050-01-01",
        ExamScheduleId = scheduleId,
        ResultRecordMasterId = 0,
        Gpa = "3.50",
        Result = "Pass"
    };

    /// <summary>
    /// One student (REG1) on the partial schedule with one graded subject of 3 credits.
    /// The schedule scheme has the single pass letter S worth 3.5 points and, when asked,
    /// one division band. The result is published through a ResultRecord when asked.
    /// </summary>
    private static TestDb Seed(string grade = "S", bool published = true, bool withDivisionBand = true, Action<AppDbContext>? extra = null) =>
        new(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);
            ctx.SubjectCatalogs.Local.First(c => c.Id == 1).CreditHours = 3;

            if (withDivisionBand)
            {
                ctx.DivisionRules.Add(new DivisionRule
                {
                    GradingSchemeId = MarksEntryTestSeed.ScheduleSchemeId,
                    MinCgpa = 3.00m,
                    MaxCgpa = 4.00m,
                    Name = "First",
                    NameNepali = "प्रथम",
                    DisplayOrder = 1
                });
            }

            ctx.StudentRegistrations.Add(TestData.StudentRegistration(1, "stu1@test.com"));
            ctx.ApplicationVouchers.Add(TestData.Voucher(1, 1, ScheduleId));
            var form = TestData.ExamRegistration(1, ScheduleId, 1);
            form.Status = RegistrationStatus.CollegeVerified;
            form.SymbolNumber = "SYM1";
            form.StudentRegistrationId = 1;
            ctx.ExamRegistrations.Add(form);

            var row = MarksEntryTestSeed.PinnedResult(1, 1, OfferingId, ScheduleId, TestData.Partial, theory: true);
            row.ObtainedMarksTheory = 70;
            row.GradeLetter = grade;
            row.Remarks = grade == "F" ? "Fail" : "Pass";
            ctx.ExamSubjectResults.Add(row);

            if (published)
                ctx.ResultRecords.Add(Published("REG1"));

            extra?.Invoke(ctx);
        });

    private static IssueCertificateDto Issue(IssuedDocumentType type, int studentId = 1) => new()
    {
        StudentRegistrationId = studentId,
        DocumentType = type,
        DocumentNumber = "FORM-001",
        IssuedDateBs = "2082-09-09"
    };

    // ------------------------------------------------------------------
    // Issue numbers
    // ------------------------------------------------------------------

    [Fact]
    public async Task IssueNumbers_RunPerDocumentType_AndACancelledNumberIsNeverReused()
    {
        using var db = Seed();
        var service = Service(db);

        var first = await service.IssueAsync(Issue(IssuedDocumentType.Transcript), "clerk");
        var second = await service.IssueAsync(Issue(IssuedDocumentType.Transcript), "clerk");
        var migration = await service.IssueAsync(Issue(IssuedDocumentType.Migration), "clerk");

        Assert.True(first.Success, first.Message);
        Assert.True(second.Success, second.Message);
        Assert.True(migration.Success, migration.Message);
        Assert.Equal(1, first.IssueNumber);
        Assert.Equal(2, second.IssueNumber);
        Assert.Equal(1, migration.IssueNumber);

        var cancel = await service.CancelAsync(second.IssuedDocumentId!.Value, "boss", "wrong form");
        Assert.True(cancel.Success, cancel.Message);

        Assert.Equal(3, await service.GetNextIssueNumberAsync(IssuedDocumentType.Transcript));
        Assert.Equal(2, await service.GetNextIssueNumberAsync(IssuedDocumentType.Migration));
        Assert.Equal(1, await service.GetNextIssueNumberAsync(IssuedDocumentType.Original));

        var third = await service.IssueAsync(Issue(IssuedDocumentType.Transcript), "clerk");
        Assert.Equal(3, third.IssueNumber);
    }

    [Fact]
    public async Task IssueNumbers_RunPerOffice()
    {
        // The same type in another tenant starts at 1: the number is per office.
        using var db = Seed(extra: ctx =>
        {
            // The other office must exist: IssuedDocuments.TenantId is a foreign key.
            ctx.Tenants.Add(new Domain.Entities.Tenant
            {
                Id = 77,
                Name = "Other Office",
                OfficeCode = "OO",
                ContactNumber = "000",
                Address = "Elsewhere",
                Email = "other@office.test",
                IsActive = true
            });
            ctx.IssuedDocuments.Add(new Domain.Entities.Exams.IssuedDocument
            {
                TenantId = 77,
                DocumentType = IssuedDocumentType.Transcript,
                IssueNumber = 40,
                StudentRegistrationId = 1,
                IssuedDate = DateTime.UtcNow,
                IsActive = true
            });
        });

        var issued = await Service(db).IssueAsync(Issue(IssuedDocumentType.Transcript), "clerk");

        Assert.True(issued.Success, issued.Message);
        Assert.Equal(1, issued.IssueNumber);
    }

    // ------------------------------------------------------------------
    // Issue rules
    // ------------------------------------------------------------------

    [Fact]
    public async Task Issue_Transcript_IsRefusedWithoutAPublishedResult()
    {
        using var db = Seed(published: false);

        var outcome = await Service(db).IssueAsync(Issue(IssuedDocumentType.Transcript), "clerk");

        Assert.False(outcome.Success);
        Assert.Contains("published result", outcome.Message);
        Assert.Equal(0, await db.Context.IssuedDocuments.CountAsync());
    }

    [Fact]
    public async Task Issue_Transcript_WithAFailedSubject_NeedsIssueAnyway()
    {
        using var db = Seed(grade: "F");
        var service = Service(db);

        var refused = await service.IssueAsync(Issue(IssuedDocumentType.Transcript), "clerk");
        Assert.False(refused.Success);
        Assert.Contains("failed subject", refused.Message);

        var dto = Issue(IssuedDocumentType.Transcript);
        dto.AllowIncomplete = true;
        var allowed = await service.IssueAsync(dto, "clerk");
        Assert.True(allowed.Success, allowed.Message);
    }

    [Fact]
    public async Task Issue_Provisional_IsRefusedWithAFailedSubject_AndAllowedWhenEverySubjectPassed()
    {
        using var failed = Seed(grade: "F");
        var refused = await Service(failed).IssueAsync(Issue(IssuedDocumentType.Provisional), "clerk");
        Assert.False(refused.Success);
        Assert.Contains("failed", refused.Message);

        using var passed = Seed();
        var allowed = await Service(passed).IssueAsync(Issue(IssuedDocumentType.Provisional), "clerk");
        Assert.True(allowed.Success, allowed.Message);
    }

    [Fact]
    public async Task Issue_Original_OnlyOneLiveCopyPerStudent_UntilCancelled()
    {
        using var db = Seed();
        var service = Service(db);

        var first = await service.IssueAsync(Issue(IssuedDocumentType.Original), "clerk");
        Assert.True(first.Success, first.Message);

        var second = await service.IssueAsync(Issue(IssuedDocumentType.Original), "clerk");
        Assert.False(second.Success);
        Assert.Contains("already issued", second.Message);
        Assert.Contains("issue no. 1", second.Message);

        Assert.True((await service.CancelAsync(first.IssuedDocumentId!.Value, "boss", "spoiled form")).Success);

        var third = await service.IssueAsync(Issue(IssuedDocumentType.Original), "clerk");
        Assert.True(third.Success, third.Message);
        Assert.Equal(2, third.IssueNumber);
    }

    [Fact]
    public async Task Issue_Migration_NeedsNoPublishedResult()
    {
        using var db = Seed(published: false);

        var outcome = await Service(db).IssueAsync(Issue(IssuedDocumentType.Migration), "clerk");

        Assert.True(outcome.Success, outcome.Message);
        var stored = await db.Context.IssuedDocuments.AsNoTracking().SingleAsync();
        Assert.Null(stored.Cgpa);
        Assert.Null(stored.CompletionYear);
    }

    [Fact]
    public async Task Issue_StoresWhatWasPrinted_CgpaDivisionCompletionYearAndUser()
    {
        using var db = Seed();
        var audit = new TestAuditLogWriter();

        var outcome = await Service(db, audit: audit).IssueAsync(Issue(IssuedDocumentType.Transcript), "clerk");

        Assert.True(outcome.Success, outcome.Message);
        var stored = await db.Context.IssuedDocuments.AsNoTracking().SingleAsync();
        Assert.Equal(IssuedDocumentType.Transcript, stored.DocumentType);
        Assert.Equal(1, stored.IssueNumber);
        Assert.Equal("FORM-001", stored.DocumentNumber);
        Assert.Equal(3.50m, stored.Cgpa);
        Assert.Equal("First", stored.Division);
        Assert.Equal("प्रथम", stored.DivisionNepali);
        Assert.Equal("2081", stored.CompletionYear);
        Assert.Equal("clerk", stored.IssuedByUsername);
        Assert.Equal("2082-09-09", stored.IssuedDateBs);
        Assert.Equal(TestData.ProgramId, stored.ProgramId);
        Assert.Equal(TestData.TenantId, stored.TenantId);
        Assert.True(stored.IsActive);
        Assert.False(stored.IsPrinted);
        Assert.Contains(audit.Entries, e => e.ActivityType == ActivityTypes.CertificateIssued);
    }

    [Fact]
    public async Task StudentSummary_ReportsPublishedResultsAndIssuedDocuments()
    {
        using var db = Seed();
        var service = Service(db);
        await service.IssueAsync(Issue(IssuedDocumentType.Transcript), "clerk");

        var summary = await service.GetStudentSummaryAsync(1);

        Assert.NotNull(summary);
        Assert.Equal("REG1", summary.RegistrationNumber);
        Assert.Equal("Test Student", summary.StudentName);
        Assert.Equal(1, summary.PublishedExams);
        Assert.Equal(1, summary.SubjectsCounted);
        Assert.Equal(3m, summary.CreditsCounted);
        Assert.Equal(3.50m, summary.Cgpa);
        Assert.Equal("First", summary.Division);
        Assert.False(summary.HasFailedSubject);
        Assert.Equal("2081", summary.LatestPublishedAcademicYear);
        var issued = Assert.Single(summary.IssuedDocuments);
        Assert.Equal(IssuedDocumentType.Transcript, issued.DocumentType);
    }

    [Fact]
    public async Task StudentSummary_WithoutDivisionBands_HasCgpaButNoDivision()
    {
        using var db = Seed(withDivisionBand: false);

        var summary = await Service(db).GetStudentSummaryAsync(1);

        Assert.NotNull(summary);
        Assert.Equal(3.50m, summary.Cgpa);
        Assert.Null(summary.Division);
    }

    // ------------------------------------------------------------------
    // Reprint, return, cancel
    // ------------------------------------------------------------------

    [Fact]
    public async Task Reprint_CountsEachReprint_AndRefusesACancelledDocument()
    {
        using var db = Seed();
        var service = Service(db);
        var issued = await service.IssueAsync(Issue(IssuedDocumentType.Transcript), "clerk");
        var id = issued.IssuedDocumentId!.Value;

        Assert.True((await service.ReprintAsync(id, "clerk")).Success);
        Assert.True((await service.ReprintAsync(id, "clerk")).Success);
        var stored = await db.Context.IssuedDocuments.AsNoTracking().SingleAsync(d => d.Id == id);
        Assert.Equal(2, stored.ReprintCount);
        Assert.NotNull(stored.LastReprintedDate);

        Assert.True((await service.CancelAsync(id, "boss", "reissued")).Success);
        var refused = await service.ReprintAsync(id, "clerk");
        Assert.False(refused.Success);
        Assert.Contains("cancelled", refused.Message);
    }

    [Fact]
    public async Task Return_RecordsWhoWhenAndWhy_Once()
    {
        using var db = Seed();
        var service = Service(db);
        var id = (await service.IssueAsync(Issue(IssuedDocumentType.Provisional), "clerk")).IssuedDocumentId!.Value;

        var returned = await service.ReturnAsync(id, "clerk", "original collected");
        Assert.True(returned.Success, returned.Message);

        var stored = await db.Context.IssuedDocuments.AsNoTracking().SingleAsync(d => d.Id == id);
        Assert.True(stored.IsReturned);
        Assert.NotNull(stored.ReturnedDate);
        Assert.Equal("clerk", stored.ReturnedByUsername);
        Assert.Equal("original collected", stored.ReturnRemarks);

        var again = await service.ReturnAsync(id, "clerk", null);
        Assert.False(again.Success);
        Assert.Contains("already returned", again.Message);
    }

    [Fact]
    public async Task Cancel_NeedsAReason_DeactivatesAndKeepsTheRow()
    {
        using var db = Seed();
        var audit = new TestAuditLogWriter();
        var service = Service(db, audit: audit);
        var id = (await service.IssueAsync(Issue(IssuedDocumentType.Transcript), "clerk")).IssuedDocumentId!.Value;

        var noReason = await service.CancelAsync(id, "boss", "  ");
        Assert.False(noReason.Success);
        Assert.Contains("reason", noReason.Message);

        var cancelled = await service.CancelAsync(id, "boss", "wrong student");
        Assert.True(cancelled.Success, cancelled.Message);

        var stored = await db.Context.IssuedDocuments.AsNoTracking().SingleAsync(d => d.Id == id);
        Assert.False(stored.IsActive);
        Assert.Equal("boss", stored.CancelledByUsername);
        Assert.NotNull(stored.CancelledDate);
        Assert.Contains("Cancelled: wrong student", stored.Remarks);
        Assert.Contains(audit.Entries, e => e.ActivityType == ActivityTypes.CertificateCancelled && e.Severity == AuditSeverity.Warning);

        var again = await service.CancelAsync(id, "boss", "twice");
        Assert.False(again.Success);
    }

    // ------------------------------------------------------------------
    // Print
    // ------------------------------------------------------------------

    [Fact]
    public async Task GetForPrint_RecordsTheFirstPrint_AndBuildsTheTranscriptBody()
    {
        using var db = Seed();
        var service = Service(db);
        var id = (await service.IssueAsync(Issue(IssuedDocumentType.Transcript), "clerk")).IssuedDocumentId!.Value;

        var print = await service.GetForPrintAsync(id, recordPrint: true);

        Assert.NotNull(print);
        Assert.Equal("Far Western University", print.UniversityName);
        Assert.Equal("Test College", print.OfficeName);
        Assert.Equal(1, print.IssueNumber);
        Assert.Equal(3.50m, print.Cgpa);
        Assert.Equal("First", print.Division);
        Assert.Equal("REG1", print.Student.RegistrationNumber);
        var exam = Assert.Single(print.Exams);
        Assert.Equal(ScheduleId, exam.ExamScheduleId);
        Assert.Equal("3.50", exam.Sgpa);
        Assert.Equal("Pass", exam.Result);
        var subject = Assert.Single(exam.Subjects);
        Assert.Equal("SUB1", subject.SubjectCode);
        Assert.Equal("70", subject.TheoryMarks);
        Assert.Equal("S", subject.Grade);
        Assert.Equal(3.5m, subject.GradePoint);
        Assert.Equal(3f, subject.CreditHours);

        var stored = await db.Context.IssuedDocuments.AsNoTracking().SingleAsync(d => d.Id == id);
        Assert.True(stored.IsPrinted);
        Assert.NotNull(stored.PrintedDate);

        // A second look without recording changes nothing.
        var again = await service.GetForPrintAsync(id, recordPrint: false);
        Assert.NotNull(again);
        Assert.Equal(stored.PrintedDate, (await db.Context.IssuedDocuments.AsNoTracking().SingleAsync(d => d.Id == id)).PrintedDate);
    }

    // ------------------------------------------------------------------
    // Search and scope
    // ------------------------------------------------------------------

    [Fact]
    public async Task Search_FiltersByRegistrationNumberTypeAndCancellation()
    {
        using var db = Seed();
        var service = Service(db);
        var t1 = await service.IssueAsync(Issue(IssuedDocumentType.Transcript), "clerk");
        await service.IssueAsync(Issue(IssuedDocumentType.Transcript), "clerk");
        await service.IssueAsync(Issue(IssuedDocumentType.Migration), "clerk");
        await service.CancelAsync(t1.IssuedDocumentId!.Value, "boss", "spoiled");

        var (all, total) = await service.SearchAsync(new CertificateSearchDto());
        Assert.Equal(2, total);
        Assert.All(all, r => Assert.True(r.IsActive));

        var (withCancelled, totalWithCancelled) = await service.SearchAsync(new CertificateSearchDto { IncludeCancelled = true });
        Assert.Equal(3, totalWithCancelled);
        Assert.Contains(withCancelled, r => !r.IsActive);

        var (transcripts, _) = await service.SearchAsync(new CertificateSearchDto { DocumentType = IssuedDocumentType.Transcript });
        Assert.Single(transcripts);
        Assert.All(transcripts, r => Assert.Equal(IssuedDocumentType.Transcript, r.DocumentType));

        var (byNumber, _) = await service.SearchAsync(new CertificateSearchDto { Search = "REG1" });
        Assert.Equal(2, byNumber.Count);
        Assert.All(byNumber, r => Assert.Equal("REG1", r.RegistrationNumber));

        var (none, _) = await service.SearchAsync(new CertificateSearchDto { Search = "REG9" });
        Assert.Empty(none);

        var (tomorrowOnly, _) = await service.SearchAsync(new CertificateSearchDto { From = DateTime.UtcNow.Date.AddDays(1) });
        Assert.Empty(tomorrowOnly);
    }

    [Fact]
    public async Task FindStudents_MatchesRegistrationNumberOrName()
    {
        using var db = Seed();
        var service = Service(db);

        var byNumber = await service.FindStudentsAsync("REG1");
        Assert.Single(byNumber);
        Assert.Equal(1, byNumber[0].StudentRegistrationId);

        var byName = await service.FindStudentsAsync("Student");
        Assert.Single(byName);

        Assert.Empty(await service.FindStudentsAsync("nobody"));
        Assert.Empty(await service.FindStudentsAsync("  "));
    }

    [Fact]
    public async Task CollegeAdminOfAnotherCollege_SeesNothing()
    {
        using var db = Seed();
        var otherCollege = new TestUserContext().WithUser("other", null, 2, [], [Role.CollegeAdmin]);
        var service = Service(db, otherCollege);

        Assert.Null(await service.GetStudentSummaryAsync(1));
        Assert.Empty(await service.FindStudentsAsync("REG1"));

        var refused = await service.IssueAsync(Issue(IssuedDocumentType.Transcript), "other");
        Assert.False(refused.Success);
        Assert.Contains("not in your college", refused.Message);

        // A document issued by the office is invisible to that college admin too.
        await Service(db).IssueAsync(Issue(IssuedDocumentType.Transcript), "clerk");
        var (rows, total) = await service.SearchAsync(new CertificateSearchDto());
        Assert.Equal(0, total);
        Assert.Empty(rows);
        Assert.Null(await service.GetAsync(1));
    }
}
