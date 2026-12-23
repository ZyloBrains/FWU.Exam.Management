using FWU.Exam.Management.Domain.Interfaces;
using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Entities;

/// <summary>
/// The office's result and certificate settings (FWUEMIS <c>GlobalSetting</c>), one row per
/// tenant. A tenant without a row gets the defaults of this class.
/// </summary>
public class TenantSetting : ITenantScoped
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public virtual Tenant? Tenant { get; set; }

    /// <summary>
    /// FWUEMIS <c>StudentNameInNepali</c>, <c>CollegeNameInNepali</c>, <c>ProgramNameInNepali</c>,
    /// <c>SubjectNameInNepali</c>, <c>LevelNameInNepali</c>, <c>FacultyNameInNepali</c>,
    /// <c>DivisionInNepali</c>: print the Nepali names on certificates and transcripts where
    /// they are recorded.
    /// </summary>
    [Display(Name = "Print Nepali names on certificates")]
    public bool PrintNepaliNamesOnCertificates { get; set; }

    /// <summary>
    /// FWUEMIS <c>IsDoubleEntry</c>: a result may be published only when every theory and
    /// practical mark has been entered twice and both entries agree.
    /// </summary>
    [Display(Name = "Require double entry before publishing")]
    public bool RequireDoubleEntryBeforePublish { get; set; }

    /// <summary>FWUEMIS <c>IsDisplaySubjectNameInLedger</c>: the ledger shows subject names, not only codes.</summary>
    [Display(Name = "Show subject names in the ledger")]
    public bool ShowSubjectNamesInLedger { get; set; } = true;

    [MaxLength(100)]
    public string? UpdatedByUsername { get; set; }

    public DateTime? UpdatedDate { get; set; }
}
