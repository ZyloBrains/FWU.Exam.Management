namespace FWU.Exam.Management.Application.DTOs;

/// <summary>The office settings as edited on the Office Settings page; defaults match <c>TenantSetting</c>.</summary>
public class TenantSettingsDto
{
    public int TenantId { get; set; }
    public string? TenantName { get; set; }
    public bool PrintNepaliNamesOnCertificates { get; set; }
    public bool RequireDoubleEntryBeforePublish { get; set; }
    public bool ShowSubjectNamesInLedger { get; set; } = true;
    public string? UpdatedByUsername { get; set; }
    public DateTime? UpdatedDate { get; set; }
}
