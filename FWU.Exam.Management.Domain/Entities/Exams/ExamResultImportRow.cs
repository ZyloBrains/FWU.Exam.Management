using FWU.Exam.Management.Domain.Interfaces;
using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Entities.Exams;

/// <summary>
/// One validated workbook row that was accepted by an import batch. This is a
/// snapshot of what the uploaded file contained, linked to the live
/// <see cref="ExamSubjectResult"/> row that was created or updated for it.
/// </summary>
public class ExamResultImportRow : ITenantScoped
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public virtual Tenant? Tenant { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Import Batch")]
    public int ExamResultImportBatchId { get; set; }
    public virtual ExamResultImportBatch? ExamResultImportBatch { get; set; }

    /// <summary>The live result row written for this import row.</summary>
    [Display(Name = "Subject Result")]
    public int? ExamSubjectResultId { get; set; }
    public virtual ExamSubjectResult? ExamSubjectResult { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Exam Registration")]
    public int ExamRegistrationId { get; set; }

    /// <summary>The student the row was matched to; null when the system had no such student.</summary>
    [Display(Name = "Student Registration")]
    public int? StudentRegistrationId { get; set; }

    /// <summary>True when this import created the exam form the row belongs to.</summary>
    [Display(Name = "Created Exam Form")]
    public bool CreatedExamForm { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Exam Schedule")]
    public int ExamScheduleId { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Subject Offering")]
    public int SubjectOfferingId { get; set; }

    [Display(Name = "Exam Type")]
    public int? ExamTypeId { get; set; }

    [MaxLength(64)]
    [Display(Name = "Registration No")]
    public string? RegistrationNo { get; set; }

    [MaxLength(255)]
    [Display(Name = "Student Name")]
    public string? StudentName { get; set; }

    [MaxLength(50)]
    [Display(Name = "Exam Roll No")]
    public string? ExamRollNo { get; set; }

    [MaxLength(50)]
    [Display(Name = "Subject Code")]
    public string? SubjectCode { get; set; }

    [MaxLength(255)]
    [Display(Name = "Subject Name")]
    public string? SubjectName { get; set; }

    [Display(Name = "Theory Marks")]
    public float? TheoryMarks { get; set; }

    [Display(Name = "Practical Marks")]
    public float? PracticalMarks { get; set; }

    [Display(Name = "Internal Marks")]
    public float? InternalMarks { get; set; }

    [MaxLength(5)]
    [Display(Name = "Grade Letter")]
    public string? GradeLetter { get; set; }

    [Display(Name = "Grade Point")]
    public decimal? GradePoint { get; set; }

    [Display(Name = "SGPA")]
    public decimal? Sgpa { get; set; }

    [MaxLength(255)]
    [Display(Name = "Result Status")]
    public string? ResultStatus { get; set; }

    /// <summary>True when the import replaced an existing result instead of creating one.</summary>
    [Display(Name = "Was Update")]
    public bool WasUpdate { get; set; }

    /// <summary>Source row number in the uploaded workbook, for traceability.</summary>
    [Display(Name = "Excel Row")]
    public int ExcelRow { get; set; }
}
