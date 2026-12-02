using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Permissions;
using FWU.Exam.Management.Web.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// A signed-in browser must stop working, or lose the access that was taken away, when
/// its account is disabled, deleted, demoted or has its password reset.
/// </summary>
public sealed class SignInSessionChecksTests : IDisposable
{
    private static readonly TimeSpan JustPastTheInterval = SignInSessionHarness.Interval + TimeSpan.FromSeconds(1);
    private static readonly TimeSpan AMoment = TimeSpan.FromSeconds(10);

    private readonly SignInSessionHarness app = new();

    public void Dispose() => app.Dispose();

    [Fact]
    public async Task AnAccountThatHasNotChanged_StaysSignedIn()
    {
        var user = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        var cookie = await app.SignInAsync(user.Id);

        app.Clock.Advance(JustPastTheInterval);
        var request = await app.RequestAsync(cookie);

        Assert.NotNull(request.Principal);
        Assert.True(request.Principal.IsInRole(Role.CollegeAdmin));
        Assert.True(request.ShouldRenew);
    }

    [Fact]
    public async Task ACookieYoungerThanTheInterval_IsNotChecked()
    {
        var user = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        var cookie = await app.SignInAsync(user.Id);

        app.Clock.Advance(AMoment);
        var request = await app.RequestAsync(cookie);

        Assert.NotNull(request.Principal);
        Assert.False(request.ShouldRenew);
    }

    [Fact]
    public async Task APasswordReset_EndsTheSession_AtTheNextCheck()
    {
        var user = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        var cookie = await app.SignInAsync(user.Id);

        await ResetPasswordAsync(user.Id);
        app.Clock.Advance(JustPastTheInterval);
        var request = await app.RequestAsync(cookie);

        Assert.Null(request.Principal);
    }

    [Fact]
    public async Task APasswordReset_EndsTheSession_OnTheNextRequest_WhenTheChangeIsRecorded()
    {
        var user = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        var cookie = await app.SignInAsync(user.Id);
        await ResetPasswordAsync(user.Id);

        // Without the record, the old cookie keeps working until the interval has passed.
        app.Clock.Advance(AMoment);
        Assert.NotNull((await app.RequestAsync(cookie)).Principal);

        await app.RecordChangeAsync(user.Id);
        Assert.Null((await app.RequestAsync(cookie)).Principal);
    }

    [Fact]
    public async Task ADisabledAccount_IsSignedOut_AtTheNextCheck_EvenWhenNothingElseChanged()
    {
        var user = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        var cookie = await app.SignInAsync(user.Id);

        // Only the flag changes: no new security stamp, and no record of the change.
        await app.ChangeAsync(user.Id, (users, stored) =>
        {
            stored.IsActive = false;
            return users.UpdateAsync(stored);
        });
        app.Clock.Advance(JustPastTheInterval);
        var request = await app.RequestAsync(cookie);

        Assert.Null(request.Principal);
    }

    [Fact]
    public async Task ADisabledAccount_IsSignedOut_OnTheNextRequest_WhenTheChangeIsRecorded()
    {
        var user = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        var cookie = await app.SignInAsync(user.Id);

        await app.ChangeAsync(user.Id, (users, stored) =>
        {
            stored.IsActive = false;
            return users.UpdateAsync(stored);
        });
        await app.RecordChangeAsync(user.Id);
        app.Clock.Advance(AMoment);
        var request = await app.RequestAsync(cookie);

        Assert.Null(request.Principal);
    }

    [Fact]
    public async Task ADeletedAccount_IsSignedOut()
    {
        var user = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        var cookie = await app.SignInAsync(user.Id);

        await app.ChangeAsync(user.Id, (users, stored) => users.DeleteAsync(stored));
        await app.RecordChangeAsync(user.Id);
        app.Clock.Advance(AMoment);
        var request = await app.RequestAsync(cookie);

        Assert.Null(request.Principal);
    }

    [Fact]
    public async Task ARemovedRole_LeavesTheCookie_OnTheNextRequest_AndTheUserStaysSignedIn()
    {
        var user = await app.CreateUserAsync("admin@example.com", Role.SuperAdmin, Role.CollegeAdmin);
        var cookie = await app.SignInAsync(user.Id);
        Assert.True(cookie.Principal.IsInRole(Role.SuperAdmin));

        await app.ChangeAsync(user.Id, (users, stored) => users.RemoveFromRoleAsync(stored, Role.SuperAdmin));
        await app.RecordChangeAsync(user.Id);
        app.Clock.Advance(AMoment);
        var request = await app.RequestAsync(cookie);

        Assert.NotNull(request.Principal);
        Assert.False(request.Principal.IsInRole(Role.SuperAdmin));
        Assert.True(request.Principal.IsInRole(Role.CollegeAdmin));
        Assert.True(request.ShouldRenew);
    }

    [Fact]
    public async Task ARemovedRole_LeavesTheCookie_AtTheNextCheck_EvenWhenTheChangeWasNotRecorded()
    {
        var user = await app.CreateUserAsync("admin@example.com", Role.SuperAdmin);
        var cookie = await app.SignInAsync(user.Id);

        await app.ChangeAsync(user.Id, (users, stored) => users.RemoveFromRoleAsync(stored, Role.SuperAdmin));
        app.Clock.Advance(JustPastTheInterval);
        var request = await app.RequestAsync(cookie);

        Assert.NotNull(request.Principal);
        Assert.False(request.Principal.IsInRole(Role.SuperAdmin));
    }

    [Fact]
    public async Task ARecordedChange_DoesNotCheckACookieIssuedAfterIt()
    {
        var user = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        await app.RecordChangeAsync(user.Id);

        app.Clock.Advance(AMoment);
        var cookie = await app.SignInAsync(user.Id);
        app.Clock.Advance(AMoment);
        var request = await app.RequestAsync(cookie);

        Assert.NotNull(request.Principal);
        Assert.False(request.ShouldRenew);
    }

    [Fact]
    public async Task ARecordedChange_ChecksACookieIssuedInTheSameSecond()
    {
        var user = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        var cookie = await app.SignInAsync(user.Id);
        await app.RecordChangeAsync(user.Id);

        var request = await app.RequestAsync(cookie);

        Assert.True(request.ShouldRenew);
    }

    [Fact]
    public async Task ARecordedChange_DropsWhatThisServerCachedAboutTheUser()
    {
        var user = await app.CreateUserAsync("officer@example.com");
        using var scope = app.Provider.CreateScope();
        var services = scope.ServiceProvider;
        var cache = services.GetRequiredService<IMemoryCache>();
        var permissions = services.GetRequiredService<IPermissionService>();
        var db = services.GetRequiredService<AppDbContext>();

        cache.Set(CacheKeys.UserContext(user.Id), "scope");
        cache.Set(CacheKeys.TenantAuthorization(user.Id), "tenants");
        Assert.Empty(await permissions.GetUserPermissionsAsync(user.Id));

        // Give the user a role that carries a permission, behind the cache.
        var role = new IdentityRole("Marks Clerk") { NormalizedName = "MARKS CLERK" };
        db.Roles.Add(role);
        db.Set<Permission>().Add(new Permission { Id = 9001, Name = "test.marks.enter", Group = "test", IsActive = true });
        db.Set<RolePermission>().Add(new RolePermission { RoleId = role.Id, PermissionId = 9001 });
        db.UserRoles.Add(new IdentityUserRole<string> { UserId = user.Id, RoleId = role.Id });
        await db.SaveChangesAsync();
        Assert.Empty(await permissions.GetUserPermissionsAsync(user.Id));

        await services.GetRequiredService<IUserAccessChangeTracker>().RecordChangeAsync(user.Id);

        Assert.False(cache.TryGetValue(CacheKeys.UserContext(user.Id), out _));
        Assert.False(cache.TryGetValue(CacheKeys.TenantAuthorization(user.Id), out _));
        Assert.Equal(["test.marks.enter"], await permissions.GetUserPermissionsAsync(user.Id));
    }

    [Fact]
    public async Task ARecordedChange_IsForgottenOnceEveryOlderCookieHasBeenChecked()
    {
        var user = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        await app.RecordChangeAsync(user.Id);
        using var scope = app.Provider.CreateScope();
        var tracker = scope.ServiceProvider.GetRequiredService<IUserAccessChangeTracker>();
        Assert.True(tracker.ChangedSince(user.Id, SignInSessionHarness.Start));

        app.Clock.Advance(SignInSessionHarness.Interval + TimeSpan.FromMinutes(2));

        Assert.False(tracker.ChangedSince(user.Id, SignInSessionHarness.Start));
    }

    [Theory]
    [InlineData(null, 2)]
    [InlineData("5", 5)]
    [InlineData("0", 1)]
    [InlineData("-3", 1)]
    [InlineData("600", 30)]
    public void TheInterval_ComesFromConfiguration_WithinSafeBounds(string? configured, int expectedMinutes)
    {
        var settings = new Dictionary<string, string?>();
        if (configured != null)
            settings[SignInSessionSetup.RecheckMinutesKey] = configured;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), SignInSessionSetup.RecheckInterval(configuration));
    }

    [Fact]
    public async Task ASignedOutAjaxCall_GetsA401_AndASignedOutPage_IsSentToLogin()
    {
        using var scope = app.Provider.CreateScope();
        var options = SignInSessionHarness.CookieOptions(scope.ServiceProvider);

        var ajax = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        ajax.Request.Headers["X-Requested-With"] = "XMLHttpRequest";
        ajax.Response.Body = new MemoryStream();
        await options.Events.RedirectToLogin(RedirectFor(ajax, options));

        var page = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        page.Request.Path = "/Dashboard/Index";
        await options.Events.RedirectToLogin(RedirectFor(page, options));

        Assert.Equal(StatusCodes.Status401Unauthorized, ajax.Response.StatusCode);
        Assert.Equal("/Identity/Account/Login?ReturnUrl=%2FDashboard%2FIndex", page.Response.Headers.Location.ToString());
    }

    private static RedirectContext<CookieAuthenticationOptions> RedirectFor(
        HttpContext http, CookieAuthenticationOptions options) =>
        new(http, SignInSessionHarness.Scheme, options, new AuthenticationProperties(), "/Identity/Account/Login");

    private Task ResetPasswordAsync(string userId) => app.ChangeAsync(userId, async (users, stored) =>
    {
        var token = await users.GeneratePasswordResetTokenAsync(stored);
        return await users.ResetPasswordAsync(stored, token, "New-Passw0rd!");
    });
}
