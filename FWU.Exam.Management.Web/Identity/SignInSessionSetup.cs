using FWU.Exam.Management.Application.Interfaces;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace FWU.Exam.Management.Web.Identity;

/// <summary>
/// The sign-in cookie, and the checks that keep a signed-in browser in step with its
/// account. Call after AddDefaultIdentity.
/// </summary>
public static class SignInSessionSetup
{
    /// <summary>
    /// Minutes between re-checks of a signed-in browser against its account. Changes made
    /// on the user administration pages do not wait for it (see
    /// <see cref="UserAccessChangeTracker"/>); it bounds everything else: other servers,
    /// a restart, and changes made directly in the database.
    /// </summary>
    public const string RecheckMinutesKey = "Security:SessionRecheckMinutes";

    public const int DefaultRecheckMinutes = 2;

    public static IServiceCollection AddSignInSessionChecks(
        this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        services.ConfigureApplicationCookie(options => ConfigureCookie(options, isDevelopment));

        var recheckInterval = RecheckInterval(configuration);
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = recheckInterval);

        services.AddScoped<IUserAccessChangeTracker, UserAccessChangeTracker>();
        services.AddScoped<ISecurityStampValidator, ActiveUserSecurityStampValidator>();
        return services;
    }

    public static TimeSpan RecheckInterval(IConfiguration configuration)
    {
        var minutes = configuration.GetValue<int?>(RecheckMinutesKey) ?? DefaultRecheckMinutes;
        return TimeSpan.FromMinutes(Math.Clamp(minutes, 1, 30));
    }

    public static void ConfigureCookie(CookieAuthenticationOptions options, bool isDevelopment)
    {
        // Explicit path is required: tenant routes set Request.PathBase, and
        // without this SignOut deletes the cookie at /tenant/{code} while
        // login sets it at /, leaving the session authenticated after logout.
        options.Cookie.Path = "/";
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = isDevelopment ? CookieSecurePolicy.None : CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
        options.SlidingExpiration = true;

        // Set these two on the events object Identity created. Do not assign a new
        // object: Identity's one carries OnValidatePrincipal, the check that ends a
        // session when the account changes. Replacing it switches that check off.
        options.Events.OnRedirectToLogin = RedirectToLoginAsync;
        options.Events.OnRedirectToAccessDenied = RedirectToAccessDeniedAsync;
    }

    private static async Task RedirectToLoginAsync(RedirectContext<CookieAuthenticationOptions> ctx)
    {
        if (IsAjaxRequest(ctx.HttpContext.Request))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsJsonAsync(new { error = "Authentication required." });
            return;
        }

        var currentPath = ctx.Request.Path.Value ?? "";
        if (currentPath.StartsWith("/Identity/Account/Login", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var returnUrl = ctx.HttpContext.Items["OriginalPath"] as string ?? ctx.Request.Path;
        ctx.Response.Redirect($"/Identity/Account/Login?ReturnUrl={Uri.EscapeDataString(returnUrl!)}");
    }

    private static async Task RedirectToAccessDeniedAsync(RedirectContext<CookieAuthenticationOptions> ctx)
    {
        if (IsAjaxRequest(ctx.HttpContext.Request))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsJsonAsync(new { error = "Access denied. You do not have permission to perform this action." });
            return;
        }

        var currentPath = ctx.Request.Path.Value ?? "";
        if (currentPath.StartsWith("/Identity/Account/AccessDenied", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var returnUrl = ctx.HttpContext.Items["OriginalPath"] as string ?? ctx.Request.Path;
        ctx.Response.Redirect($"/Identity/Account/AccessDenied?ReturnUrl={Uri.EscapeDataString(returnUrl!)}");
    }

    private static bool IsAjaxRequest(HttpRequest request)
    {
        return string.Equals(request.Headers["X-Requested-With"], "XMLHttpRequest",
            StringComparison.OrdinalIgnoreCase)
            || string.Equals(request.ContentType, "application/json", StringComparison.OrdinalIgnoreCase);
    }
}
