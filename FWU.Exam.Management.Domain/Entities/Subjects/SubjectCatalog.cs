using FWU.Exam.Management.Domain.Interfaces;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Entities.Subjects;

public class SubjectCatalog : ITenantScoped
{
    public int Id { get; set; }
    public int? TenantId { get; set; }
    public virtual Tenant? Tenant { get; set; }

    [Required, MaxLength(30)]
    [Display(Name = "Subject Code")]
    public string SubjectCode { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    [Display(Name = "Subject Name")]
    public string SubjectName { get; set; } = string.Empty;

    [MaxLength(50)]
    [Display(Name = "Short Name")]
    public string? ShortName { get; set; }

    /// <summary>FWUEMIS <c>SubjectNameNepali</c>: the subject's name as printed on Nepali transcripts.</summary>
    [MaxLength(200)]
    [Display(Name = "Subject Name (Nepali)")]
    public string? SubjectNameNepali { get; set; }

    [MaxLength(500)]
    [Display(Name = "Description")]
    public string? Description { get; set; }

    [Range(0, int.MaxValue)]
    [Display(Name = "Credit Hours")]
    public int? CreditHours { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Subject Type")]
    public int SubjectTypeId { get; set; }

    [Display(Name = "Is Active")]
    public bool IsActive { get; set; }

    public virtual SubjectType? SubjectType { get; set; }
    public virtual ICollection<SubjectOffering> SubjectOfferings { get; set; } = [];
}

