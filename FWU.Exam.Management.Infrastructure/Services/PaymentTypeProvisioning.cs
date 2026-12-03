using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Payments;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// Adds the payment types a tenant needs when they are first needed, so a new exam office
/// works without a seeder or a super admin creating them by hand. Configuring a gateway adds
/// that gateway's type, active, so students are offered it. A payment record whose method has
/// no type yet (a fee waiver, say) gets one that is inactive: it records the payment and is
/// never offered as a way to pay.
/// </summary>
public static class PaymentTypeProvisioning
{
    /// <summary>The name given to a payment type the system adds for a provider.</summary>
    public static string DisplayName(string provider) => provider switch
    {
        PaymentProviders.Esewa => "eSewa",
        PaymentProviders.Khalti => "Khalti",
        PaymentProviders.Waiver => "Fee Waiver",
        _ => provider
    };

    /// <summary>
    /// The tenant's payment type for <paramref name="provider"/> (one of <see cref="PaymentProviders"/>),
    /// active or not. When the tenant has none, one is added, active only when
    /// <paramref name="activeWhenAdded"/> is set. An existing type is never reactivated: an
    /// office that switched a gateway off keeps it off.
    /// </summary>
    public static async Task<(PaymentType Type, bool Added)> EnsureAsync(
        AppDbContext context, int tenantId, string provider, bool activeWhenAdded,
        CancellationToken cancellationToken = default)
    {
        var tenantTypes = await context.Set<PaymentType>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(pt => pt.TenantId == tenantId)
            .ToListAsync(cancellationToken);

        var existing = tenantTypes
            .Where(pt => PaymentProviders.Normalize(pt.PaymentTypeName) == provider)
            .OrderByDescending(pt => pt.IsActive)
            .ThenBy(pt => pt.Id)
            .FirstOrDefault();
        if (existing != null)
            return (existing, false);

        var added = new PaymentType
        {
            TenantId = tenantId,
            PaymentTypeName = DisplayName(provider),
            IsActive = activeWhenAdded
        };
        context.Set<PaymentType>().Add(added);
        await context.SaveChangesAsync(cancellationToken);
        return (added, true);
    }
}
