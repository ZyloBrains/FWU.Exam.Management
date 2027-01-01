using System.Security.Claims;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure.Data.Models;
using FWU.Exam.Management.Web.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

public class TenantAuthorizationMiddlewareTests
{
    private const string StudentId = "student-tenant-test";
    private const string CollegeAdminId = "college-admin-tenant-test";
    private const string SuperAdminId = "super-admin-tenant-test";
    private const string OwnTenantCode = "TST";
    private const string OtherTenantCode = "OTH";

    [Fact]
    public async Task Student_CanAccessOwnTenant()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedTenantData);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var tenant = OwnTenantContext();
        var context = CreateContext(StudentId, "/Dashboard/Index");
        var nextCalled = false;

        await InvokeAsync(context, db, cache, tenant, () => nextCalled = true);

        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Fact]
    public async Task Student_GetOnOtherTenant_IsRedirectedToOwnTenant()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedTenantData);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var tenant = OtherTenantContext();
        var context = CreateContext(StudentId, "/Dashboard/Index");
        context.Request.QueryString = new QueryString("?x=1");
        var nextCalled = false;

        await InvokeAsync(context, db, cache, tenant, () => nextCalled = true);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status302Found, context.Response.StatusCode);
        Assert.Equal($"/tenant/{OwnTenantCode}/Dashboard/Index?x=1", context.Response.Headers.Location.ToString());
    }

    [Fact]
    public async Task Student_PostOnOtherTenant_IsForbidden()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedTenantData);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var tenant = OtherTenantContext();
        var context = CreateContext(StudentId, "/Students/StudentDashboard/UpdateProfile", HttpMethods.Post);
        var nextCalled = false;

        await InvokeAsync(context, db, cache, tenant, () => nextCalled = true);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Fact]
    public async Task CollegeAdmin_CanAccessAnyMappedCollegeTenant()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedTenantData);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var tenant = OtherTenantContext();
        var context = CreateContext(CollegeAdminId, "/Dashboard/Index");
        var nextCalled = false;

        await InvokeAsync(context, db, cache, tenant, () => nextCalled = true);

        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Fact]
    public async Task SuperAdmin_CanAccessOtherTenant()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedTenantData);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var tenant = OtherTenantContext();
        var context = CreateContext(SuperAdminId, "/Dashboard/Index");
        var nextCalled = false;

        await InvokeAsync(context, db, cache, tenant, () => nextCalled = true);

        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    // Readiness audit (SEC-1): the next three tests and the helper that follows them.
    // A URL that only ends like a static file is still a controller action when routing
    // matched one: the conventional route takes the last segment as {id}. Ending the URL
    // in ".js" used to skip the tenant check altogether.
    [Theory]
    [InlineData("/Core/Notices/Index/x.js")]
    [InlineData("/Core/AuditLog/Index/logo.png")]
    [InlineData("/Core/TenantSettings/Index/site.CSS")]
    public async Task Student_GetOnOtherTenant_ThroughAnActionUrlEndingLikeAFile_IsRedirectedToOwnTenant(string path)
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedTenantData);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var context = CreateContext(StudentId, path);
        MarkAsControllerAction(context);
        var nextCalled = false;

        await InvokeAsync(context, db, cache, OtherTenantContext(), () => nextCalled = true);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status302Found, context.Response.StatusCode);
        Assert.Equal($"/tenant/{OwnTenantCode}{path}", context.Response.Headers.Location.ToString());
    }

    [Fact]
    public async Task Student_PostOnOtherTenant_ThroughAnActionUrlEndingLikeAFile_IsForbidden()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedTenantData);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var context = CreateContext(StudentId, "/Core/Notices/Create/x.js", HttpMethods.Post);
        MarkAsControllerAction(context);
        var nextCalled = false;

        await InvokeAsync(context, db, cache, OtherTenantContext(), () => nextCalled = true);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Fact]
    public async Task RealStaticFile_NeedsNoTenantCheck()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedTenantData);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        // No controller action matched: this is what a file request looks like.
        var context = CreateContext(StudentId, "/css/site.css");
        var nextCalled = false;

        await InvokeAsync(context, db, cache, OtherTenantContext(), () => nextCalled = true);

        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    private static void MarkAsControllerAction(HttpContext context) =>
        context.SetEndpoint(new Endpoint(
            _ => Task.CompletedTask,
            new EndpointMetadataCollection(new Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor()),
            "test action"));

    [Fact]
    public async Task AllowedTenants_AreReloadedAfterFiveMinutes_EvenWhileTheUserKeepsWorking()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedTenantData);
        var clock = new TestClock(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        using var cache = new MemoryCache(new MemoryCacheOptions { Clock = new TestCacheClock(clock) });

        Assert.True(await IsLetIntoOtherTenantAsync(db, cache, CollegeAdminId));

        // The admin is moved out of the college behind the cache.
        var admin = db.Context.Users.Single(u => u.Id == CollegeAdminId);
        admin.CollegeId = null;
        admin.FacultyId = 1;
        db.Context.SaveChanges();

        // They keep working, a request every four minutes. An entry whose life is
        // extended by each use would never expire.
        clock.Advance(TimeSpan.FromMinutes(4));
        Assert.True(await IsLetIntoOtherTenantAsync(db, cache, CollegeAdminId));
        clock.Advance(TimeSpan.FromMinutes(4));
        Assert.False(await IsLetIntoOtherTenantAsync(db, cache, CollegeAdminId));
    }

    private static async Task<bool> IsLetIntoOtherTenantAsync(TestDb db, IMemoryCache cache, string userId)
    {
        var nextCalled = false;
        await InvokeAsync(CreateContext(userId, "/Dashboard/Index"), db, cache, OtherTenantContext(), () => nextCalled = true);
        return nextCalled;
    }

    private static async Task InvokeAsync(
        DefaultHttpContext context,
        TestDb db,
        IMemoryCache cache,
        ITenantContext tenant,
        Action onNext)
    {
        RequestDelegate next = _ =>
        {
            onNext();
            return Task.CompletedTask;
        };

        await new TenantAuthorizationMiddleware(next)
            .InvokeAsync(context, db.Context, cache, tenant);
    }

    private static DefaultHttpContext CreateContext(string userId, string path, string method = "GET")
    {
        var context = new DefaultHttpContext();
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId)],
            "TestAuth"));
        context.Request.Method = method;
        context.Request.Path = path;
        context.Request.Scheme = "https";
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static TestTenantContext OwnTenantContext()
    {
        var tenant = new TestTenantContext();
        tenant.SetTenant(TestData.TenantId, OwnTenantCode, TenantType.Standard);
        return tenant;
    }

    private static TestTenantContext OtherTenantContext()
    {
        var tenant = new TestTenantContext();
        tenant.SetTenant(2, OtherTenantCode, TenantType.Standard);
        return tenant;
    }

    private static void SeedTenantData(AppDbContext ctx)
    {
        TestData.SeedBase(ctx);

        ctx.Tenants.Add(new Tenant
        {
            Id = 2,
            Name = "Other College",
            OfficeCode = OtherTenantCode,
            ContactNumber = "000",
            Address = "Kathmandu",
            Email = "o@o.com",
            TenantType = TenantType.Standard,
            IsActive = true
        });

        ctx.Faculties.Add(new Faculty
        {
            Id = 1,
            Name = "Engineering",
            OfficeCode = "ENG",
            TenantId = TestData.TenantId
        });

        ctx.Faculties.Add(new Faculty
        {
            Id = 2,
            Name = "Management",
            OfficeCode = "MGT",
            TenantId = 2
        });

        ctx.CollegeFaculties.Add(new CollegeFaculty
        {
            CollegeId = TestData.CollegeId,
            FacultyId = 1,
            TenantId = TestData.TenantId
        });

        ctx.CollegeFaculties.Add(new CollegeFaculty
        {
            CollegeId = TestData.CollegeId,
            FacultyId = 2,
            TenantId = 2
        });

        ctx.Users.AddRange(
            new AppUser
            {
                Id = StudentId,
                UserName = StudentId,
                NormalizedUserName = StudentId.ToUpperInvariant(),
                EmailConfirmed = true,
                IsActive = true,
                FacultyId = 1
            },
            new AppUser
            {
                Id = CollegeAdminId,
                UserName = CollegeAdminId,
                NormalizedUserName = CollegeAdminId.ToUpperInvariant(),
                EmailConfirmed = true,
                IsActive = true,
                CollegeId = TestData.CollegeId
            },
            new AppUser
            {
                Id = SuperAdminId,
                UserName = SuperAdminId,
                NormalizedUserName = SuperAdminId.ToUpperInvariant(),
                EmailConfirmed = true,
                IsActive = true
            });

        var roles = new[]
        {
            new IdentityRole { Id = "role-student", Name = Role.Student, NormalizedName = Role.Student.ToUpperInvariant() },
            new IdentityRole { Id = "role-college-admin", Name = Role.CollegeAdmin, NormalizedName = Role.CollegeAdmin.ToUpperInvariant() },
            new IdentityRole { Id = "role-super-admin", Name = Role.SuperAdmin, NormalizedName = Role.SuperAdmin.ToUpperInvariant() }
        };
        ctx.Set<IdentityRole>().AddRange(roles);

        ctx.Set<IdentityUserRole<string>>().AddRange(
            new IdentityUserRole<string> { UserId = StudentId, RoleId = "role-student" },
            new IdentityUserRole<string> { UserId = CollegeAdminId, RoleId = "role-college-admin" },
            new IdentityUserRole<string> { UserId = SuperAdminId, RoleId = "role-super-admin" });
    }
}
