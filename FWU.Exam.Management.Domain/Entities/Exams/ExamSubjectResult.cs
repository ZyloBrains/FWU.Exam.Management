using FWU.Exam.Management.Domain.Entities.Subjects;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Entities.Exams;

public class ExamSubjectResult : IAuditable, ITenantScoped
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public virtual Tenant? Tenant { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Exam Registration")]
    public int ExamRegistrationId { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Exam Type")]
    public int ExamTypeId { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Subject Offering")]
    public int SubjectOfferingId { get; set; }

    [Display(Name = "Exam Schedule")]
    public int? ExamScheduleId { get; set; }

    [Range(0, float.MaxValue)]
    [Display(Name = "Obtained Marks Theory")]
    public float? ObtainedMarksTheory { get; set; }

    [Range(0, float.MaxValue)]
    [Display(Name = "Obtained Marks Theory Confirm")]
    public float? ObtainedMarksTheoryConfirm { get; set; }

    [Range(0, float.MaxValue)]
    [Display(Name = "Obtained Marks Practical")]
    public float? ObtainedMarksPractical { get; set; }

    [Range(0, float.MaxValue)]
    [Display(Name = "Obtained Marks Practical Confirm")]
    public float? ObtainedMarksPracticalConfirm { get; set; }

    [Range(0, float.MaxValue)]
    [Display(Name = "Obtained Marks Theory Internal")]
    public float? ObtainedMarksTheoryInternal { get; set; }

    [Range(0, float.MaxValue)]
    [Display(Name = "Obtained Marks Practical Internal")]
    public float? ObtainedMarksPracticalInternal { get; set; }

    /// <summary>Why the theory mark is not a number (absent, expelled, withheld); Normal when it is one.</summary>
    [Display(Name = "Theory Mark Status")]
    public MarkStatus TheoryMarkStatus { get; set; }

    /// <summary>Why the practical mark is not a number (absent, not qualified, withheld); Normal when it is one.</summary>
    [Display(Name = "Practical Mark Status")]
    public MarkStatus PracticalMarkStatus { get; set; }

    /// <summary>Why the internal marks are not numbers (absent, not qualified, withheld); Normal when they are.</summary>
    [Display(Name = "Internal Mark Status")]
    public MarkStatus InternalMarkStatus { get; set; }

    /// <summary>
    /// The status of the whole subject, combined from the three components by
    /// <c>MarkStatusRules.Combine</c> whenever grades are assigned. When it is not
    /// Normal the grade letter is the status token and the subject is failed.
    /// </summary>
    [Display(Name = "Mark Status")]
    public MarkStatus MarkStatus { get; set; }

    [MaxLength(3)]
    [Display(Name = "Grade Letter")]
    public string? GradeLetter { get; set; }

    [MaxLength(5)]
    [Display(Name = "Grade Letter Theory")]
    public string? GradeLetterTheory { get; set; }

    [MaxLength(5)]
    [Display(Name = "Grade Letter Practical")]
    public string? GradeLetterPractical { get; set; }

    // ---- Carried from FWUEMIS by the Phase 5 import (write-ups removed 27 Dec 2026; in git history). History the
    // application does not compute itself; the live grade and marks columns above are what
    // grading and publishing read.

    /// <summary>FWUEMIS ExamSubjectAndMarksRegistrationID of the row this result stands for; null for rows made here.</summary>
    [Display(Name = "Legacy Marks Row Id")]
    public int? LegacyExamSubjectMarksId { get; set; }

    /// <summary>FWUEMIS internal-assessment grade letter (beside the theory and practical ones above).</summary>
    [MaxLength(10)]
    [Display(Name = "Internal Grade")]
    public string? GradeLetterInternal { get; set; }

    /// <summary>FWUEMIS grade point of the subject as recorded there.</summary>
    [Display(Name = "Legacy Grade Point")]
    public decimal? LegacyGradePoint { get; set; }

    /// <summary>FWUEMIS Rem: INC (incomplete), * or ** (ledger footnotes).</summary>
    [MaxLength(6)]
    [Display(Name = "Legacy Remark")]
    public string? LegacyRemark { get; set; }

    /// <summary>FWUEMIS threshold moderation value on the subject, where the office applied one.</summary>
    [Display(Name = "Legacy Threshold")]
    public decimal? LegacyThreshold { get; set; }

    /// <summary>FWUEMIS internal marks after deviation adjustment.</summary>
    [Display(Name = "Internal Marks Deviated")]
    public float? InternalMarksDeviated { get; set; }

    /// <summary>FWUEMIS position of the subject in the ledger row.</summary>
    [Display(Name = "Ledger Row Index")]
    public int? LedgerRowIndex { get; set; }

    [MaxLength(255)]
    [Display(Name = "Remarks")]
    public string? Remarks { get; set; }

    [Display(Name = "Is Active")]
    public bool IsActive { get; set; }

    [Display(Name = "Is Loose Entry")]
    public bool? IsLooseEntry { get; set; }

    [Display(Name = "Is Theory Registered")]
    public bool? IsTheoryRegistered { get; set; }

    [Display(Name = "Is Practical Registered")]
    public bool? IsPracticalRegistered { get; set; }

    [Display(Name = "Is Extra")]
    public bool? IsExtra { get; set; }

    public DateTime? ExamStartedDateTime { get; set; }

    [Display(Name = "Is Supplementary")]
    public bool IsSupplementary { get; set; }

    [Display(Name = "Is Submitted")]
    public bool IsSubmitted { get; set; }

    [Range(0, float.MaxValue)]
    [Display(Name = "Obtained Marks")]
    public float? ObtainedMarks { get; set; }

    public DateTime? ExamSubmittedDateTime { get; set; }

    [Display(Name = "Is Auto Submitted")]
    public bool? IsAutoSubmitted { get; set; }

    public DateTime? LastStatusSyncDateTime { get; set; }

    public virtual ExamRegistration? ExamRegistration { get; set; }
    public virtual ExamType? ExamType { get; set; }
    public virtual SubjectOffering? SubjectOffering { get; set; }
    public virtual ExamSchedule? ExamSchedule { get; set; }

    [Display(Name = "Grading Scheme")]
    public int? GradingSchemeId { get; set; }
    public virtual GradingScheme? GradingScheme { get; set; }
}
