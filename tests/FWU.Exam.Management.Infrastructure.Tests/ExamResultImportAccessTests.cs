using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Permissions;
using FWU.Exam.Management.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Result import belongs to the exam offices. A super admin (the central office)
/// imports for every faculty its office shows; a faculty admin, in the central or
/// a standard office, only for the faculty's own colleges and programs. College
/// admins, students and every other role are refused, by the role permissions and
/// again by the service, in case the permission is granted to their role by hand.
/// </summary>
public class ExamResultImportAccessTests
{
    private const int OtherFacultyId = 98;

    [Theory]
    [InlineData(Role.SuperAdmin, true)]
    [InlineData(Role.FacultyAdmin, true)]
    [InlineData(Role.CollegeAdmin, false)]
    [InlineData(Role.Student, false)]
    public void RolePermissions_GiveResultImportOnlyToTheExamOffices(string role, bool granted)
    {
        var permissions = Permissions.RolePermissions[role];

        Assert.Equal(granted, permissions.Contains(Permissions.ResultsImport));
        Assert.Equal(granted, permissions.Contains(Permissions.ResultsExport));
    }

    [Fact]
    public void EveryRoleWithResultImport_IsAnExamOffice()
    {
        var roles = Permissions.RolePermissions
            .Where(entry => entry.Value.Contains(Permissions.ResultsImport) || entry.Value.Contains(Permissions.ResultsExport))
            .Select(entry => entry.Key)
            .OrderBy(role => role)
            .ToList();

        Assert.Equal([Role.FacultyAdmin, Role.SuperAdmin], roles);
    }

    [Fact]
    public async Task CollegeAdmin_IsRefused_EvenWithThePermission()
    {
        using var db = ExamResultImportTests.CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(
            db, cache, new TestAuditLogWriter(), ResultImportSeed.CollegeAdmin());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetPageAsync());
        Assert.Empty(await service.GetCollegesAsync(null));
        Assert.Empty(await service.GetFacultiesAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.GetExamSchedulesAsync(TestData.CollegeId, TestData.AcademicYearId, TestData.LevelId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.DownloadTemplateAsync(null, null, TestData.CollegeId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.ExportResultsAsync(ResultImportSeed.ScheduleId, MarksEntryTestSeed.CurrentOfferingId, TestData.CollegeId, null));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.CommitAsync("any-token", allowUpdate: false));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.DownloadErrorReportAsync("any-token"));

        using var selected = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);
        var refused = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => ExamResultImportTests.ValidateAsync(service, selected));
        Assert.Contains("central exam office and faculty admins", refused.Message);

        using var autoResolved = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => ExamResultImportTests.ValidateAsync(service, autoResolved, scheduleId: null, offeringId: null));

        Assert.Equal(0, await db.Context.ExamSubjectResults.CountAsync());
    }

    [Fact]
    public async Task FacultyAdminWithoutAFaculty_IsRefused()
    {
        using var db = ExamResultImportTests.CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var user = new TestUserContext().WithUser(
            ResultImportSeed.AdminUserId, null, null, [TestData.CollegeId], [Role.FacultyAdmin]);
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), user);
        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);

        var refused = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => ExamResultImportTests.ValidateAsync(service, workbook, scheduleId: null, offeringId: null));

        Assert.Contains("not linked to a faculty", refused.Message);
        Assert.Empty(await service.GetCollegesAsync(null));
    }

    [Fact]
    public async Task FacultyAdmin_OfAnotherFaculty_AtTheSameCollege_SeesNoExam()
    {
        using var db = ExamResultImportTests.CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(
            db, cache, new TestAuditLogWriter(), ResultImportSeed.FacultyAdmin(OtherFacultyId));

        Assert.Empty(await service.GetExamSchedulesAsync(TestData.CollegeId, TestData.AcademicYearId, TestData.LevelId));

        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => ExamResultImportTests.ValidateAsync(service, workbook));
    }

    [Fact]
    public async Task FacultyAdmin_OfAnotherFaculty_AtTheSameCollege_CannotImportByRow()
    {
        using var db = ExamResultImportTests.CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(
            db, cache, new TestAuditLogWriter(), ResultImportSeed.FacultyAdmin(OtherFacultyId));
        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);

        var result = await ExamResultImportTests.ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, e =>
            e.Row == 2
            && e.Column == ResultImportHeaders.CollegeID
            && e.Message.Contains("outside your faculty", StringComparison.OrdinalIgnoreCase));

        var commit = await service.CommitAsync(result.Token!, allowUpdate: false);
        Assert.False(commit.Success);
        Assert.Equal(0, await db.Context.ExamSubjectResults.CountAsync());
    }

    [Fact]
    public async Task FacultyAdmin_InAnotherOffice_FindsNoneOfThisOfficesForms()
    {
        using var db = ExamResultImportTests.CreateDb();
        db.Tenant.SetTenant(TestData.TenantId + 1, "T2", TenantType.Standard);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);

        var result = await ExamResultImportTests.ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.False(result.Success);
        Assert.All(result.Rows, row => Assert.Equal(0, row.ExamRegistrationId));
        Assert.Contains(result.Errors, e => e.Message.Contains("was not found", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task FacultyAdmin_OfTheExamsFaculty_ImportsByRow()
    {
        using var db = ExamResultImportTests.CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);

        var result = await ExamResultImportTests.ValidateAsync(service, workbook, scheduleId: null, offeringId: null);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Equal(ResultImportSeed.ScheduleId, Assert.Single(result.Rows).ExamScheduleId);
    }

    [Fact]
    public async Task SuperAdmin_OfTheCentralOffice_CanImport()
    {
        using var db = new TestDb(TestTenantContext.Central(), ResultImportSeed.Seed);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var user = new TestUserContext().WithUser("central-admin", null, null, [], [Role.SuperAdmin]);
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), user);

        var page = await service.GetPageAsync();
        Assert.True(page.IsSuperAdmin);
        Assert.Contains(page.Faculties, f => f.Id == ResultImportSeed.FacultyId);

        using var workbook = ExamResultImportTests.BuildWorkbook([ExamResultImportTests.ValidRow()]);
        var result = await ExamResultImportTests.ValidateAsync(service, workbook);

        Assert.True(result.Success, string.Join("; ", result.Errors.Select(e => e.Message)));
    }
}
