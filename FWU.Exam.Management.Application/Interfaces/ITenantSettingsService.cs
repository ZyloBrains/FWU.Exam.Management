using FWU.Exam.Management.Application.DTOs;

namespace FWU.Exam.Management.Application.Interfaces;

/// <summary>
/// The office settings (FWUEMIS GlobalSetting), one set per tenant. Reads never fail: a tenant
/// without a row gets the defaults. Cached per request only.
/// </summary>
public interface ITenantSettingsService
{
    /// <summary>The settings of the given tenant, or of the current tenant when null.</summary>
    Task<TenantSettingsDto> GetAsync(int? tenantId = null, CancellationToken cancellationToken = default);

    Task<TenantSettingsDto> SaveAsync(TenantSettingsDto settings, string updatedBy, CancellationToken cancellationToken = default);
}
