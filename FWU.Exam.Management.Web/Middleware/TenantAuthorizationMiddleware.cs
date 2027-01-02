using System.Security.Claims;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace FWU.Exam.Management.Web.Middleware;

/// <summary>
/// Runs after authentication and prevents an authenticated user from switching
/// tenant context through the URL or the client-controlled tenant_code cookie.
/// TenantResolutionMiddleware still owns URL rewriting; this middleware only
/// checks that the resolved tenant is one the signed-in user actually belongs to.
/// </summary>
public class TenantAuthorizationMiddleware(RequestDelegate next)
{
    private static readonly string[] _staticExtensions =
        [".css", ".js", ".png", ".jpg", ".jpeg", ".gif", ".svg", ".ico", ".woff", ".woff2", ".ttf", ".eot"];

    // A fixed lifetime, not a sliding one: a sliding entry never expires while the user
    // keeps working, so a removed role or a changed faculty would never take effect.
    private static readonly TimeSpan _cacheDuration = TimeSpan.FromMinutes(5);
    private static readonly MemoryCacheEntryOptions _cacheOptions = new()
    {
        AbsoluteExpirationRelativeToNow = _cacheDuration,
        Priority = CacheItemPriority.Normal
    };

    public async Task InvokeAsync(
        HttpContext context,
        AppDbContext dbContext,
        IMemoryCache cache,
        ITenantContext tenantContext)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await next(context);
            return;
        }

        var path = context.Request.Path.Value ?? string.Empty;
        if (IsExemptPath(context, path))
        {
            await next(context);
            return;
        }

        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var cacheKey = CacheKeys.TenantAuthorization(userId);
        if (!cache.TryGetValue(cacheKey, out AllowedTenants? allowed) || allowed == null)
        {
            allowed = await LoadAllowedTenantsAsync(dbContext, userId);
            cache.Set(cacheKey, allowed, _cacheOptions);
        }

        // Super admins may switch tenants by design. Everyone else is bound to
        // the tenant(s) resolved from their faculty/college/central assignment.
        if (allowed.IsSuperAdmin)
        {
            await next(context);
            return;
        }

        var requestedTenant = tenantContext.TenantCode ?? string.Empty;
        if (allowed.Codes.Contains(requestedTenant))
        {
            await next(context);
            return;
        }

        if (HttpMethods.IsGet(context.Request.Method))
        {
            var targetTenant = allowed.Codes.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (targetTenant != null)
            {
                ClearTenantCookie(context);
                var target = $"/tenant/{Uri.EscapeDataString(targetTenant)}{context.Request.Path}{context.Request.QueryString}";
                context.Response.Redirect(target);
                return;
            }
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
    }

    private static async Task<AllowedTenants> LoadAllowedTenantsAsync(AppDbContext dbContext, string userId)
    {
        var user = await dbContext.Users
            .AsNoTracking()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Id == userId);

        if (user == null)
            return new AllowedTenants(false, []);

        var roleIds = await dbContext.Set<IdentityUserRole<string>>()
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(ur => ur.UserId == userId)
            .Select(ur => ur.RoleId)
            .ToListAsync();

        var roles = await dbContext.Set<IdentityRole>()
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(r => roleIds.Contains(r.Id))
            .Select(r => r.Name)
            .ToListAsync();

        if (roles.Any(r => string.Equals(r, Role.SuperAdmin, StringComparison.Ordinal)))
            return new AllowedTenants(true, []);

        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (user.FacultyId.HasValue)
        {
            var facultyCode = await dbContext.Faculties
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(f => f.Id == user.FacultyId.Value
                         && f.Tenant != null
                         && f.Tenant.IsActive)
                .Select(f => f.Tenant!.OfficeCode)
                .FirstOrDefaultAsync();

            if (!string.IsNullOrWhiteSpace(facultyCode))
                codes.Add(facultyCode);
        }

        if (user.CollegeId.HasValue)
        {
            var collegeCodes = await dbContext.Set<CollegeFaculty>()
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(cf => cf.CollegeId == user.CollegeId.Value
                          && cf.Faculty != null
                          && cf.Faculty.Tenant != null
                          && cf.Faculty.Tenant.IsActive)
                .Select(cf => cf.Faculty!.Tenant!.OfficeCode)
                .Distinct()
                .ToListAsync();

            foreach (var code in collegeCodes)
            {
                if (!string.IsNullOrWhiteSpace(code))
                    codes.Add(code);
            }
        }

        if (codes.Count == 0)
        {
            var centralCode = await dbContext.Tenants
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(t => t.TenantType == TenantType.Central && t.IsActive)
                .Select(t => t.OfficeCode)
                .FirstOrDefaultAsync();

            if (!string.IsNullOrWhiteSpace(centralCode))
                codes.Add(centralCode);
        }

        return new AllowedTenants(false, codes);
    }

    private static void ClearTenantCookie(HttpContext context)
    {
        context.Response.Cookies.Delete("tenant_code", new CookieOptions
        {
            Path = "/",
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax
        });
    }

    private static bool IsExemptPath(HttpContext context, string path)
    {
        if (path.StartsWith("/identity/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/home/error", StringComparison.OrdinalIgnoreCase))
            return true;

        // Readiness audit (SEC-1): this exemption used to apply to every URL that ends in a
        // static file extension, which let a user open another office's pages.
        // A static file needs no tenant check. A URL that only ends like one does:
        // the conventional route takes any last segment as {id}, so
        // /Core/Notices/Index/x.js is a controller action, not a file. Routing has
        // already matched the endpoint here, so anything that resolved to an action
        // or a Razor page is checked like every other request.
        return HasStaticExtension(path) && !IsApplicationEndpoint(context);
    }

    // Readiness audit (SEC-1): the two tests that IsExemptPath above combines.
    private static bool HasStaticExtension(string path) =>
        _staticExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    private static bool IsApplicationEndpoint(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor>() != null;

    private sealed record AllowedTenants(bool IsSuperAdmin, HashSet<string> Codes);
}
