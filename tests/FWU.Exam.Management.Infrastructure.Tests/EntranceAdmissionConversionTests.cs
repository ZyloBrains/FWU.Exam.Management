using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Turning an approved entrance application into a student admission must create that
/// applicant's own admission. It must never attach the applicant to a classmate, to
/// whoever shares their email, or to a student record that has no email at all, and an
/// admin may only review and convert applications made to their own college.
/// </summary>
public class EntranceAdmissionConversionTests
{
    private const int OwnCollege = TestData.CollegeId;
    private const int OtherCollege = 2;
    private const int ApplicationId = 100;
    private const int OtherCollegeApplicationId = 101;

    private const string ApplicantEmail = "asha@example.com";
    private const string ApplicantBirthDate = "2062-01-01";

    private static TestUserContext SuperAdmin() =>
        new TestUserContext().WithUser("root-1", null, null, [], [Role.SuperAdmin]);

    private static TestUserContext CollegeAdmin(int collegeId) =>
        new TestUserContext().WithUser("admin-1", null, collegeId, [], [Role.CollegeAdmin]);

    private static EntranceExamApplication Application(int id, int collegeId = OwnCollege, string? email = ApplicantEmail,
        ApplicationStatus status = ApplicationStatus.Approved) => new()
    {
        Id = id,
        TenantId = TestData.TenantId,
        AcademicYearId = TestData.AcademicYearId,
        CollegeId = collegeId,
        ProgramId = TestData.ProgramId,
        GenderId = 1,
        FirstName = "Asha",
        LastName = "Thapa",
        DateOfBirthBS = ApplicantBirthDate,
        Email = email,
        ContactNumber = "9812345678",
        PaymentVerified = true,
        Status = status
    };

    // A student who is already admitted and has a sign-in account.
    private static void AddAdmittedStudent(AppDbContext ctx, int id, string firstName, string? email, string birthDate,
        string? accountId, int collegeId = OwnCollege)
    {
        if (accountId != null)
        {
            var account = TestData.User(accountId, email ?? $"REG{id}");
            account.NormalizedEmail = email?.ToUpperInvariant();
            ctx.Users.Add(account);
        }

        var admission = TestData.Admission(id, accountId!);
        admission.FirstName = firstName;
        admission.DateOfBirthBS = birthDate;
        admission.Email = email;
        admission.CollegeId = collegeId;
        ctx.StudentAdmissions.Add(admission);

        var registration = TestData.StudentRegistration(id, email!);
        registration.FirstName = firstName;
        registration.DateOfBirthBS = birthDate;
        registration.CollegeId = collegeId;
        registration.StudentAdmissionId = id;
        ctx.StudentRegistrations.Add(registration);
    }

    private static void GiveRole(AppDbContext ctx, string accountId, string role)
    {
        if (!ctx.Roles.Local.Any(r => r.Name == role))
            ctx.Roles.Add(new IdentityRole { Id = "role-" + role, Name = role, NormalizedName = role.ToUpperInvariant() });
        ctx.UserRoles.Add(new IdentityUserRole<string> { UserId = accountId, RoleId = "role-" + role });
    }

    private static TestDb CreateDb(Action<AppDbContext>? extra = null, EntranceExamApplication? application = null) =>
        new(TestTenantContext.Standard(), ctx =>
        {
            TestData.SeedBase(ctx);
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

            ctx.EntranceExamApplications.Add(application ?? Application(ApplicationId));
            ctx.EntranceExamApplications.Add(Application(OtherCollegeApplicationId, OtherCollege, "other@example.com"));
            extra?.Invoke(ctx);
        });

    private static EntranceExamApplicationService CreateService(TestDb db, TestUserContext? user = null) =>
        new(db.Context, user ?? SuperAdmin(), emailService: null!, smsService: null!, new FeeResolver(db.Context));

    private static async Task<(StudentAdmission Admission, StudentRegistration Registration)> LoadAsync(TestDb db, int admissionId)
    {
        db.Context.ChangeTracker.Clear();
        var admission = await db.Context.StudentAdmissions.SingleAsync(a => a.Id == admissionId);
        var registration = await db.Context.StudentRegistrations.SingleAsync(r => r.StudentAdmissionId == admissionId);
        return (admission, registration);
    }

    // ----- Creating the admission -----

    [Fact]
    public async Task Convert_CreatesTheApplicantsAdmissionAndStudentRecord()
    {
        using var db = CreateDb();

        var admissionId = await CreateService(db).ConvertToAdmissionAsync(ApplicationId);

        var (admission, registration) = await LoadAsync(db, admissionId);
        Assert.Equal("Asha", admission.FirstName);
        Assert.Equal(OwnCollege, admission.CollegeId);
        Assert.Equal(TestData.ProgramId, admission.ProgramsId);
        Assert.Equal(TestData.AcademicYearId, admission.AcademicYearId);
        Assert.Equal(TestData.TenantId, admission.TenantId);
        Assert.Null(admission.AppUserId);

        Assert.Equal("Asha", registration.FirstName);
        Assert.Equal(ApplicantEmail, registration.Email);
        Assert.Equal(ApplicationId.ToString(), registration.EntranceRollNumber);
        Assert.Equal(TestData.LevelId, registration.LevelId);
        Assert.Equal(TestData.TenantId, registration.TenantId);
    }

    [Fact]
    public async Task Convert_Twice_ReturnsTheSameAdmissionAndAddsNothing()
    {
        using var db = CreateDb();
        var service = CreateService(db);

        var first = await service.ConvertToAdmissionAsync(ApplicationId);
        db.Context.ChangeTracker.Clear();
        var second = await service.ConvertToAdmissionAsync(ApplicationId);

        Assert.Equal(first, second);
        Assert.Equal(1, await db.Context.StudentAdmissions.CountAsync());
        Assert.Equal(1, await db.Context.StudentRegistrations.CountAsync());
    }

    [Fact]
    public async Task Convert_AnApplicationThatIsNotApproved_IsRefused()
    {
        using var db = CreateDb(application: Application(ApplicationId, status: ApplicationStatus.UnderReview));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(db).ConvertToAdmissionAsync(ApplicationId));

        Assert.Contains("approved", error.Message);
        Assert.Equal(0, await db.Context.StudentAdmissions.CountAsync());
        Assert.Equal(0, await db.Context.StudentRegistrations.CountAsync());
    }

    // ----- Never somebody else's record -----

    [Fact]
    public async Task Convert_DoesNotAttachTheApplicantToAClassmateWhoHasAnAccount()
    {
        // Same college and program, different person. This used to be returned as the
        // applicant's admission.
        using var db = CreateDb(ctx => AddAdmittedStudent(ctx, 1, "Bikram", "bikram@example.com", "2061-05-05", "stu-user-1"));

        var admissionId = await CreateService(db).ConvertToAdmissionAsync(ApplicationId);

        Assert.NotEqual(1, admissionId);
        var (admission, registration) = await LoadAsync(db, admissionId);
        Assert.Equal("Asha", admission.FirstName);
        Assert.Null(admission.AppUserId);
        Assert.Equal("Asha", registration.FirstName);

        var classmate = await db.Context.StudentRegistrations.SingleAsync(r => r.Id == 1);
        Assert.Equal(1, classmate.StudentAdmissionId);
        Assert.Equal("Bikram", classmate.FirstName);
    }

    [Fact]
    public async Task Convert_WithNoEmail_DoesNotTakeOverAStudentRecordThatHasNoEmail()
    {
        using var db = CreateDb(
            ctx => AddAdmittedStudent(ctx, 1, "Bikram", email: null, "2061-05-05", accountId: null),
            Application(ApplicationId, email: null));

        var admissionId = await CreateService(db).ConvertToAdmissionAsync(ApplicationId);

        Assert.NotEqual(1, admissionId);
        var (admission, registration) = await LoadAsync(db, admissionId);
        Assert.Equal("Asha", registration.FirstName);
        Assert.Null(admission.AppUserId);
        Assert.Equal(1, (await db.Context.StudentRegistrations.SingleAsync(r => r.Id == 1)).StudentAdmissionId);
        Assert.Equal(2, await db.Context.StudentRegistrations.CountAsync());
    }

    [Fact]
    public async Task Convert_WithAnEmailAnotherStudentUses_StopsAndLeavesThatStudentAlone()
    {
        // A brother or sister registered with the family email, and has an account.
        // This used to hand the applicant that student's record.
        using var db = CreateDb(ctx =>
        {
            AddAdmittedStudent(ctx, 1, "Bikram", ApplicantEmail, "2060-03-03", "stu-user-1");
            GiveRole(ctx, "stu-user-1", Role.Student);
        });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(db).ConvertToAdmissionAsync(ApplicationId));

        Assert.Contains(ApplicantEmail, error.Message);
        db.Context.ChangeTracker.Clear();
        Assert.Equal(1, await db.Context.StudentAdmissions.CountAsync());
        var sibling = await db.Context.StudentRegistrations.SingleAsync();
        Assert.Equal("Bikram", sibling.FirstName);
        Assert.Equal(1, sibling.StudentAdmissionId);
        Assert.Equal("stu-user-1", (await db.Context.StudentAdmissions.SingleAsync()).AppUserId);
    }

    [Fact]
    public async Task Convert_DoesNotAttachAnAccountAlreadyUsedByADifferentStudent()
    {
        // The account carries the applicant's email but is another student's sign-in.
        using var db = CreateDb(ctx =>
        {
            AddAdmittedStudent(ctx, 1, "Bikram", "bikram@example.com", "2060-03-03", accountId: null);
            var account = TestData.User("stu-user-1", ApplicantEmail);
            account.NormalizedEmail = ApplicantEmail.ToUpperInvariant();
            ctx.Users.Add(account);
            GiveRole(ctx, "stu-user-1", Role.Student);
            ctx.StudentAdmissions.Local.Single(a => a.Id == 1).AppUserId = "stu-user-1";
        });

        var admissionId = await CreateService(db).ConvertToAdmissionAsync(ApplicationId);

        Assert.NotEqual(1, admissionId);
        Assert.Null((await LoadAsync(db, admissionId)).Admission.AppUserId);
    }

    [Fact]
    public async Task Convert_WhenTheSamePersonIsAlreadyAdmitted_ReturnsThatAdmission()
    {
        using var db = CreateDb(ctx =>
        {
            AddAdmittedStudent(ctx, 1, "Asha", ApplicantEmail, ApplicantBirthDate, "stu-user-1");
            ctx.StudentRegistrations.Local.Single(r => r.Id == 1).LastName = "Thapa";
        });

        var admissionId = await CreateService(db).ConvertToAdmissionAsync(ApplicationId);

        Assert.Equal(1, admissionId);
        Assert.Equal(1, await db.Context.StudentAdmissions.CountAsync());
        Assert.Equal(1, await db.Context.StudentRegistrations.CountAsync());
    }

    // ----- Sign-in accounts -----

    [Fact]
    public async Task Convert_NeverAttachesAStaffAccountThatHasTheApplicantsEmail()
    {
        using var db = CreateDb(ctx =>
        {
            var staff = TestData.User("staff-1", ApplicantEmail);
            staff.NormalizedEmail = ApplicantEmail.ToUpperInvariant();
            ctx.Users.Add(staff);
            GiveRole(ctx, "staff-1", Role.CollegeAdmin);
        });

        var admissionId = await CreateService(db).ConvertToAdmissionAsync(ApplicationId);

        Assert.Null((await LoadAsync(db, admissionId)).Admission.AppUserId);
    }

    [Fact]
    public async Task Convert_WithNoEmail_NeverAttachesAnAccountThatHasNoEmail()
    {
        using var db = CreateDb(ctx =>
        {
            var account = TestData.User("stu-user-9", "REG9");
            account.Email = null;
            account.NormalizedEmail = null;
            ctx.Users.Add(account);
            var blank = TestData.User("stu-user-8", "REG8");
            blank.Email = "";
            blank.NormalizedEmail = "";
            ctx.Users.Add(blank);
            GiveRole(ctx, "stu-user-9", Role.Student);
            GiveRole(ctx, "stu-user-8", Role.Student);
        }, Application(ApplicationId, email: "  "));

        var admissionId = await CreateService(db).ConvertToAdmissionAsync(ApplicationId);

        Assert.Null((await LoadAsync(db, admissionId)).Admission.AppUserId);
    }

    [Fact]
    public async Task Convert_AttachesTheApplicantsOwnUnusedStudentAccount()
    {
        using var db = CreateDb(ctx =>
        {
            var own = TestData.User("stu-user-1", ApplicantEmail);
            own.NormalizedEmail = ApplicantEmail.ToUpperInvariant();
            ctx.Users.Add(own);
            GiveRole(ctx, "stu-user-1", Role.Student);
        });

        var admissionId = await CreateService(db).ConvertToAdmissionAsync(ApplicationId);

        Assert.Equal("stu-user-1", (await LoadAsync(db, admissionId)).Admission.AppUserId);
    }

    // ----- Only your own college's applications -----

    [Fact]
    public async Task CollegeAdmin_CannotConvertAnotherCollegesApplication()
    {
        using var db = CreateDb();
        var service = CreateService(db, CollegeAdmin(OwnCollege));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ConvertToAdmissionAsync(OtherCollegeApplicationId));

        Assert.Equal("Application not found.", error.Message);
        Assert.Equal(0, await db.Context.StudentAdmissions.CountAsync());
    }

    [Fact]
    public async Task CollegeAdmin_CanConvertTheirOwnCollegesApplication()
    {
        using var db = CreateDb();

        var admissionId = await CreateService(db, CollegeAdmin(OwnCollege)).ConvertToAdmissionAsync(ApplicationId);

        Assert.Equal(OwnCollege, (await LoadAsync(db, admissionId)).Admission.CollegeId);
    }

    [Fact]
    public async Task CollegeAdmin_CannotOpenOrReviewAnotherCollegesApplication()
    {
        using var db = CreateDb();
        var service = CreateService(db, CollegeAdmin(OwnCollege));

        Assert.Null(await service.GetApplicationForReviewAsync(OtherCollegeApplicationId));
        Assert.False(await service.ReviewApplicationAsync(OtherCollegeApplicationId, ApplicationStatus.Rejected, "no"));
        await service.DeleteApplicationAsync(OtherCollegeApplicationId);

        db.Context.ChangeTracker.Clear();
        var untouched = await db.Context.EntranceExamApplications.SingleAsync(a => a.Id == OtherCollegeApplicationId);
        Assert.Equal(ApplicationStatus.Approved, untouched.Status);
        Assert.Null(untouched.ReviewRemarks);
    }

    [Fact]
    public async Task CollegeAdmin_SeesAndExportsOnlyTheirOwnCollegesApplications()
    {
        using var db = CreateDb();
        var service = CreateService(db, CollegeAdmin(OwnCollege));

        Assert.NotNull(await service.GetApplicationForReviewAsync(ApplicationId));
        Assert.True(await service.ReviewApplicationAsync(ApplicationId, ApplicationStatus.UnderReview, null));

        var exported = await service.GetAllApplicationsAsync(null, null, null, null);
        Assert.Equal([ApplicationId], exported.Select(a => a.Id));

        var (listed, total) = await service.GetPagedApplicationsAsync(null, null, null, null, 1, 50);
        Assert.Equal(1, total);
        Assert.Equal(ApplicationId, Assert.Single(listed).Id);
    }

    [Fact]
    public async Task SuperAdmin_SeesEveryCollegesApplications()
    {
        using var db = CreateDb();
        var service = CreateService(db);

        Assert.NotNull(await service.GetApplicationForReviewAsync(OtherCollegeApplicationId));
        Assert.Equal(2, (await service.GetAllApplicationsAsync(null, null, null, null)).Count);
    }

    [Fact]
    public async Task SomeoneWithNoAdminRole_SeesNoApplications()
    {
        using var db = CreateDb();
        var service = CreateService(db, new TestUserContext());

        Assert.Null(await service.GetApplicationForReviewAsync(ApplicationId));
        Assert.Empty(await service.GetAllApplicationsAsync(null, null, null, null));
        // The applicant's own confirmation page is not an admin page and still loads.
        Assert.NotNull(await service.GetApplicationByIdAsync(ApplicationId));
    }
}
