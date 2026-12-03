using System.Security.Claims;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure.Data.Models;
using FWU.Exam.Management.Infrastructure.Services.Permissions;
using FWU.Exam.Management.Web.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// The app's sign-in set-up on an in-memory database, with a clock the test moves.
/// It plays the part of the cookie handler: <see cref="SignInAsync"/> builds the cookie a
/// browser would hold, and <see cref="RequestAsync"/> runs the check the handler runs on
/// every request that carries it.
/// </summary>
internal sealed class SignInSessionHarness : IDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(SignInSessionSetup.DefaultRecheckMinutes);

    private readonly SqliteConnection connection = new("DataSource=:memory:;Foreign Keys=False");

    public SignInSessionHarness()
    {
        connection.Open();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(connection));
        services.AddMemoryCache(o => o.Clock = new TestCacheClock(Clock));
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddScoped<IUserContext>(_ => new TestUserContext());
        services.AddScoped<ITenantContext>(_ => TestTenantContext.Standard());
        services.AddSingleton<IAuditLogWriter>(AuditLog);
        services.AddScoped<IPermissionService, PermissionService>();

        // What AddDefaultIdentity sets up in the app, without its Razor pages.
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.AddIdentityCore<AppUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();

        // The app's own set-up, as EntryPoint calls it.
        services.AddSignInSessionChecks(new ConfigurationBuilder().Build(), isDevelopment: true);
        services.Configure<SecurityStampValidatorOptions>(o => o.TimeProvider = Clock);

        Provider = services.BuildServiceProvider();
        using var scope = Provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
    }

    public TestClock Clock { get; } = new(Start);
    public TestAuditLogWriter AuditLog { get; } = new();
    public ServiceProvider Provider { get; }

    public async Task<AppUser> CreateUserAsync(string email, params string[] roles)
    {
        using var scope = Provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        var user = new AppUser { UserName = email, Email = email, FullName = "Test User", IsActive = true };
        AssertSucceeded(await users.CreateAsync(user, "Old-Passw0rd!"));
        foreach (var role in roles)
        {
            if (!await roleManager.RoleExistsAsync(role))
                AssertSucceeded(await roleManager.CreateAsync(new IdentityRole(role)));
            AssertSucceeded(await users.AddToRoleAsync(user, role));
        }

        return user;
    }

    /// <summary>Runs a change against the stored account, the way an admin page would.</summary>
    public async Task ChangeAsync(string userId, Func<UserManager<AppUser>, AppUser, Task<IdentityResult>> change)
    {
        using var scope = Provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await users.FindByIdAsync(userId);
        Assert.NotNull(user);
        AssertSucceeded(await change(users, user));
    }

    public async Task RecordChangeAsync(string userId)
    {
        using var scope = Provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IUserAccessChangeTracker>().RecordChangeAsync(userId);
    }

    /// <summary>The cookie a browser gets when the user signs in now.</summary>
    public async Task<BrowserCookie> SignInAsync(string userId)
    {
        using var scope = Provider.CreateScope();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<AppUser>>();
        var user = await signIn.UserManager.FindByIdAsync(userId);
        Assert.NotNull(user);
        return new BrowserCookie(await signIn.CreateUserPrincipalAsync(user), Clock.GetUtcNow());
    }

    /// <summary>What the cookie handler does with the browser's cookie on a request made now.</summary>
    public async Task<CookieValidatePrincipalContext> RequestAsync(BrowserCookie cookie)
    {
        using var scope = Provider.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = http;

        var options = CookieOptions(scope.ServiceProvider);
        var ticket = new AuthenticationTicket(
            cookie.Principal,
            new AuthenticationProperties { IssuedUtc = cookie.IssuedUtc, ExpiresUtc = cookie.IssuedUtc.AddDays(14) },
            Scheme.Name);

        var context = new CookieValidatePrincipalContext(http, Scheme, options, ticket);
        await options.Events.ValidatePrincipal(context);
        return context;
    }

    public static AuthenticationScheme Scheme { get; } =
        new(IdentityConstants.ApplicationScheme, null, typeof(CookieAuthenticationHandler));

    public static CookieAuthenticationOptions CookieOptions(IServiceProvider services) => services
        .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
        .Get(IdentityConstants.ApplicationScheme);

    public void Dispose()
    {
        Provider.Dispose();
        connection.Dispose();
    }

    private static void AssertSucceeded(IdentityResult result) =>
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));
}

internal sealed record BrowserCookie(ClaimsPrincipal Principal, DateTimeOffset IssuedUtc);

internal sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset now = start;

    public override DateTimeOffset GetUtcNow() => now;

    public void Advance(TimeSpan by) => now += by;
}

/// <summary>Makes a memory cache expire its entries by a <see cref="TestClock"/>.</summary>
internal sealed class TestCacheClock(TestClock clock) : Microsoft.Extensions.Internal.ISystemClock
{
    public DateTimeOffset UtcNow => clock.GetUtcNow();
}
