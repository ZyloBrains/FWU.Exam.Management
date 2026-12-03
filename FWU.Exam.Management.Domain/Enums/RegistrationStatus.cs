using System.ComponentModel.DataAnnotations;

namespace FWU.Exam.Management.Domain.Enums;

/// <summary>
/// An exam form's status. The <see cref="DisplayAttribute"/> names are what the screens
/// show: the college's approval is shown as "Approved".
/// </summary>
public enum RegistrationStatus
{
    [Display(Name = "Pending")]
    Pending = 1,

    /// <summary>Approved by the college. Cleared for symbol numbers, admit cards, marks and results.</summary>
    [Display(Name = "Approved")]
    CollegeVerified = 2,

    /// <summary>Set by the removed admin approval step (R8). Kept for forms that already have it.</summary>
    [Display(Name = "Admin Verified")]
    AdminVerified = 3,

    [Display(Name = "Registered")]
    Registered = 4,

    [Display(Name = "Withheld")]
    Withheld = 5,

    [Display(Name = "Rejected")]
    Rejected = 6,
}
