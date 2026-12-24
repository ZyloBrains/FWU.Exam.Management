using System.Globalization;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// Phase 5 steps 4 and 5 of the FWUEMIS import. The comparison reads the same preview that
/// publishing writes from (<see cref="IPublishResultsService.GetPreviewAsync"/>), so a form
/// that agrees here would be published with the FWUEMIS figures. Runs under whatever tenant
/// context the caller set; the command-line run uses the central office, which sees every form.
/// </summary>
public class LegacyResultComparisonService(
    AppDbContext context,
    IPublishResultsService publishResultsService) : ILegacyResultComparisonService
{
    public async Task<List<LegacyResultTargetDto>> GetTargetsAsync(CancellationToken cancellationToken = default)
    {
        return await context.ExamRegistrations
            .AsNoTracking()
            .Where(er => er.IsActive && er.LegacyExamRegistrationId != null)
            .GroupBy(er => new { er.ExamScheduleId, er.CollegeId })
            .Select(g => new LegacyResultTargetDto
            {
                ExamScheduleId = g.Key.ExamScheduleId,
                CollegeId = g.Key.CollegeId,
                LegacyForms = g.Count()
            })
            .OrderBy(t => t.ExamScheduleId).ThenBy(t => t.CollegeId)
            .ToListAsync(cancellationToken);
    }

    public async Task<(LegacyResultComparisonSummaryDto Summary, List<LegacyResultDifferenceDto> Differences)> CompareAsync(
        int examScheduleId, int collegeId, CancellationToken cancellationToken = default)
    {
        var summary = new LegacyResultComparisonSummaryDto { ExamScheduleId = examScheduleId, CollegeId = collegeId };
        var differences = new List<LegacyResultDifferenceDto>();

        // What FWUEMIS said about every active legacy form of the pair.
        var legacyForms = await context.ExamRegistrations
            .AsNoTracking()
            .Where(er => er.ExamScheduleId == examScheduleId && er.CollegeId == collegeId
                      && er.IsActive && er.LegacyExamRegistrationId != null)
            .Select(er => new LegacyForm(er.Id, er.LegacyExamRegistrationId, er.SymbolNumber ?? er.ExamRollNumber,
                er.LegacyResultStatus, er.Sgpa))
            .ToListAsync(cancellationToken);

        summary.HasPublishedRecords = await context.ResultRecords
            .AsNoTracking()
            .AnyAsync(r => r.ExamScheduleId == examScheduleId && r.CollegeId == collegeId, cancellationToken);

        if (legacyForms.Count == 0)
            return (summary, differences);

        var preview = await publishResultsService.GetPreviewAsync(examScheduleId, collegeId);
        if (preview == null)
        {
            summary.Error = "Exam schedule or college not found.";
            summary.NotInPreview = legacyForms.Count;
            return (summary, differences);
        }

        summary.ExamScheduleName = preview.ExamScheduleName;
        summary.CollegeName = preview.CollegeName;
        summary.ConfirmedCount = preview.ConfirmedCount;
        summary.NotPublishedHereCount = preview.NotPublishedHereCount;

        var byForm = preview.Students.ToDictionary(s => s.ExamRegistrationId);

        foreach (var form in legacyForms)
        {
            if (!byForm.TryGetValue(form.Id, out var computed))
            {
                summary.NotInPreview++;
                continue;
            }

            if (computed.Subjects.Count == 0)
            {
                // No marks imported yet for this form: the preview says Pass by default, which
                // means nothing. Counted, not compared.
                summary.WithoutMarks++;
                continue;
            }

            summary.FormsCompared++;

            var legacyStatus = NormaliseStatus(form.LegacyResultStatus);
            var legacySgpa = ParseSgpa(form.Sgpa);
            if (legacyStatus == null && legacySgpa == null)
            {
                summary.WithoutLegacyValues++;
                continue;
            }

            var reasons = new List<string>();

            if (legacySgpa.HasValue)
            {
                var computedGpa = computed.GPA.HasValue ? Math.Round(computed.GPA.Value, 2) : (decimal?)null;
                if (computedGpa.HasValue && computedGpa.Value == legacySgpa.Value)
                    summary.SgpaEqual++;
                else
                {
                    summary.SgpaDiffers++;
                    reasons.Add(computedGpa.HasValue
                        ? $"SGPA {legacySgpa.Value:0.00} vs {computedGpa.Value:0.00}"
                        : $"SGPA {legacySgpa.Value:0.00} vs none computed");
                }
            }

            if (legacyStatus != null)
            {
                var computedStatus = NormaliseStatus(computed.Result);
                if (computedStatus != null && string.Equals(computedStatus, legacyStatus, StringComparison.OrdinalIgnoreCase))
                    summary.ResultEqual++;
                else
                {
                    summary.ResultDiffers++;
                    reasons.Add($"status {legacyStatus} vs {computedStatus ?? "none"}");
                }
            }

            if (reasons.Count > 0)
            {
                differences.Add(new LegacyResultDifferenceDto
                {
                    ExamRegistrationId = form.Id,
                    LegacyExamRegistrationId = form.LegacyExamRegistrationId,
                    ExamScheduleId = examScheduleId,
                    CollegeId = collegeId,
                    SymbolNumber = computed.SymbolNumber ?? form.Symbol,
                    LegacySgpa = form.Sgpa?.Trim(),
                    ComputedGpa = computed.GPA,
                    LegacyResultStatus = legacyStatus,
                    ComputedResult = computed.Result,
                    Reason = string.Join("; ", reasons)
                });
            }
        }

        return (summary, differences);
    }

    public async Task<LegacyResultPublishOutcomeDto> PublishMissingAsync(int examScheduleId, int collegeId, string publishedBy,
        CancellationToken cancellationToken = default)
    {
        var outcome = new LegacyResultPublishOutcomeDto { ExamScheduleId = examScheduleId, CollegeId = collegeId };

        var hasRecords = await context.ResultRecords
            .AsNoTracking()
            .AnyAsync(r => r.ExamScheduleId == examScheduleId && r.CollegeId == collegeId, cancellationToken);

        if (hasRecords)
        {
            outcome.Message = "Result records already exist for this schedule and college; nothing published.";
            return outcome;
        }

        outcome.Attempted = true;
        var result = await publishResultsService.PublishResultsAsync(examScheduleId, collegeId, publishedBy);
        outcome.Published = result.Success;
        outcome.RecordsCreated = result.RecordsCreated;
        outcome.Message = result.Message;
        return outcome;
    }

    public async Task<LegacyResultComparisonRunDto> RunAllAsync(bool publishMissing, string publishedBy,
        Action<string>? progress = null, int? limit = null, CancellationToken cancellationToken = default)
    {
        var run = new LegacyResultComparisonRunDto();
        var targets = await GetTargetsAsync(cancellationToken);
        if (limit is > 0 && targets.Count > limit.Value)
            targets = targets.Take(limit.Value).ToList();
        run.Targets = targets.Count;

        var done = 0;
        foreach (var target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LegacyResultComparisonSummaryDto summary;
            try
            {
                var (s, differences) = await CompareAsync(target.ExamScheduleId, target.CollegeId, cancellationToken);
                summary = s;
                run.Differences.AddRange(differences);

                if (publishMissing)
                {
                    var outcome = await PublishMissingAsync(target.ExamScheduleId, target.CollegeId, publishedBy, cancellationToken);
                    summary.PublishAttempted = outcome.Attempted;
                    summary.Published = outcome.Published;
                    summary.RecordsCreated = outcome.RecordsCreated;
                    summary.PublishMessage = outcome.Message;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One bad pair must not stop the run over thousands; the error travels in the summary.
                summary = new LegacyResultComparisonSummaryDto
                {
                    ExamScheduleId = target.ExamScheduleId,
                    CollegeId = target.CollegeId,
                    NotInPreview = target.LegacyForms,
                    Error = ex.GetBaseException().Message
                };
            }

            run.Summaries.Add(summary);
            done++;
            if (progress != null && (done % 100 == 0 || done == targets.Count))
                progress($"{done}/{targets.Count} pairs; forms compared {run.FormsCompared}, SGPA differs {run.SgpaDiffers}, status differs {run.ResultDiffers}"
                         + (publishMissing ? $", published {run.Published}, refused {run.PublishRefused}" : "")
                         + (run.Errors > 0 ? $", errors {run.Errors}" : ""));
        }

        return run;
    }

    /// <summary>FWUEMIS wrote Pass, Fail and DNS with stray spaces; the application writes Pass and Fail.</summary>
    private static string? NormaliseStatus(string? status)
    {
        var trimmed = status?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        if (trimmed.Equals("Pass", StringComparison.OrdinalIgnoreCase)) return "Pass";
        if (trimmed.Equals("Fail", StringComparison.OrdinalIgnoreCase)) return "Fail";
        return trimmed.ToUpperInvariant();
    }

    /// <summary>FWUEMIS SGPA is text such as "2.59"; anything that is not a number counts as absent.</summary>
    private static decimal? ParseSgpa(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        return decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? Math.Round(value, 2)
            : null;
    }

    private sealed record LegacyForm(int Id, int? LegacyExamRegistrationId, string? Symbol, string? LegacyResultStatus, string? Sgpa);
}
