using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace FWU.Exam.Management.Infrastructure.Interceptor;

public class TenantSaveChangesInterceptor(ITenantContext tenantContext, ILogger<TenantSaveChangesInterceptor> logger) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        SetTenantId(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        SetTenantId(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void SetTenantId(DbContext? context)
    {
        if (context == null) return;
        if (tenantContext.TenantId <= 0) return;
        var entries = context.ChangeTracker.Entries()
            .Where(e => e.Entity is ITenantScoped && e.State is EntityState.Added or EntityState.Modified)
            .Where(e => e.Entity is not Faculty)
            .ToList();
        foreach (var entry in entries)
        {
            if (entry.State == EntityState.Modified)
            {
                KeepStoredTenant(entry);
                continue;
            }

            var currentValue = entry.Property("TenantId").CurrentValue;
            if (currentValue is int id && id != 0) continue;
            entry.Property("TenantId").CurrentValue = tenantContext.TenantId;
            // Readiness audit (PERF-12): Debug, not Information. One line per saved row was
            // too much for the log during imports.
            logger.LogDebug("TenantId {TenantId} set for {EntityType}", tenantContext.TenantId, entry.Entity.GetType().Name);
        }
    }

    /// <summary>
    /// A row never moves between tenants. Update() on a form-bound entity flags every
    /// column as changed, TenantId included, and a form can post any TenantId it likes,
    /// so the column is always left out of the UPDATE and a changed value is put back.
    /// </summary>
    private void KeepStoredTenant(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry)
    {
        var tenantId = entry.Property("TenantId");
        if (!tenantId.IsModified) return;

        if (!Equals(tenantId.OriginalValue, tenantId.CurrentValue))
        {
            logger.LogWarning(
                "Ignored an attempt to change TenantId from {StoredTenantId} to {RequestedTenantId} on {EntityType}.",
                tenantId.OriginalValue, tenantId.CurrentValue, entry.Entity.GetType().Name);
            tenantId.CurrentValue = tenantId.OriginalValue;
        }

        tenantId.IsModified = false;
    }
}
