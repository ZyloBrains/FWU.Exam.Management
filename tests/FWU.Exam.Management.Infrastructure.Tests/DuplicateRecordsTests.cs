using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Data;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// H10: a student gets one active exam form per exam, a form one active result per
/// subject and one active admit card, an admission one enrolment per semester. The
/// create paths say "already exists" instead of adding a second row, and the Duplicate
/// Records report lists the rows that already exist twice, within the caller's scope.
/// </summary>
public class DuplicateRecordsTests
{
    private const int OwnCollege = TestData.CollegeId;
    private const int OtherCollege = 2;
    private const int ScheduleId = 21;
    private const string StudentUserId = "stu-user-1";

    private static TestUserContext CollegeAdmin(int collegeId = OwnCollege) =>
        new TestUserContext().WithUser("admin-1", null, collegeId, [], [Role.CollegeAdmin]);

    private static TestUserContext SuperAdmin() =>
        new TestUserContext().WithUser("root-1", null, null, [], [Role.SuperAdmin]);

    /// <summary>
    /// Two colleges under one faculty. Student 1 (own college) and student 2 (other
    /// college) each have one cleared exam form with a symbol number for schedule 21.
    /// </summary>
    private static void Seed(AppDbContext ctx)
    {
        TestData.SeedBase(ctx);
        ctx.Users.Add(TestData.User("admin-1", "admin@test.com"));
        var studentUser = TestData.User(StudentUserId, "stu1@test.com");
        studentUser.UserName = "REG1";
        ctx.Users.Add(studentUser);

        ctx.Faculties.Add(new Faculty { Id = 1, Name = "Management", OfficeCode = "L001", ShortName = "MG", TenantId = TestData.TenantId });
        ctx.Colleges.Add(new College
        {
            Id = OtherCollege, Code = "CLG2", Name = "Second College", Email = "c2@c.com",
            PrincipalName = "Principal", PrincipalContactNumber = "000", CollegeTypeId = 1, IsActive = true
        });
        ctx.CollegeFaculties.Add(new CollegeFaculty { TenantId = TestData.TenantId, CollegeId = OwnCollege, FacultyId = 1 });
        ctx.CollegeFaculties.Add(new CollegeFaculty { TenantId = TestData.TenantId, CollegeId = OtherCollege, FacultyId = 1 });

        ctx.ExamSchedules.Add(TestData.Schedule(ScheduleId, 1, TestData.Regular,
            DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(1)), DateTime.UtcNow.AddMonths(2)));

        var other = TestData.StudentRegistration(2, "stu2@test.com");
        other.CollegeId = OtherCollege;
        ctx.StudentRegistrations.AddRange(TestData.StudentRegistration(1, "stu1@test.com"), other);
        ctx.ApplicationVouchers.AddRange(TestData.Voucher(1, 1, ScheduleId), TestData.Voucher(2, 2, ScheduleId));

        ctx.ExamRegistrations.AddRange(Form(1, studentId: 1, college: OwnCollege), Form(2, studentId: 2, college: OtherCollege));
    }

    private static ExamRegistration Form(int id, int studentId, int college, bool active = true)
    {
        var form = TestData.ExamRegistration(id, ScheduleId, voucherId: studentId);
        form.StudentRegistrationId = studentId;
        form.CollegeId = college;
        form.Status = RegistrationStatus.CollegeVerified;
        form.SymbolNumber = $"SYM{id}";
        form.IsActive = active;
        return form;
    }

    private static AdmitCard Card(int id, int formId, bool active = true) => new()
    {
        Id = id, TenantId = TestData.TenantId, ExamRegistrationId = formId, ExamScheduleId = ScheduleId,
        StudentRegistrationId = formId <= 2 ? formId : null, AdmitCardNumber = $"AC-{id}",
        GeneratedDate = DateTime.UtcNow, IsActive = active
    };

    // ---- exam forms ---------------------------------------------------------------

    [Fact]
    public async Task CreateExamRegistration_RefusesASecondActiveFormForTheSameStudentAndExam()
    {
        using var db = new TestDb(TestTenantContext.Standard(), Seed);
        var service = new ExamRegistrationService(db.Context, CollegeAdmin());

        var (created, error) = await service.CreateExamRegistrationAsync(Form(10, studentId: 1, college: OwnCollege), canSetStatus: true);

        Assert.False(created);
        Assert.Equal(ExamRegistrationService.DuplicateFormMessage, error);
        Assert.Equal(1, await db.Context.ExamRegistrations.CountAsync(er => er.StudentRegistrationId == 1));
    }

    [Fact]
    public async Task CreateExamRegistration_AllowsAFormWhenTheEarlierOneIsInactive_OrForAnotherExam()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            Seed(ctx);
            ctx.ExamRegistrations.Local.Single(er => er.Id == 1).IsActive = false;
            ctx.ExamSchedules.Add(TestData.Schedule(22, 2, TestData.Regular,
                DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(1)), DateTime.UtcNow.AddMonths(2)));
        });
        var service = new ExamRegistrationService(db.Context, CollegeAdmin());

        var again = await service.CreateExamRegistrationAsync(Form(10, studentId: 1, college: OwnCollege), canSetStatus: true);
        var otherExam = Form(11, studentId: 1, college: OwnCollege);
        otherExam.ExamScheduleId = 22;
        var second = await service.CreateExamRegistrationAsync(otherExam, canSetStatus: true);

        Assert.True(again.Success, again.Error);
        Assert.True(second.Success, second.Error);
        // Two active forms for one student and exam would now be refused by the index.
        Assert.Equal(1, await db.Context.ExamRegistrations.CountAsync(er => er.StudentRegistrationId == 1 && er.ExamScheduleId == ScheduleId && er.IsActive));
    }

    [Fact]
    public async Task StudentCreateExamRegistration_DoesNotCreateASecondFormForTheSameExam()
    {
        using var db = new TestDb(TestTenantContext.Standard(), Seed);
        var service = new StudentDashboardService(db.Context, new TestUserContext(), NullLogger<StudentDashboardService>.Instance, new NullKhaltiService(), new FeeResolver(db.Context));

        // The student already holds form 1 for this exam; a payment confirmed again must
        // not give them another one, nor another voucher.
        await service.CreateExamRegistrationAsync(ScheduleId, StudentUserId, 1000, [101], studentRegistrationId: 1);

        db.Context.ChangeTracker.Clear();
        Assert.Equal(1, await db.Context.ExamRegistrations.CountAsync(er => er.StudentRegistrationId == 1));
        Assert.Equal(1, await db.Context.ApplicationVouchers.CountAsync(v => v.StudentRegistrationId == 1));
    }

    // ---- subject results ----------------------------------------------------------

    [Fact]
    public async Task CreateExamSubjectResult_RefusesASecondActiveRowForTheSameFormAndSubject()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            Seed(ctx);
            ctx.ExamSubjectResults.Add(TestData.Result(1, 1, 101, TestData.Regular, null, ScheduleId));
        });
        var service = new ExamSubjectResultService(db.Context, SuperAdmin());

        var duplicate = await service.CreateExamSubjectResultAsync(TestData.Result(0, 1, 101, TestData.Regular, null, ScheduleId));
        var otherSubject = await service.CreateExamSubjectResultAsync(TestData.Result(0, 1, 102, TestData.Regular, null, ScheduleId));

        Assert.False(duplicate.Success);
        Assert.Equal(ExamSubjectResultService.DuplicateResultMessage, duplicate.Error);
        Assert.True(otherSubject.Success, otherSubject.Error);
        Assert.Equal(2, await db.Context.ExamSubjectResults.CountAsync(r => r.ExamRegistrationId == 1));
    }

    // ---- admit cards --------------------------------------------------------------

    [Fact]
    public async Task AdmitCards_RefuseASecondActiveCardForTheSameForm()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            Seed(ctx);
            ctx.AdmitCards.Add(Card(1, formId: 1));
        });
        var service = new AdmitCardService(db.Context, CollegeAdmin());

        var generate = await Assert.ThrowsAsync<InvalidOperationException>(() => service.GenerateAdmitCardAsync(1));
        var create = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAdmitCardAsync(Card(0, formId: 1)));

        Assert.Equal(AdmitCardService.DuplicateCardMessage, generate.Message);
        Assert.Equal(AdmitCardService.DuplicateCardMessage, create.Message);
        Assert.Equal(1, await db.Context.AdmitCards.CountAsync(ac => ac.ExamRegistrationId == 1));
    }

    [Fact]
    public async Task AdmitCards_MayBeGeneratedAgainWhenTheEarlierCardIsInactive()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            Seed(ctx);
            ctx.AdmitCards.Add(Card(1, formId: 1, active: false));
        });
        var service = new AdmitCardService(db.Context, CollegeAdmin());

        var card = await service.GenerateAdmitCardAsync(1);

        Assert.True(card.IsActive);
        Assert.Equal(1, await db.Context.AdmitCards.CountAsync(ac => ac.ExamRegistrationId == 1 && ac.IsActive));
    }

    // ---- the report ---------------------------------------------------------------

    private static void SeedDuplicates(AppDbContext ctx)
    {
        Seed(ctx);
        // Own college: student 1 holds a second active form; form 1 has two results for
        // subject 101 and two admit cards; admission 1 is enrolled twice in semester 1.
        ctx.ExamRegistrations.Add(Form(3, studentId: 1, college: OwnCollege));
        ctx.ExamSubjectResults.AddRange(
            TestData.Result(1, 1, 101, TestData.Regular, "A", ScheduleId),
            TestData.Result(2, 1, 101, TestData.Regular, "B", ScheduleId),
            TestData.Result(3, 1, 102, TestData.Regular, "A", ScheduleId));
        ctx.AdmitCards.AddRange(Card(1, formId: 1), Card(2, formId: 1), Card(3, formId: 2));
        ctx.StudentAdmissions.Add(TestData.Admission(1, StudentUserId));
        ctx.SemesterEnrollments.AddRange(
            TestData.Enrollment(1, admissionId: 1, semesterInstanceId: 1),
            TestData.Enrollment(2, admissionId: 1, semesterInstanceId: 1),
            TestData.Enrollment(3, admissionId: 1, semesterInstanceId: 2));
        // Other college: student 2 also holds a second active form, and an inactive third
        // one that must not count.
        ctx.ExamRegistrations.Add(Form(4, studentId: 2, college: OtherCollege));
        ctx.ExamRegistrations.Add(Form(5, studentId: 2, college: OtherCollege, active: false));
    }

    [Fact]
    public async Task DuplicateRecordsReport_ListsEveryKind_ActiveRowsOnly()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedDuplicates);

        var report = await new DuplicateRecordsReportService(db.Context, SuperAdmin()).BuildAsync();

        Assert.Equal(2, report.ExamFormGroups);
        Assert.Equal([1, 3, 2, 4], report.ExamForms.Select(r => r.Id));
        Assert.Equal(["1/21", "1/21", "2/21", "2/21"], report.ExamForms.Select(r => r.GroupKey));
        Assert.Equal([1, 2], report.SubjectResults.Select(r => r.Id));
        Assert.Equal([1, 2], report.AdmitCards.Select(r => r.Id));
        Assert.Equal([1, 2], report.Enrollments.Select(r => r.Id));
        Assert.Equal(5, report.ExtraRows); // 2 forms + 1 result + 1 card + 1 enrolment beyond the first of each key

        var form = report.ExamForms.First();
        Assert.Equal("Schedule 21", form.ExamScheduleName);
        Assert.True(form.HasAdmitCard);
        Assert.Equal(3, form.ResultCount);
    }

    [Fact]
    public async Task DuplicateRecordsReport_ShowsACollegeAdminOnlyTheirOwnCollege()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedDuplicates);

        var own = await new DuplicateRecordsReportService(db.Context, CollegeAdmin(OwnCollege)).BuildAsync();
        var other = await new DuplicateRecordsReportService(db.Context, CollegeAdmin(OtherCollege)).BuildAsync();

        Assert.Equal([1, 3], own.ExamForms.Select(r => r.Id));
        Assert.Equal(2, own.SubjectResults.Count);
        Assert.Equal(2, own.AdmitCards.Count);
        Assert.Equal(2, own.Enrollments.Count);

        Assert.Equal([2, 4], other.ExamForms.Select(r => r.Id));
        Assert.Empty(other.SubjectResults);
        Assert.Empty(other.AdmitCards);
        Assert.Empty(other.Enrollments);
    }

    [Fact]
    public async Task DuplicateRecordsReport_IsEmptyForACleanDatabase()
    {
        using var db = new TestDb(TestTenantContext.Standard(), Seed);

        var report = await new DuplicateRecordsReportService(db.Context, SuperAdmin()).BuildAsync();

        Assert.True(report.IsEmpty);
        Assert.Equal(0, report.ExtraRows);
    }

    // ---- the unique index's error ---------------------------------------------------

    [Fact]
    public async Task UniqueViolation_RecognisesTheDatabasesDuplicateKeyError()
    {
        using var db = new TestDb(TestTenantContext.Standard(), Seed);
        // Registration numbers are unique across the system (C2), on SQLite as on SQL Server.
        var first = TestData.StudentRegistration(3, "a@test.com");
        first.RegistrationNumber = "REG-SAME";
        var second = TestData.StudentRegistration(4, "b@test.com");
        second.RegistrationNumber = "REG-SAME";
        db.Context.StudentRegistrations.Add(first);
        await db.Context.SaveChangesAsync();
        db.Context.StudentRegistrations.Add(second);

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.Context.SaveChangesAsync());

        Assert.True(ex.IsUniqueViolation());
        Assert.False(new DbUpdateException("other", new InvalidOperationException("no")).IsUniqueViolation());
    }
}
