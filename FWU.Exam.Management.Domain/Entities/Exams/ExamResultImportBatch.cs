using FWU.Exam.Management.Domain.Interfaces;
using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Entities.Exams;

/// <summary>
/// Header record for one committed result import. The workbook rows accepted by
/// that import are stored in <see cref="Rows"/> as a separate, immutable trail;
/// the live results themselves are still written to
/// <see cref="ExamSubjectResult"/> so export and marks entry keep working.
/// </summary>
public class ExamResultImportBatch : IAuditable, ITenantScoped
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public virtual Tenant? Tenant { get; set; }

    /// <summary>Human-readable unique reference for support and audit lookups.</summary>
    [MaxLength(64)]
    [Display(Name = "Batch Reference")]
    public string BatchReference { get; set; } = string.Empty;

    [MaxLength(260)]
    [Display(Name = "Source File")]
    public string? FileName { get; set; }

    [Display(Name = "File Size (bytes)")]
    public long? FileSizeBytes { get; set; }

    [Display(Name = "Auto Resolved")]
    public bool AutoResolved { get; set; }

    [Display(Name = "Allowed Update")]
    public bool AllowUpdate { get; set; }

    [Display(Name = "Exam Schedule")]
    public int? ExamScheduleId { get; set; }

    [Display(Name = "Subject Offering")]
    public int? SubjectOfferingId { get; set; }

    [Display(Name = "College")]
    public int? CollegeId { get; set; }

    /// <summary>Snapshot of the schedule label at import time (schedules can be renamed).</summary>
    [MaxLength(255)]
    [Display(Name = "Exam Schedule Name")]
    public string? ExamScheduleName { get; set; }

    [MaxLength(50)]
    [Display(Name = "Subject Code")]
    public string? SubjectCode { get; set; }

    [MaxLength(255)]
    [Display(Name = "Subject Name")]
    public string? SubjectName { get; set; }

    [Display(Name = "Imported Rows")]
    public int RowCount { get; set; }

    [Display(Name = "Created Rows")]
    public int CreatedCount { get; set; }

    [Display(Name = "Updated Rows")]
    public int UpdatedCount { get; set; }

    /// <summary>Exam forms this import created for students who had none.</summary>
    [Display(Name = "Exam Forms Created")]
    public int FormsCreatedCount { get; set; }

    /// <summary>Existing exam forms this import attached a student to.</summary>
    [Display(Name = "Exam Forms Linked")]
    public int FormsLinkedCount { get; set; }

    [MaxLength(32)]
    [Display(Name = "Status")]
    public string Status { get; set; } = "Completed";

    [MaxLength(128)]
    [Display(Name = "Imported By")]
    public string ImportedByUserId { get; set; } = string.Empty;

    [Display(Name = "Imported At")]
    public DateTime ImportedAtUtc { get; set; } = DateTime.UtcNow;

    public virtual ICollection<ExamResultImportRow> Rows { get; set; } = new List<ExamResultImportRow>();
}
