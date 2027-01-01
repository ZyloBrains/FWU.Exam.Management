using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

public class SemesterEnrollmentServiceTests
{
    private const string UserId = "user-1";
    private const string Email = "stu@test.com";

    private static SemesterEnrollmentService CreateService(TestDb db) =>
        new(db.Context, new TestUserContext());

    private static SemesterEnrollmentService CreateService(TestDb db, IUserContext userContext) =>
        new(db.Context, userContext);

    private static void SeedPromotionBase(AppDbContext ctx)
    {
        ctx.Users.Add(TestData.User(UserId, Email));
    }

    private static DateOnly Past => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-10));
    private static DateOnly Future => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10));
    private static DateTime PastDateTime => DateTime.UtcNow.AddDays(-5);
    private static DateTime FutureDateTime => DateTime.UtcNow.AddDays(5);

    [Fact]
    public async Task PromoteCompletedSemestersAsync_CreatesNextSemesterEnrollment_WhenExamEndedAndAdmitCardReleased()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(1, 1, 1));
            ctx.ExamSchedules.Add(TestData.Schedule(21, 1, TestData.Regular, Past, PastDateTime));
            ctx.StudentRegistrations.Add(TestData.StudentRegistration(1, Email));
            ctx.ApplicationVouchers.Add(TestData.Voucher(1, 1, 21));
            ctx.ExamRegistrations.Add(TestData.ExamRegistration(1, 21, 1, TestData.ProgramId, semesterEnrollmentId: 1));
        });
        var service = CreateService(db);

        var created = await service.PromoteCompletedSemestersAsync();

        Assert.Equal(1, created);
        var next = db.Context.SemesterEnrollments!.Single(se => se.SemesterInstanceId == 2);
        Assert.Equal(StudentEnrollmentStatus.Active, next.EnrollmentStatus);
        Assert.Equal(TestData.TenantId, next.TenantId);
    }

    // In real data a semester instance id is not its semester's id. The job once looked
    // schedules up by semester id, so a student was never promoted (H11).
    [Fact]
    public async Task PromoteCompletedSemestersAsync_FindsTheSchedule_WhenInstanceIdDiffersFromSemesterId()
    {
        const int secondYear = 9;
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            var year = ctx.AcademicYears.Local.First(ay => ay.Id == TestData.AcademicYearId);
            ctx.AcademicYears.Add(new Domain.Entities.AcademicYear
            {
                Id = secondYear, TenantId = year.TenantId, AcademicYearCode = "T-2", AcademicYearName = "T-2",
                AcademicYearNameNepali = "T-2", IsActive = true
            });
            // Semester 1 and 2 of a second academic year: instances 51 and 52.
            ctx.SemesterInstances.Add(new SemesterInstance { Id = 51, TenantId = TestData.TenantId, SemesterId = 1, AcademicYearId = secondYear, ProgramId = TestData.ProgramId });
            ctx.SemesterInstances.Add(new SemesterInstance { Id = 52, TenantId = TestData.TenantId, SemesterId = 2, AcademicYearId = secondYear, ProgramId = TestData.ProgramId });
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(1, 1, 51));
            ctx.ExamSchedules.Add(TestData.Schedule(21, 51, TestData.Regular, Past, PastDateTime));
            ctx.StudentRegistrations.Add(TestData.StudentRegistration(1, Email));
            ctx.ApplicationVouchers.Add(TestData.Voucher(1, 1, 21));
            ctx.ExamRegistrations.Add(TestData.ExamRegistration(1, 21, 1, TestData.ProgramId, semesterEnrollmentId: 1));
        });

        var created = await CreateService(db).PromoteCompletedSemestersAsync();

        Assert.Equal(1, created);
        Assert.Single(db.Context.SemesterEnrollments!.Where(se => se.StudentAdmissionId == 1 && se.SemesterInstanceId == 52));
    }

    [Fact]
    public async Task PromoteCompletedSemestersAsync_DoesNotPromote_WhenExamNotEndedYet()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(1, 1, 1));
            ctx.ExamSchedules.Add(TestData.Schedule(21, 1, TestData.Regular, Future, PastDateTime));
        });
        var service = CreateService(db);

        var created = await service.PromoteCompletedSemestersAsync();

        Assert.Equal(0, created);
    }

    [Fact]
    public async Task PromoteCompletedSemestersAsync_DoesNotPromote_WhenAdmitCardNotReleasedYet()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(1, 1, 1));
            ctx.ExamSchedules.Add(TestData.Schedule(21, 1, TestData.Regular, Past, FutureDateTime));
        });
        var service = CreateService(db);

        var created = await service.PromoteCompletedSemestersAsync();

        Assert.Equal(0, created);
    }

    [Fact]
    public async Task PromoteCompletedSemestersAsync_DoesNotPromote_WhenExtendedDateIsInFuture()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(1, 1, 1));
            var schedule = TestData.Schedule(21, 1, TestData.Regular, Past, PastDateTime);
            schedule.ExtendedDate = FutureDateTime;
            ctx.ExamSchedules.Add(schedule);
        });
        var service = CreateService(db);

        var created = await service.PromoteCompletedSemestersAsync();

        Assert.Equal(0, created);
    }

    [Fact]
    public async Task PromoteCompletedSemestersAsync_IsIdempotent_SecondRunCreatesNothing()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(1, 1, 1));
            ctx.ExamSchedules.Add(TestData.Schedule(21, 1, TestData.Regular, Past, PastDateTime));
            ctx.StudentRegistrations.Add(TestData.StudentRegistration(1, Email));
            ctx.ApplicationVouchers.Add(TestData.Voucher(1, 1, 21));
            ctx.ExamRegistrations.Add(TestData.ExamRegistration(1, 21, 1, TestData.ProgramId, semesterEnrollmentId: 1));
        });
        var service = CreateService(db);

        var first = await service.PromoteCompletedSemestersAsync();
        var second = await service.PromoteCompletedSemestersAsync();

        Assert.Equal(1, first);
        Assert.Equal(0, second);
        Assert.Single(db.Context.SemesterEnrollments!.Where(se => se.SemesterInstanceId == 2));
    }

    [Fact]
    public async Task PromoteCompletedSemestersAsync_SkipsStudentsWithoutNextSemesterInProgram()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId, TestData.ProgramIdOther));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(1, 1, 2));
            ctx.ExamSchedules.Add(TestData.Schedule(21, 2, TestData.Regular, Past, PastDateTime, TestData.ProgramIdOther));
            ctx.StudentRegistrations.Add(TestData.StudentRegistration(1, Email, TestData.ProgramIdOther));
            ctx.ApplicationVouchers.Add(TestData.Voucher(1, 1, 21));
            ctx.ExamRegistrations.Add(TestData.ExamRegistration(1, 21, 1, TestData.ProgramIdOther, semesterEnrollmentId: 1));
        });
        var service = CreateService(db);

        var created = await service.PromoteCompletedSemestersAsync();

        Assert.Equal(0, created);
    }

    [Fact]
    public async Task PromoteCompletedSemestersAsync_DoesNotPromote_WhenAlreadyEnrolledInNextSemester()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(1, 1, 1));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(2, 1, 2));
            ctx.ExamSchedules.Add(TestData.Schedule(21, 1, TestData.Regular, Past, PastDateTime));
            ctx.StudentRegistrations.Add(TestData.StudentRegistration(1, Email));
            ctx.ApplicationVouchers.Add(TestData.Voucher(1, 1, 21));
            ctx.ExamRegistrations.Add(TestData.ExamRegistration(1, 21, 1, TestData.ProgramId, semesterEnrollmentId: 1));
        });
        var service = CreateService(db);

        var created = await service.PromoteCompletedSemestersAsync();

        Assert.Equal(0, created);
    }

    [Fact]
    public async Task BulkCreateEnrollmentsAsync_CreatesEnrollments_ForSelectedAdmissions()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.StudentAdmissions.Add(TestData.Admission(2, UserId));
            ctx.StudentAdmissions.Add(TestData.Admission(3, UserId));
        });
        var service = CreateService(db);

        var (created, skipped) = await service.BulkCreateEnrollmentsAsync([1, 2, 3], 2);

        Assert.Equal(3, created);
        Assert.Equal(0, skipped);
        var enrollments = db.Context.SemesterEnrollments!.Where(se => se.SemesterInstanceId == 2).ToList();
        Assert.Equal(3, enrollments.Count);
        Assert.All(enrollments, se =>
        {
            Assert.Equal(StudentEnrollmentStatus.Active, se.EnrollmentStatus);
            Assert.Equal(EnrollmentType.FullTime, se.EnrollmentType);
            Assert.Equal(PaymentStatus.Pending, se.PaymentStatus);
            Assert.Equal(ResultStatus.Incomplete, se.ResultStatus);
            Assert.Equal(TestData.TenantId, se.TenantId);
        });
    }

    [Fact]
    public async Task BulkCreateEnrollmentsAsync_RespectsProvidedEnrollmentType()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.StudentAdmissions.Add(TestData.Admission(2, UserId));
        });
        var service = CreateService(db);

        var (created, skipped) = await service.BulkCreateEnrollmentsAsync([1, 2], 2, EnrollmentType.PartTime);

        Assert.Equal(2, created);
        Assert.Equal(0, skipped);
        Assert.All(db.Context.SemesterEnrollments!.Where(se => se.SemesterInstanceId == 2), se =>
            Assert.Equal(EnrollmentType.PartTime, se.EnrollmentType));
    }

    // Readiness audit (DATA-1): the rule "one enrolment per student per semester" is a
    // unique index in the database (H10). When a second request enrols a student between
    // this request's check and its save, the database refuses the whole batch. The students
    // who are still missing must be enrolled anyway, and nobody may end up enrolled twice.
    [Fact]
    public async Task BulkCreateEnrollmentsAsync_EnrolsTheRest_WhenAnotherRequestEnrolledAStudentFirst()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.StudentAdmissions.Add(TestData.Admission(2, UserId));
            ctx.StudentAdmissions.Add(TestData.Admission(3, UserId));
        }, new CompetingEnrollment(admissionId: 2, semesterInstanceId: 2));
        db.Context.Database.ExecuteSqlRaw(
            "CREATE UNIQUE INDEX UX_Test_SemesterEnrollments ON SemesterEnrollments (StudentAdmissionId, SemesterInstanceId)");
        var service = CreateService(db);

        var (created, skipped) = await service.BulkCreateEnrollmentsAsync([1, 2, 3], 2);

        Assert.Equal(2, created);
        Assert.Equal(1, skipped);
        var enrolled = db.Context.SemesterEnrollments!.AsNoTracking()
            .Where(se => se.SemesterInstanceId == 2).Select(se => se.StudentAdmissionId).ToList();
        Assert.Equal([1, 2, 3], enrolled.OrderBy(id => id));
    }

    // Stands in for the second request: just before the first save of new enrolments
    // reaches the database, it enrols one of the same students on the same connection.
    private sealed class CompetingEnrollment(int admissionId, int semesterInstanceId) : SaveChangesInterceptor
    {
        private bool _done;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var context = eventData.Context!;
            if (!_done && context.ChangeTracker.Entries<SemesterEnrollment>().Any(entry => entry.State == EntityState.Added))
            {
                _done = true;
                var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(context.Database.GetDbConnection()).Options;
                using var other = new AppDbContext(options, NullLogger<AppDbContext>.Instance, TestTenantContext.Central());
                other.SemesterEnrollments.Add(TestData.Enrollment(900, admissionId, semesterInstanceId));
                other.SaveChanges();
            }
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task BulkCreateEnrollmentsAsync_SkipsAlreadyEnrolledStudents()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.StudentAdmissions.Add(TestData.Admission(2, UserId));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(1, 1, 2));
        });
        var service = CreateService(db);

        var (created, skipped) = await service.BulkCreateEnrollmentsAsync([1, 2], 2);

        Assert.Equal(1, created);
        Assert.Equal(1, skipped);
        Assert.Equal(2, db.Context.SemesterEnrollments!.Count(se => se.SemesterInstanceId == 2));
    }

    [Fact]
    public async Task BulkCreateEnrollmentsAsync_RespectsCollegeAdminScope()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.Colleges.Add(new College
            {
                Id = 2,
                Code = "CLG2",
                Name = "Other College",
                Email = "c2@c.com",
                CollegeTypeId = 1,
                IsActive = true
            });
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.StudentAdmissions.Add(new StudentAdmission
            {
                Id = 2,
                TenantId = TestData.TenantId,
                ProgramsId = TestData.ProgramId,
                CollegeId = 2,
                AcademicYearId = TestData.AcademicYearId,
                AdmissionDate = DateTime.UtcNow,
                IsActive = true,
                CollegeRollNumber = "ROLL2",
                AppUserId = UserId
            });
        });

        var uc = new TestUserContext();
        uc.SetUser(UserId, null, TestData.CollegeId, [], [Role.CollegeAdmin]);
        var service = CreateService(db, uc);

        var (created, skipped) = await service.BulkCreateEnrollmentsAsync([1, 2], 2);

        Assert.Equal(1, created);
        Assert.Equal(1, skipped);
        var enrollment = Assert.Single(db.Context.SemesterEnrollments!);
        Assert.Equal(1, enrollment.StudentAdmissionId);
    }

    [Fact]
    public async Task BulkCreateAllEnrollmentsAsync_EnrollsAllMatchingAndSkipsAlreadyEnrolled()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.StudentAdmissions.Add(TestData.Admission(2, UserId));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(1, 1, 2));
        });
        var service = CreateService(db);

        var (created, skipped) = await service.BulkCreateAllEnrollmentsAsync(null, null, null, null, 2);

        Assert.Equal(1, created);
        Assert.Equal(1, skipped);
        Assert.Equal(2, db.Context.SemesterEnrollments!.Count());
        Assert.Contains(db.Context.SemesterEnrollments!, se => se.StudentAdmissionId == 2 && se.SemesterInstanceId == 2);
    }

    [Fact]
    public async Task BulkCreateAllEnrollmentsAsync_RespectsCollegeAdminScope()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.Colleges.Add(new College
            {
                Id = 2,
                Code = "CLG2",
                Name = "Other College",
                Email = "c2@c.com",
                CollegeTypeId = 1,
                IsActive = true
            });
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.StudentAdmissions.Add(new StudentAdmission
            {
                Id = 2,
                TenantId = TestData.TenantId,
                ProgramsId = TestData.ProgramId,
                CollegeId = 2,
                AcademicYearId = TestData.AcademicYearId,
                AdmissionDate = DateTime.UtcNow,
                IsActive = true,
                CollegeRollNumber = "ROLL2",
                AppUserId = UserId
            });
        });

        var uc = new TestUserContext();
        uc.SetUser(UserId, null, TestData.CollegeId, [], [Role.CollegeAdmin]);
        var service = CreateService(db, uc);

        var (created, skipped) = await service.BulkCreateAllEnrollmentsAsync(null, null, null, null, 2);

        Assert.Equal(1, created);
        Assert.Equal(0, skipped);
        var enrollment = Assert.Single(db.Context.SemesterEnrollments!);
        Assert.Equal(1, enrollment.StudentAdmissionId);
    }

    [Fact]
    public async Task GetEnrollmentCandidatesAsync_ReturnsStudentsWithEnrollmentFlag()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.StudentAdmissions.Add(TestData.Admission(2, UserId));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(1, 1, 2));
        });
        var service = CreateService(db);

        var (candidates, totalCount) = await service.GetEnrollmentCandidatesAsync(null, null, null, null, 2);

        Assert.Equal(2, totalCount);
        Assert.Equal(2, candidates.Count);
        Assert.True(candidates.Single(c => c.AdmissionId == 1).IsEnrolled);
        Assert.False(candidates.Single(c => c.AdmissionId == 2).IsEnrolled);

        var named = candidates.Single(c => c.AdmissionId == 1);
        Assert.Equal("Test Student", named.StudentName);
        Assert.Equal("2081", named.AcademicYearName);
        Assert.Equal("ROLL1", named.CollegeRollNumber);
    }

    [Fact]
    public async Task PromoteCompletedSemestersAsync_DoesNotPromote_WhenNoExamFormSubmitted()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(1, 1, 1));
            ctx.ExamSchedules.Add(TestData.Schedule(21, 1, TestData.Regular, Past, PastDateTime));
        });

        var service = CreateService(db);

        var created = await service.PromoteCompletedSemestersAsync();

        Assert.Equal(0, created);
    }

    [Fact]
    public async Task PromoteCompletedSemestersAsync_DoesNotPromote_WhenExamFormRejected()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(1, 1, 1));
            ctx.ExamSchedules.Add(TestData.Schedule(21, 1, TestData.Regular, Past, PastDateTime));
            ctx.StudentRegistrations.Add(TestData.StudentRegistration(1, Email));
            ctx.ApplicationVouchers.Add(TestData.Voucher(1, 1, 21));
            var reg = TestData.ExamRegistration(1, 21, 1, TestData.ProgramId, semesterEnrollmentId: 1);
            reg.Status = RegistrationStatus.Rejected;
            ctx.ExamRegistrations.Add(reg);
        });

        var service = CreateService(db);

        var created = await service.PromoteCompletedSemestersAsync();

        Assert.Equal(0, created);
    }

    [Fact]
    public async Task EnrollInFirstSemesterAsync_CreatesFirstSemesterEnrollment()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
        });
        var service = CreateService(db);

        var created = await service.EnrollInFirstSemesterAsync(1);

        Assert.True(created);
        var enrollment = Assert.Single(db.Context.SemesterEnrollments!);
        Assert.Equal(1, enrollment.StudentAdmissionId);
        Assert.Equal(1, enrollment.SemesterInstanceId);
        Assert.Equal(StudentEnrollmentStatus.Active, enrollment.EnrollmentStatus);
    }

    [Fact]
    public async Task EnrollInFirstSemesterAsync_IsIdempotent()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx =>
        {
            TestData.SeedBase(ctx);
            SeedPromotionBase(ctx);
            ctx.StudentAdmissions.Add(TestData.Admission(1, UserId));
            ctx.SemesterEnrollments.Add(TestData.Enrollment(1, 1, 1));
        });
        var service = CreateService(db);

        var created = await service.EnrollInFirstSemesterAsync(1);

        Assert.False(created);
        var enrollment = Assert.Single(db.Context.SemesterEnrollments!);
        Assert.Equal(1, enrollment.SemesterInstanceId);
    }

    [Fact]
    public async Task EnrollInFirstSemesterAsync_ReturnsFalse_WhenAdmissionNotFound()
    {
        using var db = new TestDb(TestTenantContext.Central(), ctx => TestData.SeedBase(ctx));
        var service = CreateService(db);

        var created = await service.EnrollInFirstSemesterAsync(999);

        Assert.False(created);
        Assert.Empty(db.Context.SemesterEnrollments!);
    }

    private static void SeedProgramSemesters(AppDbContext ctx)
    {
        ctx.ProgramSemesters.Add(new ProgramSemester { Id = 1, ProgramId = TestData.ProgramId, SemesterId = 1, IsActive = true });
        ctx.ProgramSemesters.Add(new ProgramSemester { Id = 2, ProgramId = TestData.ProgramId, SemesterId = 2, IsActive = true });
    }
}
