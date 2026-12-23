using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Entities.Exams;

/// <summary>
/// One entry of the certificate issue register (FWUEMIS <c>PrintedDocument</c>): a transcript,
/// provisional, migration or original certificate issued to a student, with the office's
/// issue number for that document type, the serial numbers of the printed forms, what was
/// printed on it (program, completion year, CGPA, division), and its reprint, return and
/// cancellation history.
/// </summary>
public class IssuedDocument : ITenantScoped
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public virtual Tenant? Tenant { get; set; }

    [Display(Name = "Document Type")]
    public IssuedDocumentType DocumentType { get; set; }

    /// <summary>The office's running number for this document type within the tenant (FWUEMIS IssueNo).</summary>
    [Display(Name = "Issue No.")]
    public int IssueNumber { get; set; }

    /// <summary>Serial number of the pre-printed form the certificate was written on (FWUEMIS DocumentNo).</summary>
    [MaxLength(100)]
    [Display(Name = "Form Serial No.")]
    public string? DocumentNumber { get; set; }

    /// <summary>Second and third form serials, for a transcript that runs to more than one sheet (FWUEMIS DocumentNo2, DocumentNo3).</summary>
    [MaxLength(100)]
    public string? DocumentNumber2 { get; set; }

    [MaxLength(100)]
    public string? DocumentNumber3 { get; set; }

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

    /// <summary>The year the student completed the program, as printed (FWUEMIS EndYear).</summary>
    [MaxLength(20)]
    [Display(Name = "Completion Year")]
    public string? CompletionYear { get; set; }

    /// <summary>The CGPA printed on the document, as it stood when it was issued.</summary>
    [Display(Name = "CGPA")]
    public decimal? Cgpa { get; set; }

    /// <summary>The division printed on the document (English), as it stood when it was issued.</summary>
    [MaxLength(100)]
    [Display(Name = "Division")]
    public string? Division { get; set; }

    [MaxLength(100)]
    [Display(Name = "Division (Nepali)")]
    public string? DivisionNepali { get; set; }

    [Display(Name = "Prepared On")]
    public DateTime? PreparedDate { get; set; }

    [Display(Name = "Issued On")]
    public DateTime IssuedDate { get; set; }

    [MaxLength(20)]
    [Display(Name = "Issued On (BS)")]
    public string? IssuedDateBs { get; set; }

    [MaxLength(100)]
    [Display(Name = "Issued By")]
    public string? IssuedByUsername { get; set; }

    [Display(Name = "Printed")]
    public bool IsPrinted { get; set; }

    [Display(Name = "Printed On")]
    public DateTime? PrintedDate { get; set; }

    [Display(Name = "Reprints")]
    public int ReprintCount { get; set; }

    [Display(Name = "Last Reprinted On")]
    public DateTime? LastReprintedDate { get; set; }

    [Display(Name = "Returned")]
    public bool IsReturned { get; set; }

    [Display(Name = "Returned On")]
    public DateTime? ReturnedDate { get; set; }

    [MaxLength(100)]
    [Display(Name = "Returned By")]
    public string? ReturnedByUsername { get; set; }

    [MaxLength(310)]
    [Display(Name = "Return Remarks")]
    public string? ReturnRemarks { get; set; }

    /// <summary>False once the entry is cancelled; a cancelled issue number is never reused.</summary>
    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;

    [Display(Name = "Cancelled On")]
    public DateTime? CancelledDate { get; set; }

    [MaxLength(100)]
    public string? CancelledByUsername { get; set; }

    [MaxLength(310)]
    [Display(Name = "Remarks")]
    public string? Remarks { get; set; }

    /// <summary>FWUEMIS <c>PrintedDocumentID</c>, set by the Phase 6 import; null for entries made here.</summary>
    public int? LegacyPrintedDocumentId { get; set; }
}
