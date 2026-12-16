using System.Security.Claims;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure.Data.Models;
using FWU.Exam.Management.Infrastructure.Interceptor;
using FWU.Exam.Management.Infrastructure.Services;
using FWU.Exam.Management.Web.Areas.Students.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// End-to-end checks of the transfer POST against SQLite with the real
/// TenantSaveChangesInterceptor, which is what decides whether a row may change tenant.
/// </summary>
public class StudentTransfersControllerTests
{
    private const int StudentId = 1;
    private const int AdmissionId = 1;
    private const int FacultyId = 99;          // SeedCollegeForStandardTenant: no tenant -> central (1)
    private const int OtherTenantId = 2;
    private const int OtherTenantFacultyId = 50;
    private const int OtherTenantProgramId = 3;
    private const int OtherCollegeId = 2;
    private const string Reason = "Program closed, moved to the equivalent running program.";

    [Fact]
    public async Task Post_IntoFacultyOfAnotherExamOffice_IsRefusedAndChangesNothing()
    {
        using var h = new Harness(CentralTenant(), "admin", Role.SuperAdmin);

        var result = await h.Controller.Transfer(StudentId, TestData.LevelId, OtherTenantFacultyId, TestData.CollegeId,
            OtherTenantProgramId, TestData.AcademicYearId, semesterId: 1, Reason);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(StudentTransfersController.Transfer), redirect.ActionName);
        Assert.Contains("different exam office", h.Controller.TempData["ErrorMessage"] as string);

        h.Context.ChangeTracker.Clear();
        var student = await h.Context.StudentRegistrations.IgnoreQueryFilters().SingleAsync(s => s.Id == StudentId);
        Assert.Equal(TestData.ProgramId, student.ProgramId);
        Assert.Equal(TestData.TenantId, student.TenantId);
        var enrollments = await h.Context.SemesterEnrollments.IgnoreQueryFilters().ToListAsync();
        var enrollment = Assert.Single(enrollments);
        Assert.Equal(StudentEnrollmentStatus.Active, enrollment.EnrollmentStatus);
        Assert.True((await h.Context.ExamRegistrations.IgnoreQueryFilters().SingleAsync()).IsActive);
    }

    [Fact]
    public async Task Post_ProgramChangeWithinSameExamOffice_ClosesHistoryAndEnrollsIntoTarget()
    {
        using var h = new Harness(CentralTenant(), "admin", Role.SuperAdmin);

        var result = await h.Controller.Transfer(StudentId, TestData.LevelId, FacultyId, TestData.CollegeId,
            TestData.ProgramIdOther, TestData.AcademicYearId, semesterId: 1, Reason);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(StudentTransfersController.Index), redirect.ActionName);
        Assert.NotNull(h.Controller.TempData["SuccessMessage"]);
        // The reason must not linger and prefill the next student's transfer form.
        Assert.False(h.Controller.TempData.ContainsKey("TransferReason"));

        h.Context.ChangeTracker.Clear();
        var student = await h.Context.StudentRegistrations.IgnoreQueryFilters().SingleAsync(s => s.Id == StudentId);
        Assert.Equal(TestData.ProgramIdOther, student.ProgramId);
        var admission = await h.Context.StudentAdmissions.IgnoreQueryFilters().SingleAsync(a => a.Id == AdmissionId);
        Assert.Equal(TestData.ProgramIdOther, admission.ProgramsId);

        var enrollments = await h.Context.SemesterEnrollments.IgnoreQueryFilters().OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(2, enrollments.Count);
        Assert.Equal(StudentEnrollmentStatus.Inactive, enrollments[0].EnrollmentStatus);
        Assert.NotNull(enrollments[0].DropReason);
        Assert.Equal(StudentEnrollmentStatus.Active, enrollments[1].EnrollmentStatus);
        Assert.Equal(20, enrollments[1].SemesterInstanceId);
        Assert.Equal(TestData.TenantId, enrollments[1].TenantId);

        Assert.False((await h.Context.ExamRegistrations.IgnoreQueryFilters().SingleAsync()).IsActive);
    }

    [Fact]
    public async Task Post_AcademicYearChangeOnly_DeactivatesExamRegistrationsOfClosedEnrollments()
    {
        using var h = new Harness(CentralTenant(), "admin", Role.SuperAdmin);

        var result = await h.Controller.Transfer(StudentId, TestData.LevelId, FacultyId, TestData.CollegeId,
            TestData.ProgramId, academicYearId: 2, semesterId: 1, Reason);

        Assert.Equal(nameof(StudentTransfersController.Index), Assert.IsType<RedirectToActionResult>(result).ActionName);

        h.Context.ChangeTracker.Clear();
        var closed = await h.Context.SemesterEnrollments.IgnoreQueryFilters().SingleAsync(e => e.Id == 1);
        Assert.Equal(StudentEnrollmentStatus.Inactive, closed.EnrollmentStatus);
        // Previously left active, which kept the student on the old batch's exam lists.
        Assert.False((await h.Context.ExamRegistrations.IgnoreQueryFilters().SingleAsync()).IsActive);
    }

    [Fact]
    public async Task CollegeAdmin_CannotOpenOrTransferStudentFromAnotherCollege()
    {
        var tenant = TestTenantContext.Standard();
        tenant.SetCollegeAdmin(true, OtherCollegeId, [TestData.TenantId]);
        using var h = new Harness(tenant, "college-admin", Role.CollegeAdmin, collegeId: OtherCollegeId);

        Assert.IsType<NotFoundResult>(await h.Controller.Transfer(StudentId));

        // The target (their own college) passes CanTransferToTargetAsync, so before the
        // source check this pulled another college's student into theirs.
        var result = await h.Controller.Transfer(StudentId, TestData.LevelId, FacultyId, OtherCollegeId,
            TestData.ProgramId, TestData.AcademicYearId, semesterId: 1, Reason);
        Assert.IsType<NotFoundResult>(result);

        h.Context.ChangeTracker.Clear();
        var student = await h.Context.StudentRegistrations.IgnoreQueryFilters().SingleAsync(s => s.Id == StudentId);
        Assert.Equal(TestData.CollegeId, student.CollegeId);
        Assert.Equal(StudentEnrollmentStatus.Active,
            (await h.Context.SemesterEnrollments.IgnoreQueryFilters().SingleAsync()).EnrollmentStatus);
    }

    /// <summary>The central exam office as production runs it: a real tenant row, central type.</summary>
    private static TestTenantContext CentralTenant()
    {
        var tenant = new TestTenantContext();
        tenant.SetTenant(TestData.TenantId, "OCE", TenantType.Central);
        return tenant;
    }

    private static void Seed(AppDbContext ctx)
    {
        TestData.SeedBase(ctx);
        TestData.SeedCollegeForStandardTenant(ctx);
        foreach (var program in ctx.Programs.Local)
            program.FacultyId = FacultyId;

        ctx.Tenants.Add(new Tenant
        {
            Id = OtherTenantId,
            Name = "Engineering Exam Office",
            OfficeCode = "ENG",
            ContactNumber = "000",
            Address = "Kathmandu",
            Email = "e@e.com",
            TenantType = TenantType.Standard,
            IsActive = true
        });
        ctx.Faculties.Add(new Faculty { Id = OtherTenantFacultyId, Name = "Engineering", OfficeCode = "ENG", TenantId = OtherTenantId });
        ctx.Programs.Add(new Program
        {
            Id = OtherTenantProgramId,
            LevelId = TestData.LevelId,
            FacultyId = OtherTenantFacultyId,
            ProgramCode = "BCE",
            ProgramName = "Bachelor in Civil Engineering",
            ShortName = "BCE",
            Duration = 4,
            IsActive = true
        });
        ctx.ProgramSemesters.Add(TestData.ProgramSemester(9, 1, OtherTenantProgramId));

        ctx.Colleges.Add(new College
        {
            Id = OtherCollegeId,
            Code = "CLG2",
            Name = "Other College",
            Email = "c2@c.com",
            PrincipalName = "Principal",
            PrincipalContactNumber = "000",
            CollegeTypeId = 1,
            IsActive = true
        });
        ctx.CollegeFaculties.Add(new CollegeFaculty { TenantId = TestData.TenantId, CollegeId = OtherCollegeId, FacultyId = FacultyId });

        ctx.CollegePrograms.Add(CollegeProgram(1, TestData.CollegeId, TestData.ProgramId));
        ctx.CollegePrograms.Add(CollegeProgram(2, TestData.CollegeId, TestData.ProgramIdOther));
        ctx.CollegePrograms.Add(CollegeProgram(3, TestData.CollegeId, OtherTenantProgramId));
        ctx.CollegePrograms.Add(CollegeProgram(4, OtherCollegeId, TestData.ProgramId));

        ctx.AcademicYears.Add(TestData.AcademicYear(2, "2082"));
        ctx.SemesterInstances.Add(Instance(20, TestData.TenantId, TestData.ProgramIdOther, TestData.AcademicYearId));
        ctx.SemesterInstances.Add(Instance(21, TestData.TenantId, TestData.ProgramId, academicYearId: 2));
        ctx.SemesterInstances.Add(Instance(30, OtherTenantId, OtherTenantProgramId, TestData.AcademicYearId));

        ctx.Users.Add(TestData.User("student-user", "student@test.com"));
        ctx.StudentAdmissions.Add(TestData.Admission(AdmissionId, "student-user"));
        var registration = TestData.StudentRegistration(StudentId, "student@test.com");
        registration.FacultyId = FacultyId;
        registration.StudentAdmissionId = AdmissionId;
        ctx.StudentRegistrations.Add(registration);

        ctx.SemesterEnrollments.Add(TestData.Enrollment(1, AdmissionId, semesterInstanceId: 1));
        ctx.ExamSchedules.Add(TestData.Schedule(1, semesterInstanceId: 1, TestData.Regular,
            DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-1)), admissionCardReleaseDate: null));
        ctx.ApplicationVouchers.Add(TestData.Voucher(1, StudentId, examScheduleId: 1));
        ctx.ExamRegistrations.Add(TestData.ExamRegistration(1, examScheduleId: 1, voucherId: 1, semesterEnrollmentId: 1));
    }

    private static CollegeProgram CollegeProgram(int id, int collegeId, int programId) => new()
    {
        Id = id,
        TenantId = TestData.TenantId,
        CollegeId = collegeId,
        ProgramId = programId,
        IsActive = true
    };

    private static SemesterInstance Instance(int id, int tenantId, int programId, int academicYearId) => new()
    {
        Id = id,
        TenantId = tenantId,
        SemesterId = 1,
        AcademicYearId = academicYearId,
        ProgramId = programId,
        StartDate = DateTime.UtcNow.AddMonths(-1),
        EndDate = DateTime.UtcNow.AddMonths(5)
    };

    private sealed class Harness : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly ServiceProvider _provider;
        private readonly IServiceScope _scope;

        public Harness(TestTenantContext tenant, string userId, string role, int? collegeId = null)
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();

            var userContext = new TestUserContext();
            userContext.SetUser(userId, null, collegeId, [], [role]);

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<AppDbContext>(o => o
                .UseSqlite(_connection)
                .AddInterceptors(new TenantSaveChangesInterceptor(tenant, NullLogger<TenantSaveChangesInterceptor>.Instance)));
            services.AddScoped<ITenantContext>(_ => tenant);
            services.AddScoped<IUserContext>(_ => userContext);
            services.AddIdentityCore<AppUser>().AddEntityFrameworkStores<AppDbContext>();

            _provider = services.BuildServiceProvider();
            _scope = _provider.CreateScope();

            Context = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Context.Database.EnsureCreated();
            Seed(Context);
            Context.SaveChanges();

            var userManager = _scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var operatorUser = TestData.User(userId, $"{userId}@test.com");
            operatorUser.CollegeId = collegeId;
            userManager.CreateAsync(operatorUser).GetAwaiter().GetResult();
            Context.ChangeTracker.Clear();

            Controller = new StudentTransfersController(
                new StudentRegistrationService(Context, userManager, NullLogger<StudentRegistrationService>.Instance,
                    gumpEmailService: null!, smsService: null!, userContext),
                new SemesterEnrollmentService(Context, userContext),
                userManager,
                userContext,
                Context);

            var httpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, userId), new Claim(ClaimTypes.Role, role)], "Test"))
            };
            Controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
            Controller.TempData = new TempDataDictionary(httpContext, new InMemoryTempDataProvider());
        }

        public AppDbContext Context { get; }
        public StudentTransfersController Controller { get; }

        public void Dispose()
        {
            Controller.Dispose();
            _scope.Dispose();
            _provider.Dispose();
            _connection.Dispose();
        }
    }

    private sealed class InMemoryTempDataProvider : ITempDataProvider
    {
        private IDictionary<string, object> _values = new Dictionary<string, object>();
        public IDictionary<string, object> LoadTempData(HttpContext context) => _values;
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) => _values = values;
    }
}
