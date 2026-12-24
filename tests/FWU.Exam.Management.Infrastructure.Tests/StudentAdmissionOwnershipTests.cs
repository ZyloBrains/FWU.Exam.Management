using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Audit C10: a student's admission is the one their own registration points at.
/// It is never picked by college and program, which used to hand a classmate's
/// admission, semester enrolment and fee exemption to whoever applied first.
/// </summary>
public class StudentAdmissionOwnershipTests
{
    private const string StudentUserId = "stu-user-1";
    private const int ScheduleId = 21;

    private static StudentDashboardService CreateService(TestDb db) =>
        new(db.Context, new TestUserContext(), NullLogger<StudentDashboardService>.Instance, new NullKhaltiService(), new FeeResolver(db.Context));

    // Student 1 (login REG1) has no admission of their own yet. A classmate in the same
    // college and program has an unlinked, fee-exempt admission with an active enrolment.
    private static TestDb CreateDb(Action<AppDbContext>? extra = null) => new(TestTenantContext.Standard(), ctx =>
    {
        TestData.SeedBase(ctx);

        var studentUser = TestData.User(StudentUserId, "stu1@test.com");
        studentUser.UserName = "REG1";
        ctx.Users.Add(studentUser);

        ctx.StudentRegistrations.Add(TestData.StudentRegistration(1, "stu1@test.com"));
        ctx.StudentRegistrations.Add(TestData.StudentRegistration(2, "classmate@test.com"));

        var classmateAdmission = TestData.Admission(50, userId: null!);
        classmateAdmission.AppUserId = null;
        classmateAdmission.HasFeeExemption = true;
        ctx.StudentAdmissions.Add(classmateAdmission);
        ctx.SemesterEnrollments.Add(TestData.Enrollment(500, admissionId: 50, semesterInstanceId: 1));

        ctx.ExamSchedules.Add(TestData.Schedule(ScheduleId, 1, TestData.Regular,
            DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(1)), DateTime.UtcNow.AddMonths(2)));

        extra?.Invoke(ctx);
    });

    [Fact]
    public async Task CreateExamRegistration_DoesNotAttachAClassmatesAdmission()
    {
        using var db = CreateDb();
        var service = CreateService(db);

        await service.CreateExamRegistrationAsync(ScheduleId, StudentUserId, 1000, [101], studentRegistrationId: 1);

        db.Context.ChangeTracker.Clear();
        var form = await db.Context.ExamRegistrations.SingleAsync();
        Assert.Equal(1, form.StudentRegistrationId);
        Assert.Null(form.SemesterEnrollmentId);

        var classmateAdmission = await db.Context.StudentAdmissions.SingleAsync(a => a.Id == 50);
        Assert.Null(classmateAdmission.AppUserId);
    }

    [Fact]
    public async Task CreateExamRegistration_UsesTheAdmissionTheStudentsRegistrationPointsAt()
    {
        using var db = CreateDb(ctx =>
        {
            var ownAdmission = TestData.Admission(60, userId: null!);
            ownAdmission.AppUserId = null;
            ctx.StudentAdmissions.Add(ownAdmission);
            ctx.SemesterEnrollments.Add(TestData.Enrollment(600, admissionId: 60, semesterInstanceId: 1));
            ctx.StudentRegistrations.Local.Single(r => r.Id == 1).StudentAdmissionId = 60;
        });
        var service = CreateService(db);

        await service.CreateExamRegistrationAsync(ScheduleId, StudentUserId, 1000, [101], studentRegistrationId: 1);

        db.Context.ChangeTracker.Clear();
        var form = await db.Context.ExamRegistrations.SingleAsync();
        Assert.Equal(1, form.StudentRegistrationId);
        Assert.Equal(600, form.SemesterEnrollmentId);

        Assert.Equal(StudentUserId, (await db.Context.StudentAdmissions.SingleAsync(a => a.Id == 60)).AppUserId);
        Assert.Null((await db.Context.StudentAdmissions.SingleAsync(a => a.Id == 50)).AppUserId);
    }

    [Fact]
    public async Task FeeExemption_IsNotInheritedFromAClassmatesAdmission()
    {
        using var db = CreateDb();
        var service = CreateService(db);

        Assert.False(await service.IsStudentFeeExemptAsync(StudentUserId));
        Assert.Null(await service.GetCurrentSemesterIdForStudentAsync(StudentUserId));
    }

    [Fact]
    public async Task FeeExemption_ComesFromTheStudentsOwnAdmission()
    {
        using var db = CreateDb(ctx =>
        {
            var ownAdmission = TestData.Admission(60, userId: null!);
            ownAdmission.AppUserId = null;
            ownAdmission.HasFeeExemption = true;
            ctx.StudentAdmissions.Add(ownAdmission);
            ctx.StudentRegistrations.Local.Single(r => r.Id == 1).StudentAdmissionId = 60;
        });
        var service = CreateService(db);

        Assert.True(await service.IsStudentFeeExemptAsync(StudentUserId));
    }
}
