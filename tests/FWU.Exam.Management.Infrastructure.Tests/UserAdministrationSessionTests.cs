using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure.Data.Models;
using FWU.Exam.Management.Web.Controllers;
using FWU.Exam.Management.Web.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// What an administrator does on the Users pages must reach the affected user's browser
/// on that user's next request, not at the next periodic check.
/// </summary>
public sealed class UserAdministrationSessionTests : IDisposable
{
    private static readonly TimeSpan AMoment = TimeSpan.FromSeconds(10);

    private readonly SignInSessionHarness app = new();

    public void Dispose() => app.Dispose();

    [Fact]
    public async Task DisablingAUser_SignsThemOut_OnTheirNextRequest()
    {
        var admin = await app.CreateUserAsync("admin@example.com", Role.SuperAdmin);
        var officer = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        var cookie = await app.SignInAsync(officer.Id);

        app.Clock.Advance(AMoment);
        await AsAdminAsync(admin.Id, users => users.ToggleStatus(officer.Id));
        app.Clock.Advance(AMoment);

        Assert.Null((await app.RequestAsync(cookie)).Principal);
        Assert.Contains(app.AuditLog.Entries, e => e.ActivityType == ActivityTypes.UserStatusChanged);
    }

    [Fact]
    public async Task EnablingAUserAgain_DoesNotBringTheirOldSignInBack()
    {
        var admin = await app.CreateUserAsync("admin@example.com", Role.SuperAdmin);
        var officer = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        var oldCookie = await app.SignInAsync(officer.Id);

        await AsAdminAsync(admin.Id, users => users.ToggleStatus(officer.Id));
        await AsAdminAsync(admin.Id, users => users.ToggleStatus(officer.Id));

        // Long enough that only what is stored about the account can decide.
        app.Clock.Advance(TimeSpan.FromMinutes(30));
        var newCookie = await app.SignInAsync(officer.Id);
        app.Clock.Advance(SignInSessionHarness.Interval + AMoment);

        Assert.Null((await app.RequestAsync(oldCookie)).Principal);
        Assert.NotNull((await app.RequestAsync(newCookie)).Principal);
    }

    [Fact]
    public async Task RemovingARole_TakesItOutOfTheUsersSession_OnTheirNextRequest()
    {
        var admin = await app.CreateUserAsync("admin@example.com", Role.SuperAdmin);
        var second = await app.CreateUserAsync("second@example.com", Role.SuperAdmin, Role.CollegeAdmin);
        var cookie = await app.SignInAsync(second.Id);

        app.Clock.Advance(AMoment);
        await AsAdminAsync(admin.Id, users => users.AssignRoles(new AssignRolesViewModel
        {
            UserId = second.Id,
            Roles =
            [
                new RoleAssignmentItem { RoleName = Role.SuperAdmin, IsAssigned = false },
                new RoleAssignmentItem { RoleName = Role.CollegeAdmin, IsAssigned = true }
            ]
        }));
        app.Clock.Advance(AMoment);
        var request = await app.RequestAsync(cookie);

        Assert.NotNull(request.Principal);
        Assert.False(request.Principal.IsInRole(Role.SuperAdmin));
        Assert.True(request.Principal.IsInRole(Role.CollegeAdmin));
    }

    [Fact]
    public async Task ResettingAUsersPassword_SignsThemOut_OnTheirNextRequest()
    {
        var admin = await app.CreateUserAsync("admin@example.com", Role.SuperAdmin);
        var officer = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        var cookie = await app.SignInAsync(officer.Id);

        app.Clock.Advance(AMoment);
        await AsAdminAsync(admin.Id, users => users.ResetPassword(new UserResetPasswordPageViewModel
        {
            SelectedUser = new UserResetPasswordViewModel
            {
                UserId = officer.Id,
                NewPassword = "New-Passw0rd!",
                ConfirmPassword = "New-Passw0rd!"
            }
        }));
        app.Clock.Advance(AMoment);

        Assert.Null((await app.RequestAsync(cookie)).Principal);
        Assert.Contains(app.AuditLog.Entries, e => e.ActivityType == ActivityTypes.UserPasswordResetByAdmin);
    }

    [Fact]
    public async Task DeletingAUser_SignsThemOut_OnTheirNextRequest()
    {
        var admin = await app.CreateUserAsync("admin@example.com", Role.SuperAdmin);
        var officer = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        var cookie = await app.SignInAsync(officer.Id);

        app.Clock.Advance(AMoment);
        await AsAdminAsync(admin.Id, users => users.DeleteConfirmed(officer.Id));
        app.Clock.Advance(AMoment);

        Assert.Null((await app.RequestAsync(cookie)).Principal);
    }

    [Fact]
    public async Task DeletingAUserFromTheList_SignsThemOut_AndIsAudited()
    {
        var admin = await app.CreateUserAsync("admin@example.com", Role.SuperAdmin);
        var officer = await app.CreateUserAsync("officer@example.com", Role.CollegeAdmin);
        var cookie = await app.SignInAsync(officer.Id);

        app.Clock.Advance(AMoment);
        await AsAdminAsync(admin.Id, users => users.DeleteAjax(officer.Id));
        app.Clock.Advance(AMoment);

        Assert.Null((await app.RequestAsync(cookie)).Principal);
        Assert.Contains(app.AuditLog.Entries, e => e.ActivityType == ActivityTypes.UserDeleted && e.EntityId == officer.Id);
    }

    private async Task<IActionResult> AsAdminAsync(string adminId, Func<UserController, Task<IActionResult>> action)
    {
        using var scope = app.Provider.CreateScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<IUserContext>().SetUser(adminId, null, null, [], [Role.SuperAdmin]);

        // No request services on purpose: the controller then builds its redirects
        // without needing MVC's URL helper.
        var http = new DefaultHttpContext();
        using var controller = new UserController(
            services.GetRequiredService<UserManager<AppUser>>(),
            services.GetRequiredService<RoleManager<IdentityRole>>(),
            services.GetRequiredService<AppDbContext>(),
            env: null!,
            services.GetRequiredService<IUserContext>(),
            services.GetRequiredService<ITenantContext>(),
            services.GetRequiredService<IMemoryCache>(),
            services.GetRequiredService<IPermissionService>(),
            bulkUserCreationService: null!,
            services.GetRequiredService<IAuditLogWriter>(),
            services.GetRequiredService<IUserAccessChangeTracker>());
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        controller.TempData = new TempDataDictionary(http, new NoTempData());

        return await action(controller);
    }

    private sealed class NoTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}
