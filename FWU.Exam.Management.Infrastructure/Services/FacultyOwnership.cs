using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// A faculty belongs to one exam office (tenant), and a Standard office sees a college only
/// through a college-faculty link stored under that office. Each link keeps the office its
/// faculty had when the link was made. So when a faculty moves to another office, its links
/// must move with it, or the new office never sees the faculty's colleges. Editing a college
/// cannot repair that either: the link already exists, so nothing is added.
/// </summary>
public static class FacultyOwnership
{
    /// <summary>
    /// Points every college link of the faculty at <paramref name="tenantId"/>, then adds the
    /// semester instances the office's academic years now miss for the faculty's programs.
    /// Returns how many links moved.
    /// </summary>
    public static async Task<int> MoveCollegeLinksAsync(
        AppDbContext context, int facultyId, int tenantId, CancellationToken cancellationToken = default)
    {
        // A set-based update on purpose. The save interceptor keeps tracked rows in their
        // tenant, so that a posted form cannot move them; a faculty changing office is the one
        // case where these rows are meant to move, and only the super admin can do it.
        var moved = await context.CollegeFaculties
            .IgnoreQueryFilters()
            .Where(cf => cf.FacultyId == facultyId && cf.TenantId != tenantId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(cf => cf.TenantId, tenantId), cancellationToken);

        await SemesterInstanceGenerator.AddMissingAsync(context, tenantId, cancellationToken: cancellationToken);
        return moved;
    }
}
