using System.Data.Common;
using System.Security.Claims;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Web.Helpers;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

// Readiness audit (PERF-5): new tests.
/// <summary>
/// The page header used to cost four to five queries on every page. It now comes from a
/// short-lived cache: the values must be the ones the layout showed before, a second page
/// must cost nothing, and an edit must show up once the entry expires.
/// </summary>
public class LayoutHeaderProviderTests
{
    private const string StudentId = "student-header-test";
    private const string AdminId = "admin-header-test";

    [Fact]
    public async Task Student_SeesTheirAdmissionName_AndTheOfficeOfTheUrl()
    {
        using var db = new TestDb(TestTenantContext.Standard(), Seed);
        using var cache = new MemoryCache(new MemoryCacheOptions());

        var header = await Provider(db, cache, StudentId, Role.Student).GetAsync(Principal(StudentId), "TST");

        Assert.True(header.IsSignedIn);
        Assert.Equal("Test Student", header.UserDisplayName);
        Assert.Equal("Test College", header.DisplayName);
        Assert.Equal("TST", header.OrgName);
        Assert.Equal(LayoutHeaderProvider.DefaultLogoPath, header.SidebarLogoPath);
    }

    [Fact]
    public async Task FacultyAdmin_SeesTheFacultyNameAndLogo_AndTheirOwnName()
    {
        using var db = new TestDb(TestTenantContext.Standard(), Seed);
        using var cache = new MemoryCache(new MemoryCacheOptions());

        var header = await Provider(db, cache, AdminId, Role.FacultyAdmin).GetAsync(Principal(AdminId), "TST");

        Assert.Equal("Test User", header.UserDisplayName);
        Assert.Equal("Engineering", header.OrgName);
        Assert.Equal("Test College", header.DisplayName);
        Assert.Equal("~/uploads/eng.png", header.SidebarLogoPath);
    }

    [Fact]
    public async Task Anonymous_IsAGuest()
    {
        using var db = new TestDb(TestTenantContext.Standard(), Seed);
        using var cache = new MemoryCache(new MemoryCacheOptions());

        var header = await Provider(db, cache, null).GetAsync(new ClaimsPrincipal(new ClaimsIdentity()), null);

        Assert.False(header.IsSignedIn);
        Assert.Equal("Guest", header.UserDisplayName);
        Assert.Equal("Guest", header.DisplayName);
    }

    [Fact]
    public async Task SecondPage_CostsNoQueries_AndAnEditShowsAfterTheEntryExpires()
    {
        var counter = new QueryCounter();
        using var db = new TestDb(TestTenantContext.Standard(), Seed, counter);
        var clock = new TestClock(new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.Zero));
        using var cache = new MemoryCache(new MemoryCacheOptions { Clock = new TestCacheClock(clock) });
        var provider = Provider(db, cache, StudentId, Role.Student);

        counter.Count = 0;
        await provider.GetAsync(Principal(StudentId), "TST");
        var firstPageQueries = counter.Count;

        counter.Count = 0;
        var second = await provider.GetAsync(Principal(StudentId), "TST");
        Assert.True(firstPageQueries > 0);
        Assert.Equal(0, counter.Count);
        Assert.Equal("Test Student", second.UserDisplayName);

        var admission = db.Context.StudentAdmissions.Single(a => a.AppUserId == StudentId);
        admission.FirstName = "Renamed";
        db.Context.SaveChanges();

        clock.Advance(TimeSpan.FromSeconds(90));
        Assert.Equal("Test Student", (await provider.GetAsync(Principal(StudentId), "TST")).UserDisplayName);
        clock.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal("Renamed Student", (await provider.GetAsync(Principal(StudentId), "TST")).UserDisplayName);
    }

    [Fact]
    public async Task OneUsersHeader_IsNeverServedToAnother()
    {
        using var db = new TestDb(TestTenantContext.Standard(), Seed);
        using var cache = new MemoryCache(new MemoryCacheOptions());

        var student = await Provider(db, cache, StudentId, Role.Student).GetAsync(Principal(StudentId), "TST");
        var admin = await Provider(db, cache, AdminId, Role.FacultyAdmin).GetAsync(Principal(AdminId), "TST");

        Assert.Equal("Test Student", student.UserDisplayName);
        Assert.Equal("Test User", admin.UserDisplayName);
    }

    private static LayoutHeaderProvider Provider(TestDb db, IMemoryCache cache, string? userId, params string[] roles)
    {
        var user = new TestUserContext();
        user.SetUser(userId, null, null, [], roles);
        return new LayoutHeaderProvider(db.Context, user, cache);
    }

    private static ClaimsPrincipal Principal(string userId) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId)], "TestAuth"));

    private static void Seed(AppDbContext ctx)
    {
        TestData.SeedBase(ctx);
        ctx.Faculties.Add(new Faculty
        {
            Id = 1,
            Name = "Engineering",
            OfficeCode = "ENG",
            TenantId = TestData.TenantId,
            LogoPath = "~/uploads/eng.png"
        });
        ctx.Users.Add(TestData.User(StudentId, "student-header@test.invalid"));
        var admin = TestData.User(AdminId, "admin-header@test.invalid");
        admin.FacultyId = 1;
        ctx.Users.Add(admin);
        ctx.StudentAdmissions.Add(TestData.Admission(1, StudentId));
    }

    private sealed class QueryCounter : DbCommandInterceptor
    {
        public int Count { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Count++;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
