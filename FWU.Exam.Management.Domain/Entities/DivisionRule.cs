using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Entities;

/// <summary>
/// One CGPA band of a grading scheme and the division it earns (FWUEMIS <c>Division</c>
/// table: Distinction, First, Second, Pass, with Nepali names). FWUEMIS kept the bands per
/// level, faculty and regime (OLD/NEW); here they hang off the grading scheme, which already
/// stands for a program's level, faculty and regime. The division is decided on the
/// program's cumulative grade point average, as printed on transcripts and convocation lists.
/// </summary>
public class DivisionRule
{
    public int Id { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Grading Scheme")]
    public int GradingSchemeId { get; set; }

    [Range(0, 4)]
    [Display(Name = "Minimum CGPA")]
    public decimal MinCgpa { get; set; }

    [Range(0, 4)]
    [Display(Name = "Maximum CGPA")]
    public decimal MaxCgpa { get; set; }

    [Required, MaxLength(100)]
    [Display(Name = "Division")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(100)]
    [Display(Name = "Division (Nepali)")]
    public string? NameNepali { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Display Order")]
    public int DisplayOrder { get; set; }

    public virtual GradingScheme? GradingScheme { get; set; }
}
