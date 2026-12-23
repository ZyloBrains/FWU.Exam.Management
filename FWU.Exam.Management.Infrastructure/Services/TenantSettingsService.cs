using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// The office settings (FWUEMIS GlobalSetting), one row per tenant. The tenant query filter
/// would hide another office's row from a super admin editing it, so rows are read with the
/// filter off and matched on TenantId here.
/// </summary>
public class TenantSettingsService(
    AppDbContext context,
    ITenantContext tenantContext,
    IUserContext userContext) : ITenantSettingsService
{
    public async Task<TenantSettingsDto> GetAsync(int? tenantId = null, CancellationToken cancellationToken = default)
    {
        var id = tenantId ?? tenantContext.TenantId;

        var row = await context.TenantSettings
            .AsNoTracking()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TenantId == id, cancellationToken);

        var tenantName = await context.Tenants
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(t => t.Id == id)
            .Select(t => t.Name)
            .FirstOrDefaultAsync(cancellationToken);

        return row == null
            ? new TenantSettingsDto { TenantId = id, TenantName = tenantName }
            : new TenantSettingsDto
            {
                TenantId = id,
                TenantName = tenantName,
                PrintNepaliNamesOnCertificates = row.PrintNepaliNamesOnCertificates,
                RequireDoubleEntryBeforePublish = row.RequireDoubleEntryBeforePublish,
                ShowSubjectNamesInLedger = row.ShowSubjectNamesInLedger,
                UpdatedByUsername = row.UpdatedByUsername,
                UpdatedDate = row.UpdatedDate
            };
    }

    public async Task<TenantSettingsDto> SaveAsync(TenantSettingsDto settings, string updatedBy, CancellationToken cancellationToken = default)
    {
        var id = settings.TenantId > 0 ? settings.TenantId : tenantContext.TenantId;

        // An office changes its own settings; only a super admin changes another office's.
        if (!userContext.IsSuperAdmin && id != tenantContext.TenantId)
            throw new UnauthorizedAccessException("You may change only your own office's settings.");

        var row = await context.TenantSettings
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TenantId == id, cancellationToken);

        if (row == null)
        {
            row = new TenantSetting { TenantId = id };
            context.TenantSettings.Add(row);
        }

        row.PrintNepaliNamesOnCertificates = settings.PrintNepaliNamesOnCertificates;
        row.RequireDoubleEntryBeforePublish = settings.RequireDoubleEntryBeforePublish;
        row.ShowSubjectNamesInLedger = settings.ShowSubjectNamesInLedger;
        row.UpdatedByUsername = updatedBy;
        row.UpdatedDate = DateTime.UtcNow;

        await context.SaveChangesAsync(cancellationToken);

        return await GetAsync(id, cancellationToken);
    }
}
