using System.Linq.Expressions;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;

namespace FWU.Exam.Management.Domain.Constants;

/// <summary>
/// Which exam forms count as cleared to sit the exam: verified by the college and
/// neither withheld nor rejected. Only a cleared form gets a symbol number, an exam
/// centre, an admit card, a place on the attendance and triplicate sheets, marks, and
/// a published result.
/// </summary>
/// <remarks>
/// Use these instead of comparing statuses with <c>&gt;=</c>: Withheld (5) and
/// Rejected (6) sort above the verified statuses, so <c>Status &gt;= CollegeVerified</c>
/// lets them through. A form with no status yet (0) or still Pending is not cleared.
/// </remarks>
public static class RegistrationStatusRules
{
    /// <summary>The cleared statuses, in workflow order.</summary>
    public static IReadOnlyList<RegistrationStatus> ClearedStatuses { get; } =
    [
        RegistrationStatus.CollegeVerified,
        RegistrationStatus.AdminVerified,
        RegistrationStatus.Registered
    ];

    /// <summary>True when a form with this status is cleared to sit the exam.</summary>
    public static bool IsCleared(RegistrationStatus status) =>
        status is RegistrationStatus.CollegeVerified
            or RegistrationStatus.AdminVerified
            or RegistrationStatus.Registered;

    /// <summary>
    /// The same rule as <see cref="IsCleared"/>, for database queries. It compares with
    /// constants, so SQL Server gets a plain predicate on the status column.
    /// </summary>
    public static Expression<Func<ExamRegistration, bool>> Cleared { get; } =
        er => er.Status == RegistrationStatus.CollegeVerified
           || er.Status == RegistrationStatus.AdminVerified
           || er.Status == RegistrationStatus.Registered;
}
