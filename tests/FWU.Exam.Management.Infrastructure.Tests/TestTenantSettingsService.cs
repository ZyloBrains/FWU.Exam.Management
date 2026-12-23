using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Office settings for service tests: every tenant gets the settings given to the constructor
/// (the defaults when none). Nothing is read or written.
/// </summary>
public sealed class TestTenantSettingsService(TenantSettingsDto? settings = null) : ITenantSettingsService
{
    private TenantSettingsDto _settings = settings ?? new TenantSettingsDto();

    public Task<TenantSettingsDto> GetAsync(int? tenantId = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(new TenantSettingsDto
        {
            TenantId = tenantId ?? _settings.TenantId,
            TenantName = _settings.TenantName,
            PrintNepaliNamesOnCertificates = _settings.PrintNepaliNamesOnCertificates,
            RequireDoubleEntryBeforePublish = _settings.RequireDoubleEntryBeforePublish,
            ShowSubjectNamesInLedger = _settings.ShowSubjectNamesInLedger,
            UpdatedByUsername = _settings.UpdatedByUsername,
            UpdatedDate = _settings.UpdatedDate
        });

    public Task<TenantSettingsDto> SaveAsync(TenantSettingsDto settings, string updatedBy, CancellationToken cancellationToken = default)
    {
        _settings = settings;
        _settings.UpdatedByUsername = updatedBy;
        _settings.UpdatedDate = DateTime.UtcNow;
        return Task.FromResult(_settings);
    }
}
