using FWU.Exam.Management.Domain.Interfaces;
using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Entities.Exams;

/// <summary>
/// One convocation ceremony of the university (FWUEMIS <c>GraceList</c>): its ordinal number,
/// date and the graduates who received their degree at it (<see cref="ConvocationGraduate"/>).
/// The exam office builds the graduate list from the transcripts it has issued; each graduate
/// gets a grace number that runs from 1 within the convocation and is printed as
/// "grace number / convocation number", for example 1234/9.
/// </summary>
public class Convocation : ITenantScoped
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public virtual Tenant? Tenant { get; set; }

    /// <summary>The ordinal of the ceremony (FWUEMIS GraceListId): 1 for the first convocation, 9 for the ninth.</summary>
    [Range(1, int.MaxValue)]
    [Display(Name = "Convocation No.")]
    public int Number { get; set; }

    /// <summary>What the office calls it, for example "Ninth Convocation" (FWUEMIS GraceListName).</summary>
    [Required, MaxLength(100)]
    [Display(Name = "Name")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "Convocation Date")]
    public DateTime? ConvocationDate { get; set; }

    [MaxLength(20)]
    [Display(Name = "Convocation Date (BS)")]
    public string? ConvocationDateBs { get; set; }

    /// <summary>Transcripts issued in this window are the ones the graduate list is built from (FWUEMIS prGraceList).</summary>
    [Display(Name = "Transcripts Issued From")]
    public DateTime? TranscriptsFrom { get; set; }

    [Display(Name = "Transcripts Issued To")]
    public DateTime? TranscriptsTo { get; set; }

    [MaxLength(310)]
    [Display(Name = "Remarks")]
    public string? Remarks { get; set; }

    /// <summary>The highest grace number ever given out on this list. A removed graduate's number is never reissued, so the next number is one above this, not above the current maximum.</summary>
    [Display(Name = "Last Grace No.")]
    public int LastGraceNumber { get; set; }

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; }

    [MaxLength(100)]
    public string? CreatedByUsername { get; set; }

    /// <summary>FWUEMIS <c>GraceListId</c>, set by the Phase 6 import; null for convocations made here.</summary>
    public int? LegacyGraceListId { get; set; }

    public virtual ICollection<ConvocationGraduate> Graduates { get; set; } = [];
}
