using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Interfaces;
using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Entities.Exams;

/// <summary>
/// One graduate on a convocation list (FWUEMIS <c>GraceListDetail</c>): the student, the
/// transcript the entry was built from, and what the list printed about them (registration
/// number, pass year and symbol, CGPA, division, thesis subject). The printed values are kept
/// as they stood when the list was made, as the certificate register does.
/// </summary>
public class ConvocationGraduate : ITenantScoped
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public virtual Tenant? Tenant { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Convocation")]
    public int ConvocationId { get; set; }
    public virtual Convocation? Convocation { get; set; }

    /// <summary>The graduate's serial within the convocation (FWUEMIS GraceNo before the slash); printed as "number / convocation number".</summary>
    [Range(1, int.MaxValue)]
    [Display(Name = "Grace No.")]
    public int GraceNumber { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Student")]
    public int StudentRegistrationId { get; set; }
    public virtual StudentRegistration? StudentRegistration { get; set; }

    [Display(Name = "Admission")]
    public int? StudentAdmissionId { get; set; }
    public virtual StudentAdmission? StudentAdmission { get; set; }

    [Display(Name = "Program")]
    public int? ProgramId { get; set; }
    public virtual Program? Program { get; set; }

    /// <summary>The transcript the entry was built from, when the register has it.</summary>
    [Display(Name = "Transcript")]
    public int? IssuedDocumentId { get; set; }
    public virtual IssuedDocument? IssuedDocument { get; set; }

    [MaxLength(50)]
    [Display(Name = "Registration No.")]
    public string? RegistrationNumber { get; set; }

    [Required, MaxLength(200)]
    [Display(Name = "Name")]
    public string StudentName { get; set; } = string.Empty;

    [MaxLength(200)]
    [Display(Name = "Name (Nepali)")]
    public string? StudentNameNepali { get; set; }

    /// <summary>The year the student passed the final exam, as printed (FWUEMIS PassYear).</summary>
    [MaxLength(20)]
    [Display(Name = "Pass Year")]
    public string? PassYear { get; set; }

    /// <summary>The symbol number of the final exam, as printed (FWUEMIS PassSymbolNo).</summary>
    [MaxLength(20)]
    [Display(Name = "Pass Symbol No.")]
    public string? PassSymbolNumber { get; set; }

    /// <summary>The CGPA (or percentage, for percentage-system programs) as printed.</summary>
    [Display(Name = "CGPA")]
    public decimal? Cgpa { get; set; }

    [MaxLength(100)]
    [Display(Name = "Division")]
    public string? Division { get; set; }

    [MaxLength(100)]
    [Display(Name = "Division (Nepali)")]
    public string? DivisionNepali { get; set; }

    /// <summary>The thesis or research subject of a PhD or MPhil graduate (FWUEMIS PhdSubjectName).</summary>
    [MaxLength(200)]
    [Display(Name = "Thesis Subject")]
    public string? ThesisSubject { get; set; }

    [MaxLength(200)]
    [Display(Name = "Thesis Subject (Nepali)")]
    public string? ThesisSubjectNepali { get; set; }

    public DateTime AddedDate { get; set; }

    [MaxLength(100)]
    public string? AddedByUsername { get; set; }

    [MaxLength(310)]
    [Display(Name = "Remarks")]
    public string? Remarks { get; set; }

    /// <summary>FWUEMIS <c>GraceListDetailId</c>, set by the Phase 6 import; null for entries made here.</summary>
    public int? LegacyGraceListDetailId { get; set; }
}
