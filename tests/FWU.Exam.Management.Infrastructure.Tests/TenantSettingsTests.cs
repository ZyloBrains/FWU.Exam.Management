using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// FWUEMIS parity P7: the office settings (GlobalSetting) and the double-entry rule they switch
/// on. A tenant without a row gets the defaults; a faculty admin edits only their own office;
/// with double entry required, a result with a theory or practical mark that has no agreeing
/// second entry is not published.
/// </summary>
public class TenantSettingsTests
{
    private static TestUserContext SuperAdmin() =>
        new TestUserContext().WithUser("admin", null, null, [], [Role.SuperAdmin]);

    private static TestUserContext FacultyAdmin() =>
        new TestUserContext().WithUser("office", 99, null, [TestData.CollegeId], [Role.FacultyAdmin]);

    private static TenantSettingsService Settings(TestDb db, TestUserContext? user = null) =>
        new(db.Context, db.Tenant, user ?? SuperAdmin());

    // ------------------------------------------------------------------
    // Settings rows
    // ------------------------------------------------------------------

    [Fact]
    public async Task Get_WithoutARow_ReturnsTheDefaults()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx => TestData.SeedBase(ctx));

        var settings = await Settings(db).GetAsync();

        Assert.Equal(TestData.TenantId, settings.TenantId);
        Assert.False(settings.PrintNepaliNamesOnCertificates);
        Assert.False(settings.RequireDoubleEntryBeforePublish);
        Assert.True(settings.ShowSubjectNamesInLedger);
        Assert.Null(settings.UpdatedDate);
        Assert.False(string.IsNullOrEmpty(settings.TenantName));
    }

    [Fact]
    public async Task Save_CreatesTheRow_ThenUpdatesIt()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx => TestData.SeedBase(ctx));
        var service = Settings(db);

        var first = await service.SaveAsync(new TenantSettingsDto
        {
            TenantId = TestData.TenantId,
            PrintNepaliNamesOnCertificates = true,
            RequireDoubleEntryBeforePublish = true,
            ShowSubjectNamesInLedger = false
        }, "clerk");

        Assert.True(first.PrintNepaliNamesOnCertificates);
        Assert.True(first.RequireDoubleEntryBeforePublish);
        Assert.False(first.ShowSubjectNamesInLedger);
        Assert.Equal("clerk", first.UpdatedByUsername);
        Assert.NotNull(first.UpdatedDate);
        Assert.Equal(1, await db.Context.TenantSettings.IgnoreQueryFilters().CountAsync());

        var second = await service.SaveAsync(new TenantSettingsDto
        {
            TenantId = TestData.TenantId,
            PrintNepaliNamesOnCertificates = false,
            RequireDoubleEntryBeforePublish = true,
            ShowSubjectNamesInLedger = true
        }, "boss");

        Assert.False(second.PrintNepaliNamesOnCertificates);
        Assert.True(second.RequireDoubleEntryBeforePublish);
        Assert.Equal("boss", second.UpdatedByUsername);
        Assert.Equal(1, await db.Context.TenantSettings.IgnoreQueryFilters().CountAsync());

        var readBack = await Settings(db).GetAsync(TestData.TenantId);
        Assert.True(readBack.RequireDoubleEntryBeforePublish);
    }

    [Fact]
    public async Task Save_ByAFacultyAdmin_IsRefusedForAnotherOffice_AndAllowedForTheirOwn()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            TestData.SeedBase(ctx);
            ctx.Tenants.Add(new Tenant
            {
                Id = 77,
                Name = "Other Office",
                OfficeCode = "OO",
                ContactNumber = "000",
                Address = "Elsewhere",
                Email = "other@office.test",
                IsActive = true
            });
        });
        var service = Settings(db, FacultyAdmin());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.SaveAsync(new TenantSettingsDto { TenantId = 77, RequireDoubleEntryBeforePublish = true }, "office"));
        Assert.Equal(0, await db.Context.TenantSettings.IgnoreQueryFilters().CountAsync());

        var own = await service.SaveAsync(new TenantSettingsDto { TenantId = TestData.TenantId, RequireDoubleEntryBeforePublish = true }, "office");
        Assert.Equal(TestData.TenantId, own.TenantId);
        Assert.True(own.RequireDoubleEntryBeforePublish);

        // A super admin may save the other office's row.
        var other = await Settings(db, SuperAdmin()).SaveAsync(new TenantSettingsDto { TenantId = 77, PrintNepaliNamesOnCertificates = true }, "admin");
        Assert.Equal(77, other.TenantId);
        Assert.True(other.PrintNepaliNamesOnCertificates);
        Assert.Equal(2, await db.Context.TenantSettings.IgnoreQueryFilters().CountAsync());
    }

    // ------------------------------------------------------------------
    // Double entry before publishing
    // ------------------------------------------------------------------

    private const int ScheduleId = MarksEntryTestSeed.ScheduleId;

    /// <summary>One cleared student with a theory mark; the confirming entry as given.</summary>
    private static TestDb SeedPublish(float theory, float? theoryConfirm) =>
        new(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);

            var sr = TestData.StudentRegistration(1, "stu1@test.com");
            sr.StudentAdmissionId = 1;
            ctx.StudentRegistrations.Add(sr);
            ctx.Users.Add(TestData.User("stu-user-1", "stu1@test.com"));
            ctx.StudentAdmissions.Add(TestData.Admission(1, "stu-user-1"));
            ctx.Set<SemesterEnrollment>().Add(TestData.Enrollment(1, 1, 1));
            ctx.ApplicationVouchers.Add(TestData.Voucher(1, 1, ScheduleId));

            var reg = TestData.ExamRegistration(1, ScheduleId, 1);
            reg.Status = RegistrationStatus.CollegeVerified;
            reg.SymbolNumber = "SYM1";
            reg.SemesterEnrollmentId = 1;
            ctx.ExamRegistrations.Add(reg);

            var row = MarksEntryTestSeed.PinnedResult(1, 1, MarksEntryTestSeed.CurrentOfferingId, ScheduleId, TestData.Partial, theory: true);
            row.ObtainedMarksTheory = theory;
            row.ObtainedMarksTheoryConfirm = theoryConfirm;
            ctx.ExamSubjectResults.Add(row);
        });

    private static PublishResultsService Publisher(TestDb db, bool requireDoubleEntry) =>
        new(db.Context, new GradeCalculationService(db.Context),
            new TestTenantSettingsService(new TenantSettingsDto { RequireDoubleEntryBeforePublish = requireDoubleEntry }));

    [Fact]
    public async Task Publish_WithDoubleEntryRequired_IsRefusedWhenTheConfirmingEntryIsMissing()
    {
        using var db = SeedPublish(theory: 60, theoryConfirm: null);
        var publisher = Publisher(db, requireDoubleEntry: true);

        var preview = await publisher.GetPreviewAsync(ScheduleId, TestData.CollegeId);
        Assert.NotNull(preview);
        Assert.True(preview.RequiresDoubleEntry);
        Assert.Equal(1, preview.NotDoubleEnteredCount);
        Assert.False(Assert.Single(Assert.Single(preview.Students).Subjects).IsDoubleEntered);

        var outcome = await publisher.PublishResultsAsync(ScheduleId, TestData.CollegeId, "tester");

        Assert.False(outcome.Success);
        Assert.Contains("second entry", outcome.Message);
        Assert.Equal(0, await db.Context.ResultRecords.CountAsync());
    }

    [Fact]
    public async Task Publish_WithDoubleEntryRequired_IsRefusedWhenTheEntriesDisagree()
    {
        using var db = SeedPublish(theory: 60, theoryConfirm: 58);

        var outcome = await Publisher(db, requireDoubleEntry: true).PublishResultsAsync(ScheduleId, TestData.CollegeId, "tester");

        Assert.False(outcome.Success);
        Assert.Contains("1 subject mark", outcome.Message);
    }

    [Fact]
    public async Task Publish_WithDoubleEntryRequired_GoesThroughWhenBothEntriesAgree()
    {
        using var db = SeedPublish(theory: 60, theoryConfirm: 60);
        var publisher = Publisher(db, requireDoubleEntry: true);

        var preview = await publisher.GetPreviewAsync(ScheduleId, TestData.CollegeId);
        Assert.NotNull(preview);
        Assert.Equal(0, preview.NotDoubleEnteredCount);

        var outcome = await publisher.PublishResultsAsync(ScheduleId, TestData.CollegeId, "tester");

        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal(1, await db.Context.ResultRecords.CountAsync());
    }

    [Fact]
    public async Task Publish_WithDoubleEntryOff_IgnoresMissingConfirmingEntries()
    {
        using var db = SeedPublish(theory: 60, theoryConfirm: null);
        var publisher = Publisher(db, requireDoubleEntry: false);

        var preview = await publisher.GetPreviewAsync(ScheduleId, TestData.CollegeId);
        Assert.NotNull(preview);
        Assert.False(preview.RequiresDoubleEntry);
        Assert.Equal(1, preview.NotDoubleEnteredCount);

        var outcome = await publisher.PublishResultsAsync(ScheduleId, TestData.CollegeId, "tester");

        Assert.True(outcome.Success, outcome.Message);
    }
}
