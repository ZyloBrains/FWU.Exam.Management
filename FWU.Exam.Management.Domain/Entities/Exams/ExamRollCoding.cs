using FWU.Exam.Management.Domain.Entities.Subjects;
using FWU.Exam.Management.Domain.Interfaces;
using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Entities.Exams;

/// <summary>
/// One line of the anonymised-marking register (FWUEMIS <c>ExamRollNoCoding</c>): for a subject
/// in an exam, the code number written on an answer sheet in place of the symbol number, the
/// mark the examiner gave against that code, and the symbol number the office decoded the code
/// back to, with the form and marks row that symbol resolved to. History only for now: the
/// application does not code or decode rolls itself (roadmap Phase 7 item 4).
/// </summary>
public class ExamRollCoding : ITenantScoped
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public virtual Tenant? Tenant { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Academic Year")]
    public int AcademicYearId { get; set; }
    public virtual AcademicYear? AcademicYear { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Exam Type")]
    public int ExamTypeId { get; set; }
    public virtual ExamType? ExamType { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Subject Offering")]
    public int SubjectOfferingId { get; set; }
    public virtual SubjectOffering? SubjectOffering { get; set; }

    /// <summary>The schedule of the form the code was decoded to, when known.</summary>
    [Display(Name = "Exam Schedule")]
    public int? ExamScheduleId { get; set; }
    public virtual ExamSchedule? ExamSchedule { get; set; }

    /// <summary>The code written on the answer sheet in place of the symbol number (FWUEMIS CodeRollNo).</summary>
    [Display(Name = "Code Roll No.")]
    public int CodeRollNumber { get; set; }

    /// <summary>The symbol number the office decoded the code to (FWUEMIS DcodeRollNo); null while the sheet is still coded.</summary>
    [MaxLength(20)]
    [Display(Name = "Decoded Symbol No.")]
    public string? DecodedSymbolNumber { get; set; }

    /// <summary>The exam form the decoded symbol number resolved to, when it did.</summary>
    [Display(Name = "Exam Registration")]
    public int? ExamRegistrationId { get; set; }
    public virtual ExamRegistration? ExamRegistration { get; set; }

    /// <summary>The marks row of that form for this subject, when it exists.</summary>
    [Display(Name = "Subject Result")]
    public int? ExamSubjectResultId { get; set; }
    public virtual ExamSubjectResult? ExamSubjectResult { get; set; }

    /// <summary>The mark the examiner wrote against the code, as entered (FWUEMIS EntryMark).</summary>
    [Range(0, 999.99)]
    [Display(Name = "Entered Mark")]
    public decimal? EnteredMark { get; set; }

    /// <summary>The entered mark scaled to the subject's theory full marks (FWUEMIS OM); equal to the entered mark when no scaling applies.</summary>
    [Range(0, 999.99)]
    [Display(Name = "Obtained Mark")]
    public decimal? ObtainedMark { get; set; }

    [Display(Name = "Verified")]
    public bool IsVerified { get; set; }

    [MaxLength(100)]
    [Display(Name = "Coded By")]
    public string? CodedByUsername { get; set; }

    [Display(Name = "Coded On")]
    public DateTime CodedDate { get; set; }

    [MaxLength(100)]
    [Display(Name = "Mark Entered By")]
    public string? MarkEnteredByUsername { get; set; }

    [Display(Name = "Mark Entered On")]
    public DateTime? MarkEnteredDate { get; set; }

    /// <summary>FWUEMIS year and part of the exam the sheet belongs to (I to V, I or II), kept for re-matching.</summary>
    [MaxLength(5)]
    public string? LegacyYear { get; set; }

    [MaxLength(5)]
    public string? LegacyPart { get; set; }

    /// <summary>FWUEMIS <c>ExamRollNoCodingID</c>, set by the Phase 6 import; null for rows made here.</summary>
    public int? LegacyExamRollNoCodingId { get; set; }
}
