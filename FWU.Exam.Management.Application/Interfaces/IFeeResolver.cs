using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Enums;

namespace FWU.Exam.Management.Application.Interfaces;

/// <summary>
/// Prices the fees the office charges (FWUEMIS FeeName/FeeDetail). An exam schedule's exam,
/// practical and late fees come from the bill title linked to the schedule when that title is
/// in force (active and inside its applicable/through dates); otherwise from the amount typed
/// on the schedule itself; otherwise the fee is not set up. Certificate fees come from the
/// tenant's bill titles in the "Certificate" category.
/// </summary>
public interface IFeeResolver
{
    /// <summary>The exam, practical and late fees of one schedule; <see cref="ScheduleFees.None"/> for an unknown schedule.</summary>
    Task<ScheduleFees> ScheduleFeesAsync(int examScheduleId, CancellationToken cancellationToken = default);

    /// <summary>The fees of several schedules in two queries, keyed by schedule id. Unknown ids are left out.</summary>
    Task<IReadOnlyDictionary<int, ScheduleFees>> ScheduleFeesAsync(IReadOnlyCollection<int> examScheduleIds, CancellationToken cancellationToken = default);

    /// <summary>The flat exam fee of the schedule, 0 when not set up.</summary>
    Task<decimal> ExamFeeAsync(int examScheduleId, CancellationToken cancellationToken = default);

    /// <summary>The per-subject practical fee of the schedule, 0 when not set up.</summary>
    Task<decimal> PracticalSubjectFeeAsync(int examScheduleId, CancellationToken cancellationToken = default);

    /// <summary>The late (extended date) charge of the schedule, 0 when not set up. Whether the late window is open is the caller's call.</summary>
    Task<decimal> LateFeeAsync(int examScheduleId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The fee for issuing a certificate of the given type to the given office: the active
    /// "Certificate" bill title whose name contains the type's display name. When the office
    /// keeps a title per level (Undergraduate/Graduate), <paramref name="levelName"/> picks it.
    /// Null when no such title exists.
    /// </summary>
    Task<ResolvedFee?> CertificateFeeAsync(int tenantId, IssuedDocumentType type, string? levelName = null, CancellationToken cancellationToken = default);
}
