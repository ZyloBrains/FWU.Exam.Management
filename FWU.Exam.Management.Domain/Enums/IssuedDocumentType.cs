using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Enums;

/// <summary>
/// The certificates the exam office issues and registers (FWUEMIS <c>PrintedDocument.DocumentTypeName</c>).
/// </summary>
public enum IssuedDocumentType
{
    [Display(Name = "Transcript")]
    Transcript = 1,

    [Display(Name = "Provisional Certificate")]
    Provisional = 2,

    [Display(Name = "Migration Certificate")]
    Migration = 3,

    [Display(Name = "Original Certificate")]
    Original = 4
}
