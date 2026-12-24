using FWU.Exam.Management.Application.DTOs;

namespace FWU.Exam.Management.Application.Interfaces;

/// <summary>
/// Phase 5 steps 4 and 5 of the FWUEMIS import: recompute every legacy student's result with
/// the application's own publishing preview, compare it with what FWUEMIS recorded on the form
/// (LegacyResultStatus, Sgpa), and publish the result records of the schedule and college pairs
/// that have none. Nothing confirmed is republished: PublishResultsAsync keeps its lock.
/// </summary>
public interface ILegacyResultComparisonService
{
    /// <summary>Distinct (exam schedule, college) pairs of active forms carried from FWUEMIS.</summary>
    Task<List<LegacyResultTargetDto>> GetTargetsAsync(CancellationToken cancellationToken = default);

    /// <summary>Compares the legacy forms of one pair; the differences are returned alongside the summary.</summary>
    Task<(LegacyResultComparisonSummaryDto Summary, List<LegacyResultDifferenceDto> Differences)> CompareAsync(
        int examScheduleId, int collegeId, CancellationToken cancellationToken = default);

    /// <summary>Publishes the pair only when it has no result record yet.</summary>
    Task<LegacyResultPublishOutcomeDto> PublishMissingAsync(int examScheduleId, int collegeId, string publishedBy,
        CancellationToken cancellationToken = default);

    /// <summary>Compares every target (or the first <paramref name="limit"/>) and, when asked, publishes the pairs without records.</summary>
    Task<LegacyResultComparisonRunDto> RunAllAsync(bool publishMissing, string publishedBy,
        Action<string>? progress = null, int? limit = null, CancellationToken cancellationToken = default);
}
