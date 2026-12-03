using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Data;

/// <summary>
/// A student's login name is usually their registration number. Numbers are unique within
/// a tenant (a database index), not across tenants, and login accounts are not scoped to a
/// tenant. So when two registrations, in whichever tenants, carry the same number, an
/// account of that name is bound to neither: it may be the other student's. This check
/// says nothing about accounts named after an email; those are handled where accounts are
/// created and linked.
/// </summary>
public static class RegistrationNumberOwnership
{
    /// <summary>
    /// True when a registration other than <paramref name="registrationId"/>, in any tenant,
    /// carries <paramref name="registrationNumber"/>. Letter case is ignored, as it is in
    /// login names.
    /// </summary>
    public static async Task<bool> IsHeldByAnotherRegistrationAsync(AppDbContext context, string? registrationNumber, int registrationId)
    {
        if (string.IsNullOrWhiteSpace(registrationNumber))
            return false;

        var wanted = registrationNumber.ToUpperInvariant();
        return await context.StudentRegistrations
            .IgnoreQueryFilters()
            .AnyAsync(r => r.Id != registrationId
                           && r.RegistrationNumber != null
                           && r.RegistrationNumber.ToUpper() == wanted);
    }
}
