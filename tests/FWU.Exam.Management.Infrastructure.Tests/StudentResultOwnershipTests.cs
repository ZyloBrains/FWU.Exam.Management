using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Audit H9: result and re-total ids are sequential. A student may open a re-total
/// request only against their own published result, and the admin re-total pages act
/// only on the signed-in admin's own college.
/// </summary>
public class StudentResultOwnershipTests
{
    private const string OwnUser = "stu-user-1";
    private const string OtherUser = "stu-user-2";
    private const int OtherCollege = 2;
    private const int PublishedSchedule = 21;
    private const int UnpublishedSchedule = 22;

    private const int OwnPublishedResult = 1;
    private const int OtherStudentsResult = 2;
    private const int OwnUnpublishedResult = 3;

    private const int OwnCollegeRequest = 1;
    private const int OtherCollegeRequest = 2;

    private static ResultRecord Published(int id, string registrationNumber) => new()
    {
        Id = id,
        TenantId = TestData.TenantId,
        AcademicYearId = TestData.AcademicYearId,
        ProgramsId = TestData.ProgramId,
        ExamTypeId = TestData.Regular,
        CollegeId = TestData.CollegeId,
        ExamScheduleId = PublishedSchedule,
        RegistrationNumber = registrationNumber,
        SymbolNumber = $"SYM{id}",
        Year = "I",
        Part = "I",
        DateOfBirthBs = "2050-01-01",
        ResultRecordMasterId = 1,
        TotalObtainedGrade = "F",
        Gpa = "0.00",
        Result = "Fail",
        StudentName = "Test Student"
    };

    private static RetotalRequest Request(int id, int resultId, int studentRegistrationId, int examRegistrationId) => new()
    {
        Id = id,
        TenantId = TestData.TenantId,
        ExamSubjectResultId = resultId,
        StudentRegistrationId = studentRegistrationId,
        ExamRegistrationId = examRegistrationId,
        RequestedDate = DateTime.UtcNow,
        Status = RetotalStatus.Pending,
        IsActive = true
    };

    private static TestDb CreateDb() => new(TestTenantContext.Standard(), ctx =>
    {
        TestData.SeedBase(ctx);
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
        // Colleges are visible to a tenant only through its faculties.
        ctx.Faculties.Add(new Faculty { Id = 1, Name = "Management", OfficeCode = "L001", ShortName = "MG", TenantId = TestData.TenantId });
        ctx.CollegeFaculties.Add(new CollegeFaculty { TenantId = TestData.TenantId, CollegeId = TestData.CollegeId, FacultyId = 1 });
        ctx.CollegeFaculties.Add(new CollegeFaculty { TenantId = TestData.TenantId, CollegeId = OtherCollege, FacultyId = 1 });

        ctx.Users.Add(TestData.User(OwnUser, "own@test.com"));
        ctx.Users.Add(TestData.User(OtherUser, "other@test.com"));
        ctx.StudentAdmissions.AddRange(TestData.Admission(1, OwnUser), TestData.Admission(2, OtherUser));

        var own = TestData.StudentRegistration(1, "own@test.com");
        own.StudentAdmissionId = 1;
        var other = TestData.StudentRegistration(2, "other@test.com");
        other.StudentAdmissionId = 2;
        other.CollegeId = OtherCollege;
        ctx.StudentRegistrations.AddRange(own, other);

        ctx.ExamSchedules.Add(TestData.Schedule(PublishedSchedule, 1, TestData.Regular, null, null));
        ctx.ExamSchedules.Add(TestData.Schedule(UnpublishedSchedule, 1, TestData.Regular, null, null));

        ctx.ApplicationVouchers.AddRange(
            TestData.Voucher(1, 1, PublishedSchedule),
            TestData.Voucher(2, 2, PublishedSchedule),
            TestData.Voucher(3, 1, UnpublishedSchedule));

        var otherForm = TestData.ExamRegistration(2, PublishedSchedule, 2);
        otherForm.CollegeId = OtherCollege;
        ctx.ExamRegistrations.AddRange(
            TestData.ExamRegistration(1, PublishedSchedule, 1),
            otherForm,
            TestData.ExamRegistration(3, UnpublishedSchedule, 3));

        ctx.SubjectOfferings.Add(TestData.Offering(1, 1, TestData.ProgramId));
        ctx.ExamSubjectResults.AddRange(
            TestData.Result(OwnPublishedResult, 1, 1, TestData.Regular, "F", PublishedSchedule),
            TestData.Result(OtherStudentsResult, 2, 1, TestData.Regular, "F", PublishedSchedule),
            TestData.Result(OwnUnpublishedResult, 3, 1, TestData.Regular, "F", UnpublishedSchedule));

        ctx.ResultRecords.AddRange(Published(1, "REG1"), Published(2, "REG2"));

        ctx.RetotalRequests.AddRange(
            Request(OwnCollegeRequest, OwnPublishedResult, 1, 1),
            Request(OtherCollegeRequest, OtherStudentsResult, 2, 2));
    });

    private static StudentDashboardService Dashboard(TestDb db) =>
        new(db.Context, new TestUserContext(), NullLogger<StudentDashboardService>.Instance, new NullKhaltiService(), new FeeResolver(db.Context));

    private static RetotalRequestService Retotals(TestDb db, TestUserContext user)
    {
        var grades = new GradeCalculationService(db.Context);
        return new(db.Context, user, grades,
            new PublishResultsService(db.Context, grades, new TestTenantSettingsService()),
            new TestAuditLogWriter());
    }

    private static TestUserContext Student() =>
        new TestUserContext().WithUser(OwnUser, null, null, [], [Role.Student]);

    private static TestUserContext CollegeAdmin(int collegeId = TestData.CollegeId) =>
        new TestUserContext().WithUser("admin-1", null, collegeId, [], [Role.CollegeAdmin]);

    // ----- A student's own published results only -----

    [Fact]
    public async Task Student_GetsTheirOwnPublishedResult()
    {
        using var db = CreateDb();

        var result = await Dashboard(db).GetOwnPublishedSubjectResultAsync(OwnUser, OwnPublishedResult);

        Assert.NotNull(result);
        Assert.Equal(OwnPublishedResult, result.Id);
        Assert.Equal(1, result.ExamRegistrationId);
    }

    [Fact]
    public async Task Student_CannotOpenAnotherStudentsResult()
    {
        using var db = CreateDb();

        Assert.Null(await Dashboard(db).GetOwnPublishedSubjectResultAsync(OwnUser, OtherStudentsResult));
        // ...while its owner can.
        Assert.NotNull(await Dashboard(db).GetOwnPublishedSubjectResultAsync(OtherUser, OtherStudentsResult));
    }

    [Fact]
    public async Task Student_CannotOpenTheirOwnResultBeforeItIsPublished()
    {
        using var db = CreateDb();

        Assert.Null(await Dashboard(db).GetOwnPublishedSubjectResultAsync(OwnUser, OwnUnpublishedResult));
    }

    [Fact]
    public async Task Student_GetsNothingForAnUnknownResultOrAnUnknownAccount()
    {
        using var db = CreateDb();

        Assert.Null(await Dashboard(db).GetOwnPublishedSubjectResultAsync(OwnUser, 999));
        Assert.Null(await Dashboard(db).GetOwnPublishedSubjectResultAsync("nobody", OwnPublishedResult));
    }

    // ----- Admin re-total pages -----

    [Fact]
    public async Task Student_CannotReadOrCancelRetotalRequestsThroughTheAdminPages()
    {
        using var db = CreateDb();
        var service = Retotals(db, Student());

        Assert.Null(await service.GetRetotalRequestByIdAsync(OtherCollegeRequest));
        Assert.Null(await service.GetRetotalRequestByIdAsync(OwnCollegeRequest));
        Assert.False(await service.DeleteRetotalRequestAsync(OtherCollegeRequest));
        await service.RejectRetotalRequestAsync(OtherCollegeRequest, "x", "student");

        db.Context.ChangeTracker.Clear();
        var untouched = await db.Context.RetotalRequests.SingleAsync(r => r.Id == OtherCollegeRequest);
        Assert.True(untouched.IsActive);
        Assert.Equal(RetotalStatus.Pending, untouched.Status);
    }

    [Fact]
    public async Task CollegeAdmin_CannotReadOrChangeAnotherCollegesRetotalRequest()
    {
        using var db = CreateDb();
        var service = Retotals(db, CollegeAdmin());

        Assert.Null(await service.GetRetotalRequestByIdAsync(OtherCollegeRequest));
        Assert.False(await service.DeleteRetotalRequestAsync(OtherCollegeRequest));
        await service.MarkUnderReviewAsync(OtherCollegeRequest, "admin");
        await service.RejectRetotalRequestAsync(OtherCollegeRequest, "x", "admin");

        db.Context.ChangeTracker.Clear();
        var untouched = await db.Context.RetotalRequests.SingleAsync(r => r.Id == OtherCollegeRequest);
        Assert.True(untouched.IsActive);
        Assert.Equal(RetotalStatus.Pending, untouched.Status);
        Assert.Null(untouched.ReviewedByUsername);
    }

    [Fact]
    public async Task CollegeAdmin_CanReviewAndRemoveTheirOwnCollegesRetotalRequest()
    {
        using var db = CreateDb();
        var service = Retotals(db, CollegeAdmin());

        Assert.NotNull(await service.GetRetotalRequestByIdAsync(OwnCollegeRequest));
        await service.MarkUnderReviewAsync(OwnCollegeRequest, "admin");
        Assert.True(await service.DeleteRetotalRequestAsync(OwnCollegeRequest));

        db.Context.ChangeTracker.Clear();
        var changed = await db.Context.RetotalRequests.SingleAsync(r => r.Id == OwnCollegeRequest);
        Assert.False(changed.IsActive);
        Assert.Equal(RetotalStatus.UnderReview, changed.Status);
    }
}
