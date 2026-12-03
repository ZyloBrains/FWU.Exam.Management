using FWU.Exam.Management.Application.Helpers;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Payments;
using FWU.Exam.Management.Domain.Entities.Permissions;
using FWU.Exam.Management.Infrastructure.Services;
using FWU.Exam.Management.Web.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// A new exam office (Standard tenant) can be set up by its own admin: payment gateways,
/// curriculum versions and student categories, with payment types and semester instances
/// added by the system when they are needed instead of by a seeder or a super admin.
/// See docs/audit-fixes/T1-tenant-admin-office-setup.md.
/// </summary>
public class TenantAdminSetupTests
{
    private const int ScheduleId = 21;
    private const int OtherTenantId = 2;

    // ---- Who may do what -------------------------------------------------------------

    [Fact]
    public void FacultyAdmin_MaySetUpTheirOffice_ButNotDeleteTheseRecords()
    {
        var granted = Permissions.RolePermissions[Role.FacultyAdmin];

        string[] setUp =
        [
            Permissions.ESewaView, Permissions.ESewaCreate, Permissions.ESewaEdit,
            Permissions.KhaltiView, Permissions.KhaltiCreate, Permissions.KhaltiEdit,
            Permissions.CurriculumVersionsView, Permissions.CurriculumVersionsCreate, Permissions.CurriculumVersionsEdit,
            Permissions.StudentCategoriesView, Permissions.StudentCategoriesCreate, Permissions.StudentCategoriesEdit,
        ];
        Assert.All(setUp, p => Assert.Contains(p, granted));

        // Deleting a gateway configuration would strand payments still being verified
        // against it; ConnectIPS has no payment flow behind it at all.
        string[] withheld =
        [
            Permissions.ESewaDelete, Permissions.KhaltiDelete,
            Permissions.CurriculumVersionsDelete, Permissions.StudentCategoriesDelete,
            Permissions.ConnectIPSView, Permissions.ConnectIPSCreate, Permissions.ConnectIPSEdit, Permissions.ConnectIPSDelete,
        ];
        Assert.All(withheld, p => Assert.DoesNotContain(p, granted));
    }

    [Fact]
    public void CollegeAdmin_GetsNoPaymentGatewayConfiguration()
    {
        var granted = Permissions.RolePermissions[Role.CollegeAdmin];

        Assert.DoesNotContain(granted, p => p.StartsWith("esewa.") || p.StartsWith("khalti.") || p.StartsWith("connectips."));
    }

    [Theory]
    [InlineData(Role.FacultyAdmin, false, 3, true)]   // their own Standard office
    [InlineData(Role.FacultyAdmin, true, 1, false)]   // a Central office's merchant account is not theirs
    [InlineData(Role.FacultyAdmin, false, 0, false)]  // no tenant resolved
    [InlineData(Role.SuperAdmin, true, 1, true)]
    [InlineData(Role.SuperAdmin, false, 3, true)]
    public void PaymentGatewayScreens_AreForTheAdminsOwnStandardOffice(string role, bool central, int tenantId, bool allowed)
    {
        var user = new TestUserContext();
        user.SetUser("u1", role == Role.FacultyAdmin ? 1 : null, null, [], [role]);
        var tenant = new TestTenantContext();
        tenant.SetTenant(tenantId, "X", central ? Domain.Enums.TenantType.Central : Domain.Enums.TenantType.Standard);

        Assert.Equal(allowed, PaymentGatewayAccess.CanManage(user, tenant));
    }

    // ---- Payment types added when needed ---------------------------------------------

    [Fact]
    public async Task EnsurePaymentType_AddsItOnce_AndNeverReactivatesOne()
    {
        using var db = new TestDb(TestTenantContext.Standard(), TestData.SeedBase);

        var (first, added) = await PaymentTypeProvisioning.EnsureAsync(db.Context, TestData.TenantId, PaymentProviders.Esewa, activeWhenAdded: true);
        Assert.True(added);
        Assert.Equal("eSewa", first.PaymentTypeName);
        Assert.True(first.IsActive);

        var (again, addedAgain) = await PaymentTypeProvisioning.EnsureAsync(db.Context, TestData.TenantId, PaymentProviders.Esewa, activeWhenAdded: true);
        Assert.False(addedAgain);
        Assert.Equal(first.Id, again.Id);

        // An office that switched a gateway off keeps it off.
        await db.Context.Set<PaymentType>().Where(pt => pt.Id == first.Id).ExecuteUpdateAsync(s => s.SetProperty(pt => pt.IsActive, false));
        var (switchedOff, addedThird) = await PaymentTypeProvisioning.EnsureAsync(db.Context, TestData.TenantId, PaymentProviders.Esewa, activeWhenAdded: true);
        Assert.False(addedThird);
        Assert.False(switchedOff.IsActive);
        Assert.Equal(1, await db.Context.Set<PaymentType>().CountAsync());
    }

    [Fact]
    public async Task EnsurePaymentType_RecognisesTheOfficesOwnName_AndIgnoresOtherOffices()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            TestData.SeedBase(ctx);
            ctx.Tenants.Add(new Tenant { Id = OtherTenantId, Name = "Other", OfficeCode = "OTH", ContactNumber = "0", Address = "x", Email = "o@o.com", IsActive = true });
            ctx.Set<PaymentType>().Add(new PaymentType { Id = 5, TenantId = OtherTenantId, PaymentTypeName = "Khalti", IsActive = true });
            ctx.Set<PaymentType>().Add(new PaymentType { Id = 6, TenantId = TestData.TenantId, PaymentTypeName = "ESEWA Wallet", IsActive = true });
        });

        var (esewa, esewaAdded) = await PaymentTypeProvisioning.EnsureAsync(db.Context, TestData.TenantId, PaymentProviders.Esewa, activeWhenAdded: true);
        Assert.False(esewaAdded);
        Assert.Equal(6, esewa.Id);

        // The other office's Khalti type is not this office's.
        var (khalti, khaltiAdded) = await PaymentTypeProvisioning.EnsureAsync(db.Context, TestData.TenantId, PaymentProviders.Khalti, activeWhenAdded: true);
        Assert.True(khaltiAdded);
        Assert.Equal(TestData.TenantId, khalti.TenantId);
    }

    // ---- Fee waivers in a new office -------------------------------------------------

    private static StudentDashboardService DashboardService(TestDb db) =>
        new(db.Context, new TestUserContext(), NullLogger<StudentDashboardService>.Instance, new NullKhaltiService());

    private static void SeedStudentAndSchedule(AppDbContext ctx)
    {
        TestData.SeedBase(ctx);
        ctx.StudentRegistrations.Add(TestData.StudentRegistration(1, "stu@test.com"));
        ctx.ExamSchedules.Add(TestData.Schedule(ScheduleId, 2, TestData.Regular, null, null));
    }

    [Fact]
    public async Task WaiverRecord_InAnOfficeWithNoPaymentTypes_IsWritten_UnderAnInactiveFeeWaiverType()
    {
        // It used to fall back to payment type 0 and fail on the foreign key, so a
        // fee-exempt student in a new office could not submit an exam form at all.
        using var db = new TestDb(TestTenantContext.Standard(), SeedStudentAndSchedule);
        var service = DashboardService(db);

        var firstLogId = await service.CreatePaymentRequestLogWithSubjectsAsync(ScheduleId, 1, 0m, "waiver", "INV-1", new Dictionary<int, ReExamLegs>());
        var secondLogId = await service.CreatePaymentRequestLogWithSubjectsAsync(ScheduleId, 1, 0m, "waiver", "INV-2", new Dictionary<int, ReExamLegs>());

        var waiverType = await db.Context.Set<PaymentType>().SingleAsync();
        Assert.Equal("Fee Waiver", waiverType.PaymentTypeName);
        Assert.False(waiverType.IsActive);
        Assert.Equal(TestData.TenantId, waiverType.TenantId);

        var logs = await db.Context.PaymentRequestLogs.Where(l => l.Id == firstLogId || l.Id == secondLogId).ToListAsync();
        Assert.All(logs, l => Assert.Equal(waiverType.Id, l.PaymentTypeId));
    }

    [Fact]
    public async Task WaiverRecord_IsNoLongerFiledUnderTheOfficesFirstGateway()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            SeedStudentAndSchedule(ctx);
            ctx.Set<PaymentType>().Add(new PaymentType { Id = 1, PaymentTypeName = "eSewa", IsActive = true });
        });

        var logId = await DashboardService(db).CreatePaymentRequestLogWithSubjectsAsync(ScheduleId, 1, 0m, "waiver", "INV-1", new Dictionary<int, ReExamLegs>());

        var log = await db.Context.PaymentRequestLogs.Include(l => l.PaymentType).SingleAsync(l => l.Id == logId);
        Assert.Equal("Fee Waiver", log.PaymentType!.PaymentTypeName);
    }

    [Fact]
    public async Task GatewayRecord_StillUsesTheOfficesActiveType()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            SeedStudentAndSchedule(ctx);
            ctx.Set<PaymentType>().Add(new PaymentType { Id = 1, PaymentTypeName = "eSewa", IsActive = true });
        });

        var logId = await DashboardService(db).CreatePaymentRequestLogAsync(ScheduleId, 1, 1500m, "esewa", "INV-1");

        Assert.Equal(1, (await db.Context.PaymentRequestLogs.SingleAsync(l => l.Id == logId)).PaymentTypeId);
        Assert.Equal(1, await db.Context.Set<PaymentType>().CountAsync());
    }

    // ---- Gateways offered to students ------------------------------------------------

    private static ESewaConfiguration ESewaConfig() => new()
    {
        TenantId = TestData.TenantId,
        PostUrl = "https://rc-epay.esewa.com.np/api/epay/main/v2/form",
        ProductCode = "EPAYTEST",
        SecretKey = "secret",
        SuccessUrl = "https://example.test/success",
        VerifyUrl = "https://rc-epay.esewa.com.np/api/epay/transaction/status/"
    };

    [Fact]
    public async Task OnlineGateways_AreOfferedOnlyWithAnActiveTypeAndAConfiguration()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            TestData.SeedBase(ctx);
            ctx.Set<PaymentType>().Add(new PaymentType { Id = 1, PaymentTypeName = "eSewa", IsActive = true });
            ctx.Set<PaymentType>().Add(new PaymentType { Id = 2, PaymentTypeName = "Khalti", IsActive = true });
            ctx.Set<PaymentType>().Add(new PaymentType { Id = 3, PaymentTypeName = "Fee Waiver", IsActive = true });
        });
        var service = DashboardService(db);

        // Types alone: nothing is offered (starting either payment would fail).
        Assert.Empty(await service.GetAvailableOnlineGatewaysAsync());
        Assert.False(await service.IsOnlineGatewayAvailableAsync(PaymentProviders.Esewa));

        db.Context.ESewaConfigurations.Add(ESewaConfig());
        await db.Context.SaveChangesAsync();

        var offered = await service.GetAvailableOnlineGatewaysAsync();
        Assert.Equal(new[] { 1 }, offered.Select(pt => pt.Id).ToArray());
        Assert.True(await service.IsOnlineGatewayAvailableAsync(PaymentProviders.Esewa));
        Assert.False(await service.IsOnlineGatewayAvailableAsync(PaymentProviders.Khalti));

        // Switched off by the office: no longer offered, configuration or not.
        await db.Context.Set<PaymentType>().Where(pt => pt.Id == 1).ExecuteUpdateAsync(s => s.SetProperty(pt => pt.IsActive, false));
        Assert.Empty(await service.GetAvailableOnlineGatewaysAsync());
    }

    // ---- Semester instances added when a link or dates arrive ------------------------

    private const int AgricultureFacultyId = 60;
    private const int YearWithDatesId = 2;

    // Program 1 (6 program semesters in the seed) belongs to a faculty of tenant 1, and the
    // tenant has a dated academic year created before any college was linked to that faculty.
    private static void SeedYearBeforeCollegeLink(AppDbContext ctx)
    {
        TestData.SeedBase(ctx);
        ctx.Faculties.Add(new Faculty { Id = AgricultureFacultyId, Name = "Agriculture Science", OfficeCode = "L103", TenantId = TestData.TenantId });
        ctx.Programs.Local.First(p => p.Id == TestData.ProgramId).FacultyId = AgricultureFacultyId;
        var year = TestData.AcademicYear(YearWithDatesId, "2083");
        year.StartDate = new DateTime(2026, 1, 1);
        year.EndDate = new DateTime(2026, 12, 31);
        ctx.AcademicYears.Add(year);
    }

    private static CollegeService SuperAdminCollegeService(TestDb db)
    {
        var user = new TestUserContext();
        user.SetUser("super-admin", null, null, [], [Role.SuperAdmin]);
        return new CollegeService(db.Context, user);
    }

    private static College NewCollege() => new()
    {
        Code = "SCH900",
        Name = "Agriculture Campus",
        Email = "campus@test.com",
        PrincipalName = "Principal",
        PrincipalContactNumber = "000",
        CollegeTypeId = 1,
        IsActive = true
    };

    [Fact]
    public async Task CreatingACollege_SavesItsFacultyLink_SoTheOfficeCanSeeIt()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedYearBeforeCollegeLink);

        var collegeId = await SuperAdminCollegeService(db).CreateCollegeAsync(NewCollege(), null, null, null, null, [AgricultureFacultyId]);

        db.Context.ChangeTracker.Clear();
        var link = await db.Context.CollegeFaculties.SingleAsync(cf => cf.CollegeId == collegeId);
        Assert.Equal(AgricultureFacultyId, link.FacultyId);
        Assert.Equal(TestData.TenantId, link.TenantId);
        Assert.True(await db.Context.Colleges.AnyAsync(c => c.Id == collegeId));
    }

    [Fact]
    public async Task LinkingTheFirstCollege_AddsTheSemestersOfYearsCreatedBeforeIt()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedYearBeforeCollegeLink);
        Assert.False(await db.Context.SemesterInstances.AnyAsync(si => si.AcademicYearId == YearWithDatesId));

        await SuperAdminCollegeService(db).CreateCollegeAsync(NewCollege(), null, null, null, null, [AgricultureFacultyId]);

        var instances = await db.Context.SemesterInstances
            .Where(si => si.AcademicYearId == YearWithDatesId)
            .OrderBy(si => si.StartDate)
            .ToListAsync();
        Assert.Equal(6, instances.Count);
        Assert.All(instances, si => Assert.Equal(TestData.ProgramId, si.ProgramId));
        Assert.Equal(new DateTime(2026, 1, 1), instances[0].StartDate);
        Assert.Equal(new DateTime(2026, 12, 31), instances[^1].EndDate);
    }

    [Fact]
    public async Task AddMissingSemesterInstances_NeverAddsTwice_NorTouchesExistingOnes()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            SeedYearBeforeCollegeLink(ctx);
            ctx.CollegeFaculties.Add(new CollegeFaculty { CollegeId = TestData.CollegeId, FacultyId = AgricultureFacultyId, TenantId = TestData.TenantId });
        });

        Assert.Equal(6, await SemesterInstanceGenerator.AddMissingAsync(db.Context, TestData.TenantId));
        Assert.Equal(0, await SemesterInstanceGenerator.AddMissingAsync(db.Context, TestData.TenantId));

        // The seeded year without dates (and its six existing instances) is left alone.
        Assert.Equal(6, await db.Context.SemesterInstances.CountAsync(si => si.AcademicYearId == TestData.AcademicYearId));
        Assert.Equal(6, await db.Context.SemesterInstances.CountAsync(si => si.AcademicYearId == YearWithDatesId));
    }

    [Fact]
    public async Task GivingAYearItsDatesLater_AddsItsSemesters()
    {
        const int undatedYearId = 3;
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            SeedYearBeforeCollegeLink(ctx);
            ctx.CollegeFaculties.Add(new CollegeFaculty { CollegeId = TestData.CollegeId, FacultyId = AgricultureFacultyId, TenantId = TestData.TenantId });
            ctx.AcademicYears.Add(TestData.AcademicYear(undatedYearId, "2084"));
        });
        var service = new AcademicYearService(db.Context, db.Tenant);

        db.Context.ChangeTracker.Clear();
        var posted = TestData.AcademicYear(undatedYearId, "2084");
        posted.TenantId = 0; // an edit form does not post the tenant
        posted.StartDate = new DateTime(2027, 1, 1);
        posted.EndDate = new DateTime(2027, 12, 31);
        await service.UpdateAcademicYearAsync(posted);

        Assert.Equal(6, await db.Context.SemesterInstances.CountAsync(si => si.AcademicYearId == undatedYearId));
        Assert.Equal(TestData.TenantId, (await db.Context.AcademicYears.AsNoTracking().SingleAsync(a => a.Id == undatedYearId)).TenantId);
    }

    // ---- A faculty moving to a new office takes its college links along ---------------

    [Fact]
    public async Task MovingAFaculty_MovesItsCollegeLinks_AndAddsTheNewOfficesSemesters()
    {
        const int newOfficeId = 2;
        const int newOfficeYearId = 5;
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            TestData.SeedBase(ctx);
            ctx.Tenants.Add(new Tenant { Id = newOfficeId, Name = "Agriculture Exam Office", OfficeCode = "AEO", ContactNumber = "0", Address = "x", Email = "a@a.com", IsActive = true });
            // The faculty and its college link still sit with the first office.
            ctx.Faculties.Add(new Faculty { Id = AgricultureFacultyId, Name = "Agriculture Science", OfficeCode = "L103", TenantId = TestData.TenantId });
            ctx.Programs.Local.First(p => p.Id == TestData.ProgramId).FacultyId = AgricultureFacultyId;
            ctx.CollegeFaculties.Add(new CollegeFaculty { CollegeId = TestData.CollegeId, FacultyId = AgricultureFacultyId, TenantId = TestData.TenantId });
            var year = TestData.AcademicYear(newOfficeYearId, "2083");
            year.TenantId = newOfficeId;
            year.StartDate = new DateTime(2026, 1, 1);
            year.EndDate = new DateTime(2026, 12, 31);
            ctx.AcademicYears.Add(year);
        });

        Assert.Equal(1, await FacultyOwnership.MoveCollegeLinksAsync(db.Context, AgricultureFacultyId, newOfficeId));
        Assert.Equal(0, await FacultyOwnership.MoveCollegeLinksAsync(db.Context, AgricultureFacultyId, newOfficeId));

        db.Context.ChangeTracker.Clear();
        var link = await db.Context.CollegeFaculties.IgnoreQueryFilters().SingleAsync(cf => cf.FacultyId == AgricultureFacultyId);
        Assert.Equal(newOfficeId, link.TenantId);
        Assert.Equal(6, await db.Context.SemesterInstances.IgnoreQueryFilters().CountAsync(si => si.AcademicYearId == newOfficeYearId && si.TenantId == newOfficeId));
    }
}
