using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Entities.Exams;

public class ExamRegistration : ITenantScoped
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public virtual Tenant? Tenant { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Academic Year")]
    public int AcademicYearId { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Exam Center")]
    public int? ExamCenterId { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "College")]
    public int CollegeId { get; set; }

    [MaxLength(20)]
    [Display(Name = "Exam Roll Number")]
    public string? ExamRollNumber { get; set; }

    [Display(Name = "Exam Roll Number Coding")]
    public long? ExamRollNumberCoding { get; set; }

    [Range(0, double.MaxValue)]
    [Display(Name = "Fee Enclosed")]
    public decimal? FeeEnclosed { get; set; }

    [Range(0, 100)]
    [Display(Name = "Attendance Percentage")]
    public decimal? AttendancePercentage { get; set; }

    [Display(Name = "Registration Date")]
    public DateTime? RegistrationDate { get; set; }

    [Display(Name = "Status")]
    public RegistrationStatus Status { get; set; }

    [MaxLength(100)]
    [Display(Name = "Verified By Username")]
    public string? VerifiedByUsername { get; set; }

    [Display(Name = "Verified Date")]
    public DateTime? VerifiedDate { get; set; }

    [MaxLength(50)]
    [Display(Name = "SGPA")]
    public string? Sgpa { get; set; }

    /// <summary>
    /// FWUEMIS <c>IsResultConfirm</c>: the result of this form is final. While it is set,
    /// marks entry, the result import, the raw result editor and publishing refuse to
    /// change the form's marks or result; only Unlock (results.unconfirm) clears it.
    /// Publishing sets it.
    /// </summary>
    [Display(Name = "Result Confirmed")]
    public bool IsResultConfirmed { get; set; }

    [Display(Name = "Result Confirmed Date")]
    public DateTime? ResultConfirmedDate { get; set; }

    [MaxLength(100)]
    [Display(Name = "Result Confirmed By")]
    public string? ResultConfirmedByUsername { get; set; }

    [MaxLength(255)]
    [Display(Name = "Remarks")]
    public string? Remarks { get; set; }

    [Display(Name = "Is Active")]
    public bool IsActive { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Exam Schedule")]
    public int ExamScheduleId { get; set; }

    [Display(Name = "Roll Number Index")]
    public int? RollNumberIndex { get; set; }

    [Display(Name = "Is Applied By Student")]
    public bool? IsAppliedByStudent { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Program")]
    public int? ProgramsId { get; set; }

    [Display(Name = "Application Voucher")]
    public int? ApplicationVoucherId { get; set; }

    [MaxLength(100)]
    [Display(Name = "Admin Verified By Username")]
    public string? AdminVerifiedByUsername { get; set; }

    [MaxLength(50)]
    [Display(Name = "Symbol Number")]
    public string? SymbolNumber { get; set; }

    [Display(Name = "Admin Verified Date")]
    public DateTime? AdminVerifiedDate { get; set; }

    [Display(Name = "Semester Enrollment")]
    public int? SemesterEnrollmentId { get; set; }

    /// <summary>
    /// The student this exam form belongs to. Set when the form is created and never
    /// inferred afterwards: marks carried into a re-exam form are looked up by this key.
    /// Null only on rows created before the column existed that could not be backfilled.
    /// </summary>
    [Display(Name = "Student Registration")]
    public int? StudentRegistrationId { get; set; }

    [Display(Name = "Is Supplementary")]
    public bool IsSupplementary { get; set; }

    // ---- Carried from FWUEMIS by the Phase 4 import (write-ups removed 27 Dec 2026; in git history). Read-only history:
    // the application keeps its own workflow status on the form and the published result in
    // ResultRecords; these columns say what the legacy system recorded for the same form.

    /// <summary>FWUEMIS ExamRegistrationID of the form this row stands for; null for forms made here.</summary>
    [Display(Name = "Legacy Exam Form Id")]
    public int? LegacyExamRegistrationId { get; set; }

    /// <summary>FWUEMIS ExamScheduleID (one schedule per level, semester and year); null when FWUEMIS had none.</summary>
    [Display(Name = "Legacy Exam Schedule Id")]
    public int? LegacyExamScheduleId { get; set; }

    /// <summary>FWUEMIS Year (I to V) and Part (I or II) of the form, kept for the map.</summary>
    [MaxLength(10)]
    [Display(Name = "Legacy Year")]
    public string? LegacyYear { get; set; }

    [MaxLength(10)]
    [Display(Name = "Legacy Part")]
    public string? LegacyPart { get; set; }

    /// <summary>FWUEMIS ResultStatus: Pass, Fail or DNS.</summary>
    [MaxLength(20)]
    [Display(Name = "Legacy Result Status")]
    public string? LegacyResultStatus { get; set; }

    /// <summary>FWUEMIS Division text on the form.</summary>
    [MaxLength(50)]
    [Display(Name = "Legacy Division")]
    public string? LegacyDivision { get; set; }

    /// <summary>FWUEMIS IsBack: the student sat a back (re-examination) paper on this form.</summary>
    [Display(Name = "Back Paper")]
    public bool IsBack { get; set; }

    /// <summary>FWUEMIS IsWithHeld: the office withheld this form's result.</summary>
    [Display(Name = "Result Withheld")]
    public bool IsWithHeld { get; set; }

    public virtual SemesterEnrollment? SemesterEnrollment { get; set; }

    public virtual StudentRegistration? StudentRegistration { get; set; }

    public virtual AcademicYear? AcademicYear { get; set; }

    public virtual ExamCenter? ExamCenter { get; set; }

    public virtual College? College { get; set; }

    public virtual ExamSchedule? ExamSchedule { get; set; }

    public virtual Program? Program { get; set; }

    public virtual ApplicationVoucher? ApplicationVoucher { get; set; }

    public virtual ICollection<ExamSubjectResult> ExamSubjectResults { get; set; } = [];
}
