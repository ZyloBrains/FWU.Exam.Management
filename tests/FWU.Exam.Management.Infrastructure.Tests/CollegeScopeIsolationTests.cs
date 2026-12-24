using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Payments;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Audit C5: an admin of one college must not read or change another college's
/// payments, exam forms or admissions by guessing ids.
/// </summary>
public class CollegeScopeIsolationTests
{
    private const int OwnCollege = TestData.CollegeId;
    private const int OtherCollege = 2;
    private const int ScheduleId = 21;

    private static TestUserContext CollegeAdmin(int collegeId = OwnCollege) =>
        new TestUserContext().WithUser("admin-1", null, collegeId, [], [Role.CollegeAdmin]);

    private static TestUserContext SuperAdmin() =>
        new TestUserContext().WithUser("root-1", null, null, [], [Role.SuperAdmin]);

    private static void Seed(AppDbContext ctx)
    {
        TestData.SeedBase(ctx);
        ctx.Users.Add(TestData.User("admin-1", "admin@test.com"));
        ctx.Users.Add(TestData.User("stu-user-1", "REG1"));
        ctx.Users.Add(TestData.User("stu-user-2", "REG2"));
        ctx.Users.Add(TestData.User("stu-user-3", "REG3"));

        ctx.Faculties.Add(new Faculty { Id = 1, Name = "Management", OfficeCode = "L001", ShortName = "MG", TenantId = TestData.TenantId });
        ctx.Colleges.Add(new College
        {
            Id = OtherCollege,
            Code = "CLG2",
            Name = "Second College",
            Email = "c2@c.com",
            PrincipalName = "Principal",
            PrincipalContactNumber = "000",
            CollegeTypeId = 1,
            IsActive = true
        });
        ctx.CollegeFaculties.Add(new CollegeFaculty { TenantId = TestData.TenantId, CollegeId = OwnCollege, FacultyId = 1 });
        ctx.CollegeFaculties.Add(new CollegeFaculty { TenantId = TestData.TenantId, CollegeId = OtherCollege, FacultyId = 1 });

        ctx.ExamSchedules.Add(TestData.Schedule(ScheduleId, 1, TestData.Regular,
            DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(1)), DateTime.UtcNow.AddMonths(2)));

        var ownStudent = TestData.StudentRegistration(1, "own@test.com");
        var otherStudent = TestData.StudentRegistration(2, "other@test.com");
        otherStudent.CollegeId = OtherCollege;
        ctx.StudentRegistrations.AddRange(ownStudent, otherStudent);

        ctx.ApplicationVouchers.Add(TestData.Voucher(1, 1, ScheduleId));
        ctx.ApplicationVouchers.Add(TestData.Voucher(2, 2, ScheduleId));

        var ownForm = TestData.ExamRegistration(1, ScheduleId, 1);
        ownForm.SymbolNumber = "SYM-1";
        ownForm.VerifiedByUsername = "earlier-verifier";
        var otherForm = TestData.ExamRegistration(2, ScheduleId, 2);
        otherForm.CollegeId = OtherCollege;
        ctx.ExamRegistrations.AddRange(ownForm, otherForm);

        ctx.Set<PaymentType>().Add(new PaymentType { Id = 1, PaymentTypeName = "Khalti", IsActive = true });
        ctx.PaymentRequestLogs.AddRange(PendingLog(1, studentRegistrationId: 1), PendingLog(2, studentRegistrationId: 2));

        var ownAdmission = TestData.Admission(1, "stu-user-1");
        var otherAdmission = TestData.Admission(2, "stu-user-2");
        otherAdmission.CollegeId = OtherCollege;
        ctx.StudentAdmissions.AddRange(ownAdmission, otherAdmission);
    }

    private static PaymentRequestLog PendingLog(int id, int studentRegistrationId) => new()
    {
        Id = id,
        TenantId = TestData.TenantId,
        PaymentStatus = PaymentStatusValues.Initiated,
        PaymentProvider = PaymentProviders.Khalti,
        InvoiceNumber = $"INV-{id}",
        ForwardedTimestamp = DateTime.UtcNow,
        FullName = $"Student {id}",
        MobileNumber = "9800000000",
        Amount = 1000,
        FullRequestContent = "{}",
        PaymentTypeId = 1,
        StudentRegistrationId = studentRegistrationId,
        ExamScheduleId = ScheduleId
    };

    private static TestDb CreateDb() => new(TestTenantContext.Standard(), Seed);

    // Only the scope, audit log and context are exercised here, so the gateway, mail
    // and identity collaborators are not needed.
    private static PaymentReconciliationService Reconciliation(TestDb db, TestUserContext user) => new(
        db.Context,
        esewaService: null!,
        khaltiService: new NullKhaltiService(),
        dashboardService: new StudentDashboardService(db.Context, user, NullLogger<StudentDashboardService>.Instance, new NullKhaltiService(), new FeeResolver(db.Context)),
        notificationService: null!,
        userManager: null!,
        auditLogWriter: new TestAuditLogWriter(),
        userContext: user,
        logger: NullLogger<PaymentReconciliationService>.Instance);

    // ── Payments ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task PendingPayments_CollegeAdmin_SeesOnlyOwnCollege()
    {
        using var db = CreateDb();
        var service = Reconciliation(db, CollegeAdmin());

        var (items, total) = await service.GetPendingPaymentsAsync(null, null, null, 1, 50);
        var history = await service.GetPaymentHistoryAsync(null, null, null, null, null, 1, 50);

        Assert.Equal(1, total);
        Assert.Equal([1], items.Select(i => i.Id));
        Assert.Equal([1], history.Items.Select(i => i.Id));
        Assert.Null(await service.GetPaymentHistoryDetailAsync(2));
        Assert.NotNull(await service.GetPaymentHistoryDetailAsync(1));
    }

    [Fact]
    public async Task MarkFailed_AndConfirmPaid_RefuseAnotherCollegesPayment()
    {
        using var db = CreateDb();
        var service = Reconciliation(db, CollegeAdmin());

        var failed = await service.MarkPaymentFailedAsync(2, "not mine");
        var confirmed = await service.ConfirmPaymentManuallyAsync(2, "not mine");
        var reconciled = await service.ReconcilePaymentAsync(2);

        Assert.False(failed.Success);
        Assert.False(confirmed.Success);
        Assert.False(reconciled.Success);
        Assert.Equal("Payment log not found.", confirmed.Message);

        db.Context.ChangeTracker.Clear();
        var untouched = await db.Context.PaymentRequestLogs.SingleAsync(l => l.Id == 2);
        Assert.Null(untouched.PaymentRequestLogStatus);
        Assert.Equal(PaymentStatusValues.Initiated, untouched.PaymentStatus);
    }

    [Fact]
    public async Task MarkFailed_WorksForOwnCollege_AndForSuperAdminAnywhere()
    {
        using var db = CreateDb();

        var own = await Reconciliation(db, CollegeAdmin()).MarkPaymentFailedAsync(1, "student asked");
        var any = await Reconciliation(db, SuperAdmin()).MarkPaymentFailedAsync(2, "exam office");

        Assert.True(own.Success);
        Assert.True(any.Success);
    }

    [Fact]
    public async Task Payments_CallerWithNoAdminRole_SeesNothing()
    {
        using var db = CreateDb();
        var student = new TestUserContext().WithUser("stu-1", null, null, [], [Role.Student]);
        var service = Reconciliation(db, student);

        var (items, total) = await service.GetPendingPaymentsAsync(null, null, null, 1, 50);

        Assert.Equal(0, total);
        Assert.Empty(items);
    }

    // ── Exam registrations ────────────────────────────────────────────────────

    [Fact]
    public async Task ExamRegistration_ByIdReadsAndWrites_RefuseAnotherCollege()
    {
        using var db = CreateDb();
        var service = new ExamRegistrationService(db.Context, CollegeAdmin());

        Assert.Null(await service.GetExamRegistrationByIdAsync(2));
        Assert.False(await service.ExamRegistrationExistsAsync(2));
        Assert.False(await service.VerifyExamRegistrationAsync(2));

        var tampered = TestData.ExamRegistration(2, ScheduleId, 2);
        tampered.CollegeId = OtherCollege;
        tampered.Remarks = "changed by another college";
        Assert.False(await service.UpdateExamRegistrationAsync(tampered, canSetStatus: false));

        await service.DeleteExamRegistrationAsync(2);

        db.Context.ChangeTracker.Clear();
        var other = await db.Context.ExamRegistrations.SingleAsync(r => r.Id == 2);
        Assert.Equal(RegistrationStatus.Pending, other.Status);
        Assert.Null(other.Remarks);
        Assert.True(other.IsActive);
    }

    [Fact]
    public async Task ExamRegistration_Update_CannotSetStatusOrSgpa_AndKeepsFieldsTheFormDoesNotPost()
    {
        using var db = CreateDb();
        var service = new ExamRegistrationService(db.Context, CollegeAdmin());

        // What the edit form posts: a handful of fields, plus a forged Status and SGPA.
        var posted = new ExamRegistration
        {
            Id = 1,
            ExamScheduleId = ScheduleId,
            CollegeId = OwnCollege,
            AcademicYearId = TestData.AcademicYearId,
            ProgramsId = TestData.ProgramId,
            Remarks = "attendance corrected",
            AttendancePercentage = 82,
            IsActive = true,
            Status = RegistrationStatus.AdminVerified,
            Sgpa = "4.00"
        };

        Assert.True(await service.UpdateExamRegistrationAsync(posted, canSetStatus: false));

        db.Context.ChangeTracker.Clear();
        var saved = await db.Context.ExamRegistrations.SingleAsync(r => r.Id == 1);
        Assert.Equal("attendance corrected", saved.Remarks);
        Assert.Equal(82, saved.AttendancePercentage);
        Assert.Equal(RegistrationStatus.Pending, saved.Status);
        Assert.Null(saved.Sgpa);
        // Not on the form: must survive the edit.
        Assert.Equal(1, saved.ApplicationVoucherId);
        Assert.Equal("SYM-1", saved.SymbolNumber);
        Assert.Equal("earlier-verifier", saved.VerifiedByUsername);
        Assert.True(saved.IsAppliedByStudent);
        Assert.Equal(TestData.TenantId, saved.TenantId);
    }

    [Fact]
    public async Task ExamRegistration_Update_CannotMoveAFormToAnotherCollege()
    {
        using var db = CreateDb();
        var service = new ExamRegistrationService(db.Context, CollegeAdmin());

        var posted = TestData.ExamRegistration(1, ScheduleId, 1);
        posted.CollegeId = OtherCollege;

        Assert.False(await service.UpdateExamRegistrationAsync(posted, canSetStatus: false));

        db.Context.ChangeTracker.Clear();
        Assert.Equal(OwnCollege, (await db.Context.ExamRegistrations.SingleAsync(r => r.Id == 1)).CollegeId);
    }

    [Fact]
    public async Task ExamRegistration_ExamOffice_CanStillSetStatusAndSgpa()
    {
        using var db = CreateDb();
        var service = new ExamRegistrationService(db.Context, SuperAdmin());

        var posted = TestData.ExamRegistration(1, ScheduleId, 1);
        posted.Status = RegistrationStatus.Withheld;
        posted.Sgpa = "3.20";

        Assert.True(await service.UpdateExamRegistrationAsync(posted, canSetStatus: true));

        db.Context.ChangeTracker.Clear();
        var saved = await db.Context.ExamRegistrations.SingleAsync(r => r.Id == 1);
        Assert.Equal(RegistrationStatus.Withheld, saved.Status);
        Assert.Equal("3.20", saved.Sgpa);
    }

    [Fact]
    public async Task ExamRegistration_Create_StartsPending_AndOnlyInOwnCollege()
    {
        using var db = CreateDb();
        var service = new ExamRegistrationService(db.Context, CollegeAdmin());

        var foreign = new ExamRegistration
        {
            ExamScheduleId = ScheduleId, CollegeId = OtherCollege, AcademicYearId = TestData.AcademicYearId,
            ProgramsId = TestData.ProgramId, IsActive = true, Status = RegistrationStatus.AdminVerified
        };
        var own = new ExamRegistration
        {
            ExamScheduleId = ScheduleId, CollegeId = OwnCollege, AcademicYearId = TestData.AcademicYearId,
            ProgramsId = TestData.ProgramId, IsActive = true, Status = RegistrationStatus.AdminVerified, Sgpa = "4.00"
        };

        Assert.False((await service.CreateExamRegistrationAsync(foreign, canSetStatus: false)).Success);
        Assert.True((await service.CreateExamRegistrationAsync(own, canSetStatus: false)).Success);

        db.Context.ChangeTracker.Clear();
        var created = await db.Context.ExamRegistrations.SingleAsync(r => r.Id == own.Id);
        Assert.Equal(RegistrationStatus.Pending, created.Status);
        Assert.Null(created.Sgpa);
        Assert.Equal(2, await db.Context.ExamRegistrations.CountAsync(r => r.Id <= 2));
        Assert.Equal(3, await db.Context.ExamRegistrations.CountAsync());
    }

    // ── Student admissions ────────────────────────────────────────────────────

    private static StudentAdmissionService Admissions(TestDb db, TestUserContext user) =>
        new(db.Context, userManager: null!, user, semesterEnrollmentService: null!);

    [Fact]
    public async Task Admission_ByIdReadsAndWrites_RefuseAnotherCollege()
    {
        using var db = CreateDb();
        var service = Admissions(db, CollegeAdmin());

        Assert.Null(await service.GetAdmissionByIdAsync(2));
        Assert.False(await service.AdmissionExistsAsync(2));

        var tampered = TestData.Admission(2, "stu-user-3");
        tampered.CollegeId = OtherCollege;
        tampered.HasFeeExemption = true;
        Assert.False(await service.UpdateAdmissionAsync(tampered));

        await service.DeleteAdmissionAsync(2);

        db.Context.ChangeTracker.Clear();
        var other = await db.Context.StudentAdmissions.SingleAsync(a => a.Id == 2);
        Assert.False(other.HasFeeExemption);
        Assert.Equal("stu-user-2", other.AppUserId);
    }

    [Fact]
    public async Task Admission_Update_KeepsTheAccountLink_UnlessSuperAdmin()
    {
        using var db = CreateDb();

        var posted = TestData.Admission(1, "stu-user-3");
        posted.ContactNumber = "111";
        Assert.True(await Admissions(db, CollegeAdmin()).UpdateAdmissionAsync(posted));

        db.Context.ChangeTracker.Clear();
        var saved = await db.Context.StudentAdmissions.SingleAsync(a => a.Id == 1);
        Assert.Equal("111", saved.ContactNumber);
        Assert.Equal("stu-user-1", saved.AppUserId);

        db.Context.ChangeTracker.Clear();
        Assert.True(await Admissions(db, SuperAdmin()).UpdateAdmissionAsync(TestData.Admission(1, "stu-user-3")));

        db.Context.ChangeTracker.Clear();
        Assert.Equal("stu-user-3", (await db.Context.StudentAdmissions.SingleAsync(a => a.Id == 1)).AppUserId);
    }

    [Fact]
    public async Task Admission_Create_OnlyInOwnCollege_AndIgnoresPostedIdAndTenant()
    {
        using var db = CreateDb();
        var service = Admissions(db, CollegeAdmin());

        var foreign = TestData.Admission(0, "stu-user-3");
        foreign.CollegeId = OtherCollege;
        Assert.Null(await service.CreateAdmissionAsync(foreign));

        var own = TestData.Admission(2, "stu-user-3"); // posted id collides with an existing admission
        own.TenantId = 999;                   // posted tenant must not be used
        var newId = await service.CreateAdmissionAsync(own);

        Assert.NotNull(newId);
        Assert.NotEqual(2, newId);

        db.Context.ChangeTracker.Clear();
        var created = await db.Context.StudentAdmissions.IgnoreQueryFilters().SingleAsync(a => a.Id == newId);
        Assert.Equal(TestData.TenantId, created.TenantId);
        Assert.Equal(OwnCollege, created.CollegeId);
    }

    [Fact]
    public async Task Admissions_List_IsScopedForCollegeAdmin()
    {
        using var db = CreateDb();
        var service = Admissions(db, CollegeAdmin());

        var (items, total) = await service.GetAdmissionsAsync(1, 50, null, "AdmissionDate", "desc", collegeId: OtherCollege);
        var (ownItems, ownTotal) = await service.GetAdmissionsAsync(1, 50, null, "AdmissionDate", "desc");

        Assert.Equal(0, total);
        Assert.Empty(items);
        Assert.Equal(1, ownTotal);
        Assert.Equal([1], ownItems.Select(a => a.Id));
    }
}
