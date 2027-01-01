using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Entities.Subjects;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// Resolves the cohort (batch) context of exam registrations so marks entry can
/// present and grade the offering a partial/re-exam student actually registered
/// instead of the schedule year's curriculum. Partial forms belong to older
/// cohorts for which the batch academic year differs from the schedule year.
/// </summary>
public static class ExamRegistrationBinder
{
    public static bool IsReExamSchedule(ExamSchedule? schedule) =>
        schedule != null
        && schedule.ExamType != null
        && StudentDashboardService.IsReExamTypeStatic(schedule.ExamType.Name);

    /// <summary>
    /// Maps exam registration ids to their batch academic year id. Resolved from
    /// the payment voucher's student registration first (the authoritative link
    /// for online forms), then through semester enrollment → admission.
    /// </summary>
    public static async Task<Dictionary<int, int>> ResolveBatchAcademicYearIdsAsync(
        AppDbContext context, IReadOnlyCollection<int> examRegistrationIds)
    {
        var result = new Dictionary<int, int>();
        if (examRegistrationIds is not { Count: > 0 })
            return result;

        var ids = examRegistrationIds.Distinct().ToList();

        var voucherLinks = await context.ExamRegistrations
            .AsNoTracking()
            .Where(er => ids.Contains(er.Id) && er.ApplicationVoucherId != null)
            .Select(er => new { er.Id, er.ApplicationVoucherId })
            .ToListAsync();

        var voucherIds = voucherLinks
            .Where(v => v.ApplicationVoucherId.HasValue)
            .Select(v => v.ApplicationVoucherId!.Value)
            .Distinct()
            .ToList();

        if (voucherIds.Count > 0)
        {
            var srByVoucher = await context.ApplicationVouchers!
                .AsNoTracking()
                .Where(v => voucherIds.Contains(v.Id) && v.StudentRegistrationId != null)
                .Select(v => new { v.Id, v.StudentRegistrationId })
                .ToDictionaryAsync(v => v.Id, v => v.StudentRegistrationId!.Value);

            var srIds = srByVoucher.Values.Distinct().ToList();
            var yearBySr = srIds.Count > 0
                ? await context.StudentRegistrations!
                    .AsNoTracking()
                    .Where(sr => srIds.Contains(sr.Id) && sr.AcademicYearId > 0)
                    .ToDictionaryAsync(sr => sr.Id, sr => sr.AcademicYearId)
                : new Dictionary<int, int>();

            foreach (var link in voucherLinks)
            {
                if (link.ApplicationVoucherId.HasValue
                    && srByVoucher.TryGetValue(link.ApplicationVoucherId.Value, out var srId)
                    && yearBySr.TryGetValue(srId, out var yearId))
                {
                    result[link.Id] = yearId;
                }
            }
        }

        var remaining = ids.Where(id => !result.ContainsKey(id)).ToList();
        if (remaining.Count == 0)
            return result;

        var enrollments = await context.Set<SemesterEnrollment>()
            .AsNoTracking()
            .Include(se => se.StudentAdmission)
            .Include(se => se.ExamRegistrations)
            .Where(se => se.ExamRegistrations!.Any(er => remaining.Contains(er.Id)))
            .ToListAsync();

        var admissionIds = enrollments
            .Where(se => se.StudentAdmission != null)
            .Select(se => se.StudentAdmission!.Id)
            .Distinct()
            .ToList();

        var yearByAdmission = new Dictionary<int, int>();
        if (admissionIds.Count > 0)
        {
            yearByAdmission = await context.StudentRegistrations!
                .AsNoTracking()
                .Where(sr => sr.StudentAdmissionId != null
                          && admissionIds.Contains(sr.StudentAdmissionId!.Value)
                          && sr.AcademicYearId > 0)
                .ToDictionaryAsync(sr => sr.StudentAdmissionId!.Value, sr => sr.AcademicYearId);
        }

        foreach (var enrollment in enrollments)
        {
            if (enrollment.StudentAdmission == null || enrollment.ExamRegistrations == null) continue;
            if (!yearByAdmission.TryGetValue(enrollment.StudentAdmission.Id, out var yearId)) continue;

            foreach (var er in enrollment.ExamRegistrations.Where(er => remaining.Contains(er.Id)))
                result.TryAdd(er.Id, yearId);
        }

        return result;
    }

    /// <summary>
    /// Maps exam registration ids to their batch curriculum version id using the
    /// student's batch academic year (falls back to null when no version applies).
    /// </summary>
    public static async Task<Dictionary<int, int?>> ResolveBatchVersionIdsAsync(
        AppDbContext context, int programId, IReadOnlyDictionary<int, int> batchYears)
    {
        var result = new Dictionary<int, int?>();
        if (batchYears.Count == 0)
            return result;

        var versionByYear = new Dictionary<int, int>();
        foreach (var year in batchYears.Values.Distinct())
        {
            var versionId = await CurriculumVersionResolver.ResolveAsync(context, programId, year);
            if (versionId.HasValue)
                versionByYear[year] = versionId.Value;
        }

        foreach (var kvp in batchYears)
            result[kvp.Key] = versionByYear.TryGetValue(kvp.Value, out var v) ? v : null;

        return result;
    }

    /// <summary>
    /// Maps exam registration ids to the grading scheme id bound to their batch
    /// academic year (year-specific wins over a year-agnostic scheme).
    /// </summary>
    public static async Task<Dictionary<int, int?>> ResolveBatchSchemeIdsAsync(
        AppDbContext context, int programId, IReadOnlyDictionary<int, int> batchYears)
    {
        var result = new Dictionary<int, int?>();
        if (batchYears.Count == 0)
            return result;

        var years = batchYears.Values.Distinct().ToList();

        var rows = await context.GradingSchemePrograms
            .AsNoTracking()
            .Where(gsp => gsp.ProgramId == programId
                       && gsp.IsActive
                       && (gsp.AcademicYearId == null || gsp.AcademicYearId != null && years.Contains(gsp.AcademicYearId.Value)))
            .Select(gsp => new { gsp.AcademicYearId, gsp.GradingSchemeId })
            .ToListAsync();

        var schemeByYear = new Dictionary<int, int>();
        foreach (var year in years)
        {
            var schemeId = rows
                .Where(r => r.AcademicYearId == null || r.AcademicYearId == year)
                .OrderByDescending(r => r.AcademicYearId.HasValue)
                .ThenByDescending(r => r.GradingSchemeId)
                .Select(r => r.GradingSchemeId)
                .FirstOrDefault();
            if (schemeId > 0)
                schemeByYear[year] = schemeId;
        }

        foreach (var kvp in batchYears)
            result[kvp.Key] = schemeByYear.TryGetValue(kvp.Value, out var s) ? s : null;

        return result;
    }

    /// <summary>
    /// The student an exam form belongs to: its own student key, or for forms created
    /// before that key existed, the student on its payment voucher. Null when neither
    /// is known. It is never worked out from college, program or name.
    /// </summary>
    public static async Task<int?> ResolveStudentRegistrationIdAsync(AppDbContext context, ExamRegistration registration)
    {
        if (registration.StudentRegistrationId.HasValue)
            return registration.StudentRegistrationId;

        if (!registration.ApplicationVoucherId.HasValue)
            return null;

        return await context.ApplicationVouchers
            .AsNoTracking()
            .Where(v => v.Id == registration.ApplicationVoucherId.Value)
            .Select(v => v.StudentRegistrationId)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// The newest active result this same student holds for a subject in the given
    /// earlier schedules: the row a re-exam form carries marks forward from. Without
    /// a known student nothing is returned, so a form never starts with a classmate's
    /// marks.
    /// </summary>
    public static async Task<ExamSubjectResult?> FindPreviousResultForStudentAsync(
        AppDbContext context, int? studentRegistrationId, int subjectOfferingId, IReadOnlyCollection<int>? previousScheduleIds)
    {
        if (studentRegistrationId is not int studentId || previousScheduleIds is not { Count: > 0 })
            return null;

        return await context.ExamSubjectResults
            .AsNoTracking()
            .Where(esr => esr.SubjectOfferingId == subjectOfferingId
                       && esr.ExamScheduleId != null
                       && previousScheduleIds.Contains(esr.ExamScheduleId.Value)
                       && esr.IsActive
                       && esr.ExamRegistration != null
                       && esr.ExamRegistration.IsActive
                       && (esr.ExamRegistration.StudentRegistrationId == studentId
                           || (esr.ExamRegistration.StudentRegistrationId == null
                               && esr.ExamRegistration.ApplicationVoucher != null
                               && esr.ExamRegistration.ApplicationVoucher.StudentRegistrationId == studentId)))
            .OrderByDescending(esr => esr.Id)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// The latest internal mark each student got for a subject in an exam before the given
    /// re-exam, by exam registration id. Subjects are matched by code, ignoring spaces: a re-exam
    /// form often points at another curriculum's offering of the same subject ("EE 244" and
    /// "EE244"). A form without a known student gets nothing. The earlier form may sit in another
    /// office's tenant, so query filters are off; rows are tied to the student instead.
    /// </summary>
    public static async Task<Dictionary<int, PreviousInternalMarkDto>> FindPreviousInternalMarksAsync(
        AppDbContext context, ExamSchedule schedule, SubjectOffering offering, IReadOnlyCollection<int> examRegistrationIds)
    {
        var result = new Dictionary<int, PreviousInternalMarkDto>();
        if (examRegistrationIds.Count == 0)
            return result;

        var code = (await context.SubjectCatalogs
            .IgnoreQueryFilters()
            .Where(sc => sc.Id == offering.SubjectCatalogId)
            .Select(sc => sc.SubjectCode)
            .FirstOrDefaultAsync())?.Replace(" ", "");
        if (string.IsNullOrEmpty(code))
            return result;

        var students = await context.ExamRegistrations
            .AsNoTracking()
            .Where(er => examRegistrationIds.Contains(er.Id))
            .Select(er => new
            {
                er.Id,
                StudentId = er.StudentRegistrationId
                    ?? (er.ApplicationVoucher != null ? er.ApplicationVoucher.StudentRegistrationId : null)
            })
            .Where(x => x.StudentId != null)
            .ToListAsync();
        var studentIds = students.Select(s => s.StudentId!.Value).Distinct().ToList();
        if (studentIds.Count == 0)
            return result;

        var candidates = await context.ExamSubjectResults
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(esr => esr.IsActive
                       && esr.ObtainedMarksTheoryInternal != null
                       && esr.ExamScheduleId != schedule.Id
                       && esr.ExamRegistration!.IsActive
                       && esr.ExamRegistration.ExamScheduleId != schedule.Id
                       && esr.SubjectOffering!.SubjectCatalog!.SubjectCode.Replace(" ", "") == code)
            .Select(esr => new
            {
                esr.Id,
                StudentId = esr.ExamRegistration!.StudentRegistrationId
                    ?? (esr.ExamRegistration.ApplicationVoucher != null
                        ? esr.ExamRegistration.ApplicationVoucher.StudentRegistrationId
                        : null),
                Mark = esr.ObtainedMarksTheoryInternal!.Value,
                FullMarks = esr.SubjectOffering!.InternalTheoryFullMarks,
                ExamTypeName = esr.ExamRegistration.ExamSchedule!.ExamType!.Name,
                esr.ExamRegistration.ExamSchedule.StartDate,
                YearName = esr.ExamRegistration.ExamSchedule.SemesterInstance!.AcademicYear!.AcademicYearName
            })
            .Where(x => x.StudentId != null && studentIds.Contains(x.StudentId.Value))
            .ToListAsync();

        var scheduleYearName = await context.AcademicYears
            .IgnoreQueryFilters()
            .Where(ay => ay.Id == schedule.SemesterInstance!.AcademicYearId)
            .Select(ay => ay.AcademicYearName)
            .FirstOrDefaultAsync();
        var scheduleYear = ExamYear(schedule.StartDate, scheduleYearName);

        // Row ids do not follow time (older exams were imported later), so the exam's year and date decide.
        var latest = candidates
            .Select(c => new { Row = c, Year = ExamYear(c.StartDate, c.YearName) })
            .Where(c => c.Year < scheduleYear
                     || (c.Year == scheduleYear
                         && !(c.Row.StartDate.HasValue && schedule.StartDate.HasValue
                              && c.Row.StartDate > schedule.StartDate)))
            .GroupBy(c => c.Row.StudentId!.Value)
            .ToDictionary(g => g.Key, g => g
                .OrderByDescending(c => c.Year)
                .ThenByDescending(c => c.Row.StartDate)
                .ThenByDescending(c => c.Row.Id)
                .First().Row);

        foreach (var student in students)
        {
            if (!latest.TryGetValue(student.StudentId!.Value, out var previous)) continue;

            var nowFull = offering.InternalTheoryFullMarks;
            result[student.Id] = new PreviousInternalMarkDto
            {
                Mark = previous.Mark,
                FullMarks = previous.FullMarks,
                ExamName = $"{previous.ExamTypeName} {previous.YearName}".Trim(),
                CanFillIn = previous.FullMarks == nowFull && (nowFull == null || previous.Mark <= nowFull)
            };
        }

        return result;
    }

    /// <summary>
    /// The year an exam was held. The start date comes first: a partial exam can carry its
    /// batch's academic year (2024) and still be held years later (November 2026).
    /// </summary>
    private static int ExamYear(DateOnly? startDate, string? yearName) =>
        startDate?.Year ??
        (int.TryParse(yearName?.Trim().Split('/', '-')[0], out var year) ? year : 0);

    /// <summary>
    /// Distinct subject offerings that have an active marks row registered on the
    /// schedule. These may belong to older curriculum versions than the schedule
    /// resolves to, which is exactly why partial schedules need them surfaced.
    /// </summary>
    public static async Task<List<SubjectOffering>> GetRegisteredSubjectOfferingsAsync(
        AppDbContext context, int examScheduleId)
    {
        var offeringIds = await context.ExamSubjectResults
            .AsNoTracking()
            .Where(esr => esr.ExamScheduleId == examScheduleId && esr.IsActive)
            .Select(esr => esr.SubjectOfferingId)
            .Distinct()
            .ToListAsync();

        if (offeringIds.Count == 0)
            return [];

        return await context.SubjectOfferings
            .AsNoTracking()
            .Include(so => so.SubjectCatalog)
            .Include(so => so.CurriculumVersion)
                .ThenInclude(cv => cv!.EffectiveAcademicYear)
            .Include(so => so.Semester)
            .Where(so => offeringIds.Contains(so.Id))
            .OrderBy(so => so.DisplayOrder)
            .ThenBy(so => so.Id)
            .ToListAsync();
    }
}