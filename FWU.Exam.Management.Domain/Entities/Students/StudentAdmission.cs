using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Subjects;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel;

namespace FWU.Exam.Management.Domain.Entities.Students;

public class StudentAdmission : IAuditable, ITenantScoped
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public virtual Tenant? Tenant { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Program")]
    public int ProgramsId { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "College")]
    public int CollegeId { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Academic Year")]
    public int AcademicYearId { get; set; }

    [Display(Name = "Admission Date")]
    public DateTime AdmissionDate { get; set; }

    [Display(Name = "Checked By")]
    public int? CheckedBy { get; set; }

    [Display(Name = "Is Completed")]
    public bool IsCompleted { get; set; }

    [Display(Name = "Is Active")]
    public bool IsActive { get; set; }

    [MaxLength(50)]
    [Display(Name = "College Roll Number")]
    public string? CollegeRollNumber { get; set; }

    [Required, MaxLength(80)]
    [Display(Name = "First Name")]
    public string FirstName { get; set; } = string.Empty;

    [MaxLength(30)]
    [Display(Name = "Middle Name")]
    public string? MiddleName { get; set; }

    [Required, MaxLength(30)]
    [Display(Name = "Last Name")]
    public string LastName { get; set; } = string.Empty;

    [MaxLength(100)]
    [Display(Name = "Nepali Name")]
    public string? NepaliName { get; set; }

    [MaxLength(10)]
    [Display(Name = "Date of Birth (BS)")]
    public string? DateOfBirthBS { get; set; }

    [MaxLength(20)]
    [Display(Name = "Date of Birth (AD)")]
    public string? DateOfBirthAD { get; set; }

    [Display(Name = "Gender")]
    public int? GenderId { get; set; }

    [MaxLength(15)]
    [Display(Name = "Contact Number")]
    public string? ContactNumber { get; set; }

    [MaxLength(15)]
    [Display(Name = "Phone")]
    public string? Phone { get; set; }

    [EmailAddress]
    [MaxLength(50)]
    [Display(Name = "Email")]
    public string? Email { get; set; }

    [Display(Name = "Has Fee Exemption")]
    public bool HasFeeExemption { get; set; }

    [Display(Name = "App User")]
    public string? AppUserId { get; set; }

    /// <summary>FWUEMIS <c>BatchID</c>: the intake batch (its academic year) the student was admitted in.</summary>
    [Display(Name = "Batch")]
    public int? BatchId { get; set; }

    /// <summary>FWUEMIS <c>ThesisTitle</c> (Master and MPhil students).</summary>
    [MaxLength(510)]
    [Display(Name = "Thesis Title")]
    public string? ThesisTitle { get; set; }

    [MaxLength(20)]
    [Display(Name = "Viva Date (BS)")]
    public string? VivaDateBs { get; set; }

    [MaxLength(20)]
    [Display(Name = "Viva Submission Date (BS)")]
    public string? VivaSubmissionDateBs { get; set; }

    /// <summary>FWUEMIS <c>Specialization</c>: the specialization or major printed on the certificate.</summary>
    [MaxLength(510)]
    [Display(Name = "Specialization")]
    public string? Specialization { get; set; }

    [MaxLength(200)]
    [Display(Name = "Specialization (Nepali)")]
    public string? SpecializationNepali { get; set; }

    /// <summary>FWUEMIS <c>ProgramGroupID</c>: the subject-combination group the student follows.</summary>
    [Display(Name = "Program Group")]
    public int? ProgramGroupId { get; set; }

    /// <summary>FWUEMIS <c>EndYear</c>: the year the student completed the program.</summary>
    [MaxLength(20)]
    [Display(Name = "Completion Year")]
    public string? CompletionYear { get; set; }

    /// <summary>FWUEMIS <c>CGPA</c> as recorded on the admission at completion.</summary>
    [Display(Name = "CGPA")]
    public decimal? Cgpa { get; set; }

    /// <summary>FWUEMIS <c>StudentAdmissionID</c>, set by the import; null for admissions made here.</summary>
    [Display(Name = "Legacy Admission Id")]
    public int? LegacyStudentAdmissionId { get; set; }

    public virtual Program? Program { get; set; }
    public virtual College? College { get; set; }
    public virtual AcademicYear? AcademicYear { get; set; }
    public virtual StudentRegistration? StudentRegistration { get; set; }
    public virtual Batch? Batch { get; set; }
    public virtual ProgramGroup? ProgramGroup { get; set; }
}
