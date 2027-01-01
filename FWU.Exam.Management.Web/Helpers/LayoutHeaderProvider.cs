using System.Security.Claims;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace FWU.Exam.Management.Web.Helpers;

// Readiness audit (PERF-5): new file. It replaces the database queries that _Layout.cshtml
// ran on every page.
/// <summary>
/// What the page header and the sidebar show about the signed-in user and their office.
/// </summary>
/// <param name="IsSignedIn">True when the request has a signed-in user whose account still exists.</param>
/// <param name="DisplayName">The office (or faculty office) name shown as the page heading.</param>
/// <param name="UserDisplayName">The person's name shown beside the avatar.</param>
/// <param name="OrgName">The office code or faculty name shown after the role.</param>
/// <param name="SidebarLogoPath">App-relative path of the sidebar logo.</param>
public sealed record LayoutHeader(bool IsSignedIn, string DisplayName, string UserDisplayName, string OrgName, string SidebarLogoPath);

public interface ILayoutHeaderProvider
{
    Task<LayoutHeader> GetAsync(ClaimsPrincipal principal, string? tenantCode);
}

/// <summary>
/// Builds the header for _Layout.cshtml. The layout used to run these lookups itself on
/// every page: the user row, the student's name, the tenant, the faculty and the faculty's
/// tenant, four to five queries before the page's own work. The answer changes rarely, so
/// it is kept per user and office for a short, fixed time; an edited name, logo or office
/// title shows up within that time.
/// </summary>
public sealed class LayoutHeaderProvider(AppDbContext dbContext, IUserContext currentUser, IMemoryCache cache) : ILayoutHeaderProvider
{
    public const string DefaultLogoPath = "~/images/oce.png";

    // Fixed, not sliding: a sliding entry would never expire for someone who keeps working.
    private static readonly TimeSpan _lifetime = TimeSpan.FromMinutes(2);

    public static string CacheKey(string? userId, string? tenantCode) => $"layout_header:{userId ?? "-"}:{tenantCode ?? "-"}";

    public async Task<LayoutHeader> GetAsync(ClaimsPrincipal principal, string? tenantCode)
    {
        var userId = principal.Identity?.IsAuthenticated == true
            ? principal.FindFirstValue(ClaimTypes.NameIdentifier)
            : null;

        var key = CacheKey(userId, tenantCode);
        if (cache.TryGetValue(key, out LayoutHeader? header) && header != null)
            return header;

        header = await LoadAsync(userId, tenantCode);
        cache.Set(key, header, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = _lifetime });
        return header;
    }

    private async Task<LayoutHeader> LoadAsync(string? userId, string? tenantCode)
    {
        var user = userId == null
            ? null
            : await dbContext.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new { u.Id, u.UserName, u.Email, u.FullName, u.FacultyId })
                .FirstOrDefaultAsync();

        var displayName = user != null ? (user.UserName ?? user.Email ?? "User") : "Guest";

        string? studentFullName = null;
        // Admins have no student record, so the student tables are not searched for them.
        if (user != null && !currentUser.IsSuperAdmin && !currentUser.IsFacultyAdmin && !currentUser.IsCollegeAdmin)
        {
            var admission = await dbContext.Set<StudentAdmission>()
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(sa => sa.AppUserId == user.Id)
                .Select(sa => new { sa.FirstName, sa.MiddleName, sa.LastName })
                .FirstOrDefaultAsync();
            if (admission != null)
            {
                studentFullName = admission.FirstName
                    + (admission.MiddleName != null ? " " + admission.MiddleName : "")
                    + " " + admission.LastName;
            }
            else
            {
                var registration = await dbContext.Set<StudentRegistration>()
                    .AsNoTracking()
                    .IgnoreQueryFilters()
                    .Where(s =>
                        (s.RegistrationNumber != null && s.RegistrationNumber == user.UserName)
                        || (s.Email != null && s.Email == user.Email))
                    .Select(s => new { s.FirstName, s.MiddleName, s.LastName })
                    .FirstOrDefaultAsync();
                if (registration != null)
                {
                    studentFullName = registration.FirstName
                        + (registration.MiddleName != null ? " " + registration.MiddleName : "")
                        + " " + registration.LastName;
                }
            }
        }

        var userDisplayName = user != null
            ? (studentFullName ?? user.FullName ?? user.UserName ?? user.Email ?? "User")
            : "Guest";
        var sidebarLogoPath = DefaultLogoPath;
        var orgName = "";

        if (!string.IsNullOrEmpty(tenantCode))
        {
            var tenant = await dbContext.Set<Tenant>()
                .AsNoTracking()
                .Where(t => t.OfficeCode == tenantCode)
                .Select(t => new { t.Name, t.OfficeCode, t.BannerImagePath })
                .FirstOrDefaultAsync();
            if (tenant != null)
            {
                displayName = tenant.Name;
                orgName = tenant.OfficeCode;
                if (!string.IsNullOrWhiteSpace(tenant.BannerImagePath))
                    sidebarLogoPath = tenant.BannerImagePath;
            }
        }

        if (user?.FacultyId != null)
        {
            var facultyId = user.FacultyId.Value;
            var faculty = await dbContext.Faculties
                .AsNoTracking()
                .Where(f => f.Id == facultyId)
                .Select(f => new { f.Name, f.TenantId, f.LogoPath })
                .FirstOrDefaultAsync();
            if (faculty != null)
            {
                orgName = faculty.Name;
                displayName = faculty.TenantId is int facultyTenantId
                    ? (await dbContext.Set<Tenant>()
                          .AsNoTracking()
                          .Where(t => t.Id == facultyTenantId)
                          .Select(t => t.Name)
                          .FirstOrDefaultAsync())
                      ?? faculty.Name
                    : faculty.Name;
                if (!string.IsNullOrWhiteSpace(faculty.LogoPath))
                    sidebarLogoPath = faculty.LogoPath;
            }
        }

        return new LayoutHeader(user != null, displayName, userDisplayName, orgName, sidebarLogoPath);
    }
}
