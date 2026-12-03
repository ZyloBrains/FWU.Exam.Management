using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Helpers;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Payments;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Entities.Subjects;

namespace FWU.Exam.Management.Application.Interfaces;

public interface IStudentDashboardService
{
    Task<StudentRegistration?> GetStudentRegistrationByEmailAsync(string email);
    Task<List<ExamSchedule>> GetExamSchedulesForStudentAsync(StudentRegistration student, string userId);
    Task<bool> IsScheduleVisibleToStudentAsync(StudentRegistration student, string userId, int examScheduleId);
    Task<StudentRegistration?> GetStudentRegistrationByUserIdAsync(string userId);
    Task<List<SubjectOffering>> GetSubjectOfferingsForScheduleAsync(int examScheduleId);
    Task<List<SubjectOffering>> GetReExamSelectableOfferingsAsync(int examScheduleId, string userId);
    Task<decimal> GetExamFeeForScheduleAsync(int examScheduleId);
    Task<decimal> GetPracticalSubjectFeeForScheduleAsync(int examScheduleId);
    Task<bool> HasExistingPaymentAsync(int examScheduleId, int studentRegistrationId);
    Task<bool> IsRejectedOnlyForScheduleAsync(int examScheduleId, string userId);
    Task<string?> GetLatestRejectionReasonAsync(int examScheduleId, string userId);
    Task<(bool Success, string Message)> ReapplyExamRegistrationAsync(int examScheduleId, string userId, int studentRegistrationId, List<int> subjectOfferingIds, Dictionary<int, ReExamLegs>? subjectLegs = null);
    Task<bool> HasExistingExamRegistrationAsync(int examScheduleId, string userId);
    Task<List<PaymentType>> GetActivePaymentTypesAsync();
    /// <summary>eSewa / Khalti payment types a student may pay through: active and configured.</summary>
    Task<List<PaymentType>> GetAvailableOnlineGatewaysAsync();
    /// <summary>True when <paramref name="provider"/> (a <c>PaymentProviders</c> value) is offered to students.</summary>
    Task<bool> IsOnlineGatewayAvailableAsync(string provider);
    Task<List<ResultRecord>> GetResultRecordsAsync(string registrationNumber);
    Task<List<ExamSubjectResult>> GetExamSubjectResultsAsync(int examRegistrationId);
    Task<ExamSchedule?> GetExamScheduleByIdAsync(int examScheduleId);
    Task<List<ExamSchedule>> GetExamSchedulesByIdsAsync(IEnumerable<int> ids);
    Task<StudentAdmission?> GetStudentAdmissionByUserIdAsync(string userId);
    Task<bool> IsStudentFeeExemptAsync(string userId);
    Task<int> CreatePaymentRequestLogAsync(int examScheduleId, int studentRegistrationId, decimal amount, string paymentMethod, string invoiceNumber, string? fullName = null, string? email = null, string? mobileNumber = null, string? dateOfBirthAd = null, string? transactionUuid = null);
    Task<int> CreatePaymentRequestLogWithSubjectsAsync(int examScheduleId, int studentRegistrationId, decimal amount, string paymentMethod, string invoiceNumber, Dictionary<int, ReExamLegs> subjectSelection, string? fullName = null, string? email = null, string? mobileNumber = null, string? dateOfBirthAd = null, string? transactionUuid = null);
    Task UpdatePaymentRequestLogAsync(int logId, string transactionId, bool isSuccess, string responseData, string? responseMessage = null);

    /// <summary>
    /// Completes a payment log exactly once. The log is claimed with a single conditional
    /// UPDATE, then <paramref name="completeRegistrationAsync"/> runs and the completion is
    /// recorded, all in one database transaction. A second caller for the same log (repeat
    /// callback, double click, reconciliation racing a callback) gets
    /// <see cref="PaymentCompletionOutcome.AlreadyCompleted"/> and the registration step is
    /// not run again. If the registration step throws, nothing is committed.
    /// </summary>
    /// <param name="logId">The payment log to complete.</param>
    /// <param name="reference">Gateway transaction reference (or an internal reference for waivers and manual confirmation).</param>
    /// <param name="responseData">Raw gateway payload stored on the response log.</param>
    /// <param name="responseMessage">Human-readable note stored on the response log.</param>
    /// <param name="completeRegistrationAsync">Creates or revives the exam registration for this payment.</param>
    Task<PaymentCompletionOutcome> CompletePaymentOnceAsync(int logId, string reference, string responseData, string? responseMessage, Func<Task> completeRegistrationAsync);
    Task UpdatePaymentRequestLogTransactionIdAsync(int logId, string transactionId);

    /// <summary>
    /// Initiates a Khalti payment for an already-created payment log and immediately
    /// persists the returned pidx on <c>ProviderReferenceId</c> / <c>TransactionId</c> with
    /// <c>PaymentStatus = Initiated</c> BEFORE the payment URL is returned to the caller.
    /// Returns (pidx, paymentUrl) or <c>null</c> when Khalti did not return a pidx.
    /// </summary>
    Task<(string Pidx, string PaymentUrl)?> InitiateKhaltiPaymentAsync(
        int logId, string returnUrl, string websiteUrl,
        string? customerFullName = null, string? customerEmail = null, string? customerPhone = null);
    Task<decimal> ComputeSelectionFeeAsync(int examScheduleId, Dictionary<int, ReExamLegs> selection, string userId);
    Task<bool> TryCompleteApplyAgainTopUpAsync(int logId, string userId);
    Task SupersedeOpenApplyAgainPaymentsAsync(int examScheduleId, int studentRegistrationId, int exceptLogId);
    Task<bool> HasOpenApplyAgainPaymentAsync(int examScheduleId, int studentRegistrationId);
    Task<List<SubjectOffering>> GetSubjectOfferingsForStudentAsync(string userId, int programId);
    Task<PaymentRequestLog?> GetPaymentLogByIdAsync(int logId);
    Task CreateExamRegistrationAsync(int examScheduleId, string userId, decimal amount, List<int> subjectOfferingIds, int studentRegistrationId, Dictionary<int, ReExamLegs>? subjectLegs = null);
    Task<List<ExamRegistration>> GetStudentExamRegistrationsAsync(string userId);
    Task<List<ExamSubjectResult>> GetExamSubjectResultsForStudentAsync(string userId, int examScheduleId);
    /// <summary>
    /// One subject result, only when it sits on one of this student's own exam forms and
    /// the result for that exam has been published to them. Null for anyone else's.
    /// </summary>
    Task<ExamSubjectResult?> GetOwnPublishedSubjectResultAsync(string userId, int examSubjectResultId);
    Task<int?> GetCurrentSemesterIdForStudentAsync(string userId);
    Task<bool> HasFailedSubjectsInSemesterAsync(string userId, int semesterId, int programId);
    bool IsReExamType(string? examTypeName);
    Task<bool> HasAnyExamResultsInSemesterAsync(string userId, int semesterId, int programId);
    Task<bool> IsEligibleForReExamAsync(string userId, ExamSchedule schedule, StudentRegistration student);
    Task<List<int>> GetFailedSubjectOfferingIdsForSemesterAsync(string userId, int semesterId, int programId);
    Task<List<FailedSubjectOption>> GetFailedSubjectOptionsForStudentAsync(int examScheduleId, string userId);
    Task<List<AdmitCard>> GetAdmitCardsForStudentAsync(string userId, int studentRegistrationId);
    Task<bool> HasAdmitCardForScheduleAsync(int examScheduleId, string userId, int studentRegistrationId);
    Task<int?> GetAdmitCardIdForScheduleAsync(int examScheduleId, string userId, int studentRegistrationId);
    Task<List<PaymentRequestLog>> GetPaymentHistoryForStudentAsync(int studentRegistrationId);
    Task<PaymentRequestLog?> GetPaymentLogByInvoiceNumberAsync(string invoiceNumber);
    Task<PaymentRequestLog?> GetPaymentLogByProviderReferenceAsync(string providerReferenceId);
    Task<PaymentRequestLog?> FindPendingPaymentLogByStudentAsync(int studentRegistrationId);
    Task<PaymentRequestLog?> FindPaymentLogByTransactionUuidAsync(string transactionUuid);
    Task<List<string>> GetMissingMandatoryProfileFieldsAsync(string? userId, string? userEmail, string? phoneNumber, string? profilePath, string? signaturePath);
    Task<bool> HasVerifiedExamFormAsync(string userId);
    Task<int> RecordUnresolvedCompletedPaymentAsync(int? examScheduleId, int studentRegistrationId, decimal amount, string paymentMethod, string transactionId, string responseData, string responseMessage, string? invoiceNumber = null, string? selectedSubjectIds = null);
    Task<bool> HasPaymentUnderVerificationAsync(int examScheduleId, int studentRegistrationId);
    Task<PaymentRequestLog?> MarkLatestPendingPaymentForVerificationAsync(int studentRegistrationId, string transactionId, string responseData, string responseMessage);
    Task<PaymentRequestLog?> MarkPaymentLogPendingVerificationAsync(int logId, string responseData, string responseMessage);
}
