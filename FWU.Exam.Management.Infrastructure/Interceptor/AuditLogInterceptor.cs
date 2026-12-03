using System.Text.Json;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Domain.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging;

namespace FWU.Exam.Management.Infrastructure.Interceptor;

public class AuditLogInterceptor(
    IAuditUserProvider userProvider,
    ITenantContext tenantContext,
    IUserContext userContext,
    ILogger<AuditLogInterceptor> logger) : SaveChangesInterceptor
{
    private const int BulkSummarizeThreshold = 50;
    private const int BulkSampleSize = 5;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        CaptureChanges(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        CaptureChanges(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void CaptureChanges(DbContext? context)
    {
        if (context == null) return;

        var tenantId = tenantContext.TenantId;
        if (tenantId <= 0) return;

        var entries = context.ChangeTracker.Entries()
            .Where(e => e.Entity is not AuditLog && e.Entity is not Tenant && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);

        var userName = userProvider.GetCurrentUserName() ?? "System";
        var userId = userContext.UserId;
        var now = DateTime.UtcNow;
        var auditLogs = new List<AuditLog>();

        foreach (var group in entries.GroupBy(e => new { Name = e.Metadata.ShortName(), e.State }))
        {
            var entityName = group.Key.Name;

            // Sign-in tokens and message logs hold nothing but secrets and message text.
            if (AuditRedaction.IsSkippedEntity(entityName))
                continue;
            var action = group.Key.State switch
            {
                EntityState.Added => "Created",
                EntityState.Modified => "Updated",
                EntityState.Deleted => "Deleted",
                _ => "Unknown"
            };

            var groupEntries = group.ToList();

            // Bulk operations (bulk marks save, Excel import, bulk user creation, ...) would
            // otherwise produce one row per entity. Collapse them into a single summary row.
            if (groupEntries.Count > BulkSummarizeThreshold)
            {
                var sample = groupEntries
                    .Take(BulkSampleSize)
                    .SelectMany(entry => GetChanges(entry))
                    .ToList();

                auditLogs.Add(new AuditLog
                {
                    TenantId = tenantId,
                    Kind = AuditLogKinds.DataChange,
                    EntityName = entityName,
                    Action = action,
                    UserName = userName,
                    UserId = userId,
                    Timestamp = now,
                    RowCount = groupEntries.Count,
                    Description = $"Bulk {action.ToLowerInvariant()} of {groupEntries.Count} {entityName} row(s)",
                    ChangesJson = sample.Count > 0 ? JsonSerializer.Serialize(sample, JsonOptions) : null
                });
                continue;
            }

            foreach (var entry in groupEntries)
            {
                var changes = GetChanges(entry);
                if (entry.State == EntityState.Added && changes.Count == 0)
                    continue;

                auditLogs.Add(new AuditLog
                {
                    TenantId = tenantId,
                    Kind = AuditLogKinds.DataChange,
                    EntityName = entityName,
                    EntityId = GetPrimaryKeyValue(entry),
                    Action = action,
                    UserName = userName,
                    UserId = userId,
                    Timestamp = now,
                    ChangesJson = changes.Count > 0 ? JsonSerializer.Serialize(changes, JsonOptions) : null
                });
            }
        }

        if (auditLogs.Count > 0)
        {
            context.Set<AuditLog>().AddRange(auditLogs);
            logger.LogInformation("Captured {Count} audit log entries", auditLogs.Count);
        }
    }

    private static List<Dictionary<string, object?>> GetChanges(EntityEntry entry)
    {
        var changes = new List<Dictionary<string, object?>>();

        var properties = entry.Properties.Where(p =>
            p.Metadata is IProperty prop &&
            prop.Name != "TenantId" &&
            !IsShadowProperty(p.Metadata));

        switch (entry.State)
        {
            case EntityState.Added:
                foreach (var prop in properties)
                {
                    if (prop.CurrentValue == null && prop.Metadata.IsNullable) continue;
                    if (prop.CurrentValue is string s && string.IsNullOrEmpty(s)) continue;
                    changes.Add(new Dictionary<string, object?>
                    {
                        ["field"] = prop.Metadata.Name,
                        ["old"] = null,
                        ["new"] = Recorded(prop.Metadata.Name, prop.CurrentValue)
                    });
                }
                break;

            case EntityState.Modified:
                foreach (var prop in properties)
                {
                    if (Equals(prop.OriginalValue, prop.CurrentValue)) continue;
                    changes.Add(new Dictionary<string, object?>
                    {
                        ["field"] = prop.Metadata.Name,
                        ["old"] = Recorded(prop.Metadata.Name, prop.OriginalValue),
                        ["new"] = Recorded(prop.Metadata.Name, prop.CurrentValue)
                    });
                }
                break;

            case EntityState.Deleted:
                foreach (var prop in properties)
                {
                    if (prop.OriginalValue == null) continue;
                    changes.Add(new Dictionary<string, object?>
                    {
                        ["field"] = prop.Metadata.Name,
                        ["old"] = Recorded(prop.Metadata.Name, prop.OriginalValue),
                        ["new"] = null
                    });
                }
                break;
        }

        return changes;
    }

    private static string GetPrimaryKeyValue(EntityEntry entry)
    {
        var key = entry.Properties.FirstOrDefault(p => p.Metadata.IsPrimaryKey());
        return key?.CurrentValue?.ToString() ?? "";
    }

    private static bool IsShadowProperty(IPropertyBase property)
    {
        return string.IsNullOrEmpty(property.GetFieldName());
    }

    // A password hash, security stamp or gateway key is recorded as changed, never as a value.
    private static object? Recorded(string fieldName, object? value) =>
        AuditRedaction.Redact(fieldName, FormatValue(value));

    private static object? FormatValue(object? value)
    {
        return value switch
        {
            DateTime dt => dt.ToString("yyyy-MM-dd HH:mm:ss"),
            DateOnly d => d.ToString("yyyy-MM-dd"),
            TimeOnly t => t.ToString("HH:mm:ss"),
            byte[] bytes => $"[bytes:{bytes.Length}]",
            _ => value
        };
    }
}
