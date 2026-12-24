using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.RegularExpressions;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Entities.Payments;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Helpers;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// Prices fees from the bill-title catalogue (FWUEMIS FeeName/FeeDetail), falling back to the
/// amounts typed on the exam schedule so a schedule with no linked title is charged exactly as
/// before. Schedule and title reads ignore the tenant filter: students pay in their own
/// tenant context, and the linked title belongs to the schedule's office anyway.
/// </summary>
public sealed class FeeResolver(AppDbContext context) : IFeeResolver
{
    /// <summary>The bill-title category of certificate fees.</summary>
    public const string CertificateCategory = "Certificate";

    public async Task<ScheduleFees> ScheduleFeesAsync(int examScheduleId, CancellationToken cancellationToken = default)
    {
        var all = await ScheduleFeesAsync([examScheduleId], cancellationToken);
        return all.TryGetValue(examScheduleId, out var fees) ? fees : ScheduleFees.None;
    }

    public async Task<IReadOnlyDictionary<int, ScheduleFees>> ScheduleFeesAsync(IReadOnlyCollection<int> examScheduleIds, CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<int, ScheduleFees>();
        if (examScheduleIds.Count == 0)
            return result;

        var ids = examScheduleIds.Distinct().ToList();
        var schedules = await context.ExamSchedules
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(es => ids.Contains(es.Id))
            .Select(es => new
            {
                es.Id,
                es.ExamFee,
                es.PracticalSubjectFee,
                es.ExtendedDateCharge,
                es.ExamFeeBillTitleId,
                es.PracticalFeeBillTitleId,
                es.LateFeeBillTitleId
            })
            .ToListAsync(cancellationToken);

        var titleIds = schedules
            .SelectMany(s => new[] { s.ExamFeeBillTitleId, s.PracticalFeeBillTitleId, s.LateFeeBillTitleId })
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        var titles = titleIds.Count == 0
            ? new Dictionary<int, BillTitle>()
            : await context.Set<BillTitle>()
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(b => titleIds.Contains(b.Id))
                .ToDictionaryAsync(b => b.Id, cancellationToken);

        var today = Today();
        foreach (var s in schedules)
        {
            result[s.Id] = new ScheduleFees(
                Resolve(titles, s.ExamFeeBillTitleId, s.ExamFee, today, practical: false),
                Resolve(titles, s.PracticalFeeBillTitleId, s.PracticalSubjectFee, today, practical: true),
                Resolve(titles, s.LateFeeBillTitleId, s.ExtendedDateCharge, today, practical: false));
        }

        return result;
    }

    public async Task<decimal> ExamFeeAsync(int examScheduleId, CancellationToken cancellationToken = default) =>
        (await ScheduleFeesAsync(examScheduleId, cancellationToken)).ExamFee?.Amount ?? 0m;

    public async Task<decimal> PracticalSubjectFeeAsync(int examScheduleId, CancellationToken cancellationToken = default) =>
        (await ScheduleFeesAsync(examScheduleId, cancellationToken)).PracticalSubjectFee?.Amount ?? 0m;

    public async Task<decimal> LateFeeAsync(int examScheduleId, CancellationToken cancellationToken = default) =>
        (await ScheduleFeesAsync(examScheduleId, cancellationToken)).LateFee?.Amount ?? 0m;

    public async Task<ResolvedFee?> CertificateFeeAsync(int tenantId, IssuedDocumentType type, string? levelName = null, CancellationToken cancellationToken = default)
    {
        var typeName = DisplayName(type);
        var candidates = await context.Set<BillTitle>()
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(b => b.TenantId == tenantId
                        && b.IsActive
                        && b.Category == CertificateCategory
                        && b.Amount != null
                        && b.BillTitleName.Contains(typeName))
            .ToListAsync(cancellationToken);

        var today = Today();
        var inForce = candidates.Where(b => InForce(b, today)).ToList();
        if (inForce.Count == 0)
            return null;

        // A title per level ("Transcript Fee (Undergraduate)", "Transcript Fee (Graduate)") is
        // matched on the whole word, so "Graduate" never picks the undergraduate title. With
        // no level match the plainest (shortest) name wins, then the oldest row.
        BillTitle? pick = null;
        var level = levelName?.Trim();
        if (!string.IsNullOrEmpty(level))
        {
            pick = inForce
                .Where(b => Words(b.BillTitleName).Contains(level, StringComparer.OrdinalIgnoreCase))
                .OrderBy(b => b.BillTitleName.Length)
                .ThenBy(b => b.Id)
                .FirstOrDefault();
        }

        pick ??= inForce.OrderBy(b => b.BillTitleName.Length).ThenBy(b => b.Id).First();
        return new ResolvedFee(pick.Amount!.Value, pick.Id, pick.BillTitleName);
    }

    /// <summary>A title prices a fee only while active and inside its applicable/through dates (either end open when null).</summary>
    public static bool InForce(BillTitle title, DateTime today) =>
        title.IsActive
        && (title.ApplicableDate == null || title.ApplicableDate.Value.Date <= today)
        && (title.ThroughDate == null || title.ThroughDate.Value.Date >= today);

    /// <summary>The display name of the document type (its [Display] attribute), the text a certificate title's name must contain.</summary>
    public static string DisplayName(IssuedDocumentType type)
    {
        var member = typeof(IssuedDocumentType).GetField(type.ToString());
        var display = member?.GetCustomAttribute<DisplayAttribute>();
        return display?.GetName() ?? type.ToString();
    }

    private static ResolvedFee? Resolve(IReadOnlyDictionary<int, BillTitle> titles, int? titleId, decimal? scheduleAmount, DateTime today, bool practical)
    {
        if (titleId.HasValue && titles.TryGetValue(titleId.Value, out var title) && InForce(title, today))
        {
            // The practical link may use the title's PracticalFee column when it carries no Amount.
            var amount = practical ? title.Amount ?? title.PracticalFee : title.Amount;
            if (amount.HasValue)
                return new ResolvedFee(amount.Value, title.Id, title.BillTitleName);
        }

        return scheduleAmount.HasValue ? new ResolvedFee(scheduleAmount.Value, null, null) : null;
    }

    private static DateTime Today() => NepalClock.Today.ToDateTime(TimeOnly.MinValue);

    private static string[] Words(string name) =>
        Regex.Split(name, "[^A-Za-z]+").Where(w => w.Length > 0).ToArray();
}
