namespace FWU.Exam.Management.Application.DTOs;

/// <summary>
/// Result of trying to complete a payment log exactly once
/// (see <c>IStudentDashboardService.CompletePaymentOnceAsync</c>).
/// </summary>
public enum PaymentCompletionOutcome
{
    /// <summary>This call completed the payment and ran the registration step.</summary>
    Completed,

    /// <summary>Another request already completed this log; nothing was changed.</summary>
    AlreadyCompleted,

    /// <summary>The log does not exist (or is not visible in the current tenant).</summary>
    NotFound,

    /// <summary>
    /// The gateway transaction reference has already settled a different payment log,
    /// so this log was left untouched. One gateway transaction pays for one log.
    /// </summary>
    DuplicateGatewayTransaction
}
