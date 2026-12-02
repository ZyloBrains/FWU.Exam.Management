using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Interfaces;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Entities.Payments;

public class PaymentRequestLog : ITenantScoped
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public virtual Tenant? Tenant { get; set; }

    [Display(Name = "Payment Status")]
    public int? PaymentRequestLogStatus { get; set; }

    [Required, MaxLength(50)]
    [Display(Name = "Invoice Number")]
    public string InvoiceNumber { get; set; } = string.Empty;

    [Display(Name = "Forwarded Timestamp")]
    public DateTime ForwardedTimestamp { get; set; }

    [Display(Name = "Date of Birth (AD)")]
    public DateTime? DateOfBirthAd { get; set; }

    [MaxLength(20)]
    [Display(Name = "Mobile Number")]
    public string? MobileNumber { get; set; }

    [MaxLength(100)]
    [Display(Name = "Email")]
    public string? Email { get; set; }

    [Required, MaxLength(255)]
    [Display(Name = "Full Name")]
    public string FullName { get; set; } = string.Empty;

    [Display(Name = "Amount")]
    public decimal Amount { get; set; }

    [Required]
    [Display(Name = "Full Request Content")]
    public string FullRequestContent { get; set; } = string.Empty;

    [Range(1, int.MaxValue)]
    [Display(Name = "Payment Type")]
    public int PaymentTypeId { get; set; }

    [Display(Name = "Student Registration")]
    public int? StudentRegistrationId { get; set; }

    [Range(1, int.MaxValue)]
    [Display(Name = "Exam Schedule")]
    public int ExamScheduleId { get; set; }

    [MaxLength(50)]
    [Display(Name = "Transaction ID")]
    public string? TransactionId { get; set; }

    [MaxLength(50)]
    [Display(Name = "Payment Provider")]
    public string? PaymentProvider { get; set; }

    [MaxLength(30)]
    [Display(Name = "Payment Status")]
    public string? PaymentStatus { get; set; }

    [MaxLength(200)]
    [Display(Name = "Provider Reference ID")]
    public string? ProviderReferenceId { get; set; }

    [MaxLength(200)]
    [Display(Name = "Provider Transaction ID")]
    public string? ProviderTransactionId { get; set; }

    /// <summary>
    /// "{PaymentProvider}:{gateway transaction reference}", written once when an eSewa or
    /// Khalti payment log is completed. A unique index on this column is what guarantees
    /// that one gateway transaction can settle only one payment log. A manual confirm of
    /// such a log writes the key from the log's stored transaction id, or "ADMIN-{id}"
    /// when it has none. Null for logs that are not completed, for waivers and other
    /// payment types, and for rows completed before the column existed.
    /// </summary>
    [MaxLength(260)]
    [Display(Name = "Gateway Settlement Key")]
    public string? GatewaySettlementKey { get; set; }

    [Display(Name = "Initiated At")]
    public DateTime? InitiatedAt { get; set; }

    [Display(Name = "Paid At")]
    public DateTime? PaidAt { get; set; }

    [Display(Name = "Verified At")]
    public DateTime? VerifiedAt { get; set; }

    [Display(Name = "College")]
    public int? CollegeId { get; set; }

    [Display(Name = "Student Count")]
    public int StudentCount { get; set; }

    [MaxLength(1000)]
    [Display(Name = "Selected Subjects")]
    public string? SelectedSubjectIds { get; set; }

    public virtual PaymentType? PaymentType { get; set; }

    public virtual StudentRegistration? StudentRegistration { get; set; }

    public virtual ExamSchedule? ExamSchedule { get; set; }

    public virtual College? College { get; set; }
    public virtual ICollection<PaymentResponseLog> PaymentResponseLog { get; set; } = [];
    public virtual ICollection<PaymentPracticalSubjects> PaymentPracticalSubjects { get; set; } = [];
}
