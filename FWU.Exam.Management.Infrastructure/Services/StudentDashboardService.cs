using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Helpers;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Payments;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Entities.Subjects;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Extensions;
using Microsoft.EntityFrameworkCore;

using Microsoft.Extensions.Logging;

namespace FWU.Exam.Management.Infrastructure.Services;

public class StudentDashboardService(
    AppDbContext context,
    IUserContext userContext,
    ILogger<StudentDashboardService> logger,
    IKhaltiService khaltiService) : IStudentDashboardService
{
    // The service is scoped to one request. The registration-id chain is otherwise
    // re-executed once per schedule per helper in the Exam Forms listing.
    private readonly Dictionary<string, List<int>> _studentExamRegistrationIdsCache = new(StringComparer.Ordinal);

    // Exam Forms / Dashboard evaluate eligibility once per re-exam schedule, and
    // PayExamFee calls both helpers again. Memoize the per-semester answers for the
    // lifetime of the request instead of re-running the same result query N times.
    private readonly Dictionary<(string UserId, int SemesterId, int ProgramId), List<ExamSubjectResult>> _latestResultsCache = [];
    private readonly Dictionary<(string UserId, int SemesterId, int ProgramId), bool> _hasAnyResultsCache = [];

    // Dashboard, Profile, PayExamFee, ApplyAgain and several helpers all resolve
    // the same admission for the signed-in user within one request.
    private readonly Dictionary<string, StudentAdmission?> _studentAdmissionCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StudentAdmission?> _admissionByAppUserCache = new(StringComparer.Ordinal);

    private void InvalidateSemesterResultCaches()
    {
        _latestResultsCache.Clear();
        _hasAnyResultsCache.Clear();
    }

    private void InvalidateAdmissionCaches(string userId)
    {
        _studentAdmissionCache.Remove(userId);
        _admissionByAppUserCache.Remove(userId);
    }

    private async Task<StudentAdmission?> FindAdmissionByAppUserIdAsync(string userId)
    {
        if (_admissionByAppUserCache.TryGetValue(userId, out var cached))
            return cached;

        // Preserve the old admission choice: prefer an active row, then the newest.
        var admission = await context.StudentAdmissions!
            .AsNoTracking()
            .OrderByDescending(sa => sa.IsActive)
            .ThenByDescending(sa => sa.Id)
            .FirstOrDefaultAsync(sa => sa.AppUserId == userId);

        _admissionByAppUserCache[userId] = admission;
        return admission;
    }

    public async Task<StudentRegistration?> GetStudentRegistrationByEmailAsync(string email)
    {
        return await RegistrationQuery()
            .FirstOrDefaultAsync(s => s.Email != null && s.Email == email);
    }

    public async Task<StudentRegistration?> GetStudentRegistrationByUserIdAsync(string userId)
    {
        var admission = await FindAdmissionByAppUserIdAsync(userId);
        if (admission != null)
        {
            var registration = await RegistrationQuery()
                .FirstOrDefaultAsync(s => s.StudentAdmissionId == admission.Id);
            if (registration != null) return registration;
        }

        var user = await context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null) return null;

        // Students authenticate with their registration number (UserName == RegistrationNumber),
        // so fall back to that link before trying email.
        if (!string.IsNullOrWhiteSpace(user.UserName))
        {
            var byRegistrationNumber = await RegistrationQuery()
                .FirstOrDefaultAsync(s => s.RegistrationNumber != null && s.RegistrationNumber == user.UserName);
            if (byRegistrationNumber != null) return byRegistrationNumber;
        }

        return user.Email == null ? null : await GetStudentRegistrationByEmailAsync(user.Email);
    }

    private IQueryable<StudentRegistration> RegistrationQuery() =>
        context.StudentRegistrations!
            .AsNoTracking()
            .Include(s => s.AcademicYear)
            .Include(s => s.Level)
            .Include(s => s.College)
            .Include(s => s.Gender)
            .Include(s => s.StudentCategory)
            .Include(s => s.Ethnicity)
            .Include(s => s.PermanentAddress).ThenInclude(a => a!.LocalLevel).ThenInclude(l => l!.District).ThenInclude(d => d!.Province)
            .Include(s => s.CurrentAddress).ThenInclude(a => a!.LocalLevel).ThenInclude(l => l!.District).ThenInclude(d => d!.Province);

    public async Task<List<ExamSchedule>> GetExamSchedulesForStudentAsync(StudentRegistration student, string userId)
    {
        var enrolledSemesterInstanceIds = await context.SemesterEnrollments!
            .AsNoTracking()
            .Where(se => se.StudentAdmissionId == student.StudentAdmissionId
                      && se.EnrollmentStatus == StudentEnrollmentStatus.Active)
            .Select(se => (int?)se.SemesterInstanceId)
            .Distinct()
            .ToListAsync();

        if (enrolledSemesterInstanceIds.Count == 0) return [];

        var enrolledSemesterNumbers = await context.SemesterInstances!
            .AsNoTracking()
            .Where(si => enrolledSemesterInstanceIds.Contains(si.Id) && si.Semester != null)
            .Select(si => (int?)si.Semester!.Number)
            .Distinct()
            .ToListAsync();
        var maxEnrolledSemesterNumber = enrolledSemesterNumbers.Count > 0 ? enrolledSemesterNumbers.Max() : null;

        var query = context.ExamSchedules!
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Include(es => es.ExamType)
            .Include(es => es.Program)
            .Include(es => es.Level)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Where(es => es.IsActive
                      && es.ProgramId == student.ProgramId
                      && es.ExamType!.Name != "Entrance");

        if (student.LevelId != 0)
        {
            query = query.Where(es => es.LevelId == null || es.LevelId == student.LevelId);
        }

        var allSchedules = await query.ToListAsync();

        var today = DateOnly.FromDateTime(DateTime.Today);

        var filtered = new List<ExamSchedule>();
        foreach (var schedule in allSchedules)
        {
            // Date window visibility: a schedule is only shown once its start date has
            // arrived and until it ends (ExtendedDate overrides EndDate when set).
            if (schedule.StartDate.HasValue && schedule.StartDate.Value > today)
                continue;

            DateOnly? effectiveEnd = schedule.ExtendedDate.HasValue
                ? DateOnly.FromDateTime(schedule.ExtendedDate.Value)
                : schedule.EndDate;
            if (effectiveEnd.HasValue && effectiveEnd.Value < today)
                continue;

            if (IsReExamType(schedule.ExamType?.Name))
            {
                // Re-exam/partial forms target papers of completed or current semesters.
                // Allow schedules at or below the student's highest enrolled semester;
                // cross-cohort partials may use a different semester instance/academic
                // year than the student's enrollment. Eligibility requires recorded
                // failures, or no result history at all for that semester (legacy data).
                if (maxEnrolledSemesterNumber == null)
                    continue;

                var scheduleSemesterNumber = schedule.SemesterInstance!.Semester!.Number;
                if (scheduleSemesterNumber > maxEnrolledSemesterNumber.Value)
                    continue;

                if (!await IsEligibleForReExamAsync(userId, schedule, student))
                    continue;
            }
            else if (!enrolledSemesterInstanceIds.Contains(schedule.SemesterInstanceId))
            {
                // Regular forms follow current enrollment.
                continue;
            }

            filtered.Add(schedule);
        }

        return filtered;
    }

    // Single source of truth for schedule visibility; the controller gates use it
    // so direct-URL access obeys the same rules as the Exam Forms listing.
    public async Task<bool> IsScheduleVisibleToStudentAsync(StudentRegistration student, string userId, int examScheduleId)
    {
        var schedules = await GetExamSchedulesForStudentAsync(student, userId);
        return schedules.Any(s => s.Id == examScheduleId);
    }

    public async Task<List<SubjectOffering>> GetSubjectOfferingsForScheduleAsync(int examScheduleId)
    {
        var schedule = await context.ExamSchedules!
            .AsNoTracking()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(es => es.Id == examScheduleId);

        if (schedule == null) return new List<SubjectOffering>();

        var instance = await context.SemesterInstances!
            .AsNoTracking()
            .Where(si => si.Id == schedule.SemesterInstanceId)
            .Select(si => new { si.SemesterId, si.AcademicYearId })
            .FirstOrDefaultAsync();

        int? semesterNumber = null;
        if (instance != null)
        {
            semesterNumber = await context.Semesters
                .AsNoTracking()
                .Where(s => s.Id == instance.SemesterId)
                .Select(s => (int?)s.Number)
                .FirstOrDefaultAsync();
        }

        var curriculumVersionId = instance != null
            ? await CurriculumVersionResolver.ResolveAsync(context, schedule.ProgramId, instance.AcademicYearId)
            : null;

        var query = context.SubjectOfferings!
            .AsNoTracking()
            .Include(so => so.SubjectCatalog)
            .ThenInclude(sc => sc!.SubjectType)
            .Where(so => so.ProgramId == schedule.ProgramId
                      && so.IsActive
                      && so.Semester != null && so.Semester.Number == semesterNumber);

        if (curriculumVersionId.HasValue)
        {
            var versioned = await query.Where(so => so.CurriculumVersionId == curriculumVersionId.Value)
                .OrderBy(so => so.DisplayOrder).ToListAsync();
            if (versioned.Count > 0) return versioned;
        }

        return await query.Where(so => so.CurriculumVersionId == null)
            .OrderBy(so => so.DisplayOrder).ToListAsync();
    }

    // Re-exam forms are taken by students of older cohorts than the schedule's
    // academic year, so the free-selection list resolves from the STUDENT's
    // batch curriculum version (StudentRegistration.AcademicYearId) instead of
    // the schedule's. Fallback order: batch-version offerings → unversioned
    // offerings → the schedule's own resolution.
    public async Task<List<SubjectOffering>> GetReExamSelectableOfferingsAsync(int examScheduleId, string userId)
    {
        var schedule = await context.ExamSchedules!
            .AsNoTracking()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(es => es.Id == examScheduleId);
        if (schedule == null) return [];

        var instance = await context.SemesterInstances!
            .AsNoTracking()
            .Where(si => si.Id == schedule.SemesterInstanceId)
            .Select(si => new { si.SemesterId })
            .FirstOrDefaultAsync();
        if (instance == null) return [];

        var semesterNumber = await context.Semesters
            .AsNoTracking()
            .Where(s => s.Id == instance.SemesterId)
            .Select(s => (int?)s.Number)
            .FirstOrDefaultAsync();

        var registration = await GetStudentRegistrationByUserIdAsync(userId);
        var baseQuery = context.SubjectOfferings!
            .AsNoTracking()
            .Include(so => so.SubjectCatalog)
                .ThenInclude(sc => sc!.SubjectType)
            .Where(so => so.ProgramId == schedule.ProgramId
                      && so.IsActive
                      && so.Semester != null && so.Semester.Number == semesterNumber);

        int? batchAcademicYearId = registration != null && registration.AcademicYearId > 0
            ? registration.AcademicYearId
            : null;
        var batchVersionId = batchAcademicYearId.HasValue
            ? await CurriculumVersionResolver.ResolveAsync(context, schedule.ProgramId, batchAcademicYearId.Value)
            : null;

        if (batchVersionId.HasValue)
        {
            var versioned = await baseQuery.Where(so => so.CurriculumVersionId == batchVersionId.Value)
                .OrderBy(so => so.DisplayOrder).ToListAsync();
            if (versioned.Count > 0) return versioned;
        }

        var unversioned = await baseQuery.Where(so => so.CurriculumVersionId == null)
            .OrderBy(so => so.DisplayOrder).ToListAsync();
        if (unversioned.Count > 0) return unversioned;

        return await GetSubjectOfferingsForScheduleAsync(examScheduleId);
    }

    public async Task<List<SubjectOffering>> GetSubjectOfferingsForStudentAsync(string userId, int programId)
    {
        var admission = await ResolveStudentAdmissionAsync(userId);

        var query = context.SubjectOfferings!
            .AsNoTracking()
            .Include(so => so.SubjectCatalog)
                .ThenInclude(sc => sc!.SubjectType)
            .Include(so => so.Semester)
            .Where(so => so.ProgramId == programId && so.IsActive);

        var academicYearId = admission?.AcademicYearId;

        if (admission != null)
        {
            var enrollment = await context.Set<SemesterEnrollment>()
                .AsNoTracking()
                .Where(se => se.StudentAdmissionId == admission.Id
                          && se.EnrollmentStatus == StudentEnrollmentStatus.Active
                          && se.DropDate == null)
                .OrderByDescending(se => se.EnrolledDate)
                .Select(se => new { se.SemesterInstance!.SemesterId, se.SemesterInstance.AcademicYearId })
                .FirstOrDefaultAsync();

            if (enrollment?.SemesterId != null)
            {
                var enrolledVersionId = enrollment.AcademicYearId != 0
                    ? await CurriculumVersionResolver.ResolveAsync(context, programId, enrollment.AcademicYearId)
                    : null;

                var enrolledSemesterNumber = await context.Semesters
                    .AsNoTracking()
                    .Where(s => s.Id == enrollment.SemesterId)
                    .Select(s => (int?)s.Number)
                    .FirstOrDefaultAsync();

                var enrolledQuery = query
                    .Where(so => so.Semester != null && so.Semester.Number == enrolledSemesterNumber);

                if (enrolledVersionId.HasValue)
                {
                    var versioned = await enrolledQuery.Where(so => so.CurriculumVersionId == enrolledVersionId.Value)
                        .OrderBy(so => so.DisplayOrder).ToListAsync();
                    if (versioned.Count > 0) return versioned;
                }

                return await enrolledQuery.Where(so => so.CurriculumVersionId == null)
                    .OrderBy(so => so.DisplayOrder).ToListAsync();
            }
        }
        else
        {
            var user = await context.Users.FindAsync(userId);
            StudentRegistration? registration = null;
            if (user?.UserName != null)
            {
                registration = await context.StudentRegistrations!
                    .AsNoTracking()
                    .FirstOrDefaultAsync(sr => sr.RegistrationNumber == user.UserName);
            }
            if (registration == null && user?.Email != null)
            {
                registration = await context.StudentRegistrations!
                    .AsNoTracking()
                    .FirstOrDefaultAsync(sr => (sr.Email != null && sr.Email == user.Email) || sr.RegistrationNumber == user.Email);
            }
            if (registration != null && registration.AcademicYearId != 0)
            {
                academicYearId = registration.AcademicYearId;
            }
        }

        if (!academicYearId.HasValue) return new List<SubjectOffering>();

        var curriculumVersionId = await CurriculumVersionResolver.ResolveAsync(context, programId, academicYearId.Value);

        var programSemesterIds = await context.ProgramSemesters
            .AsNoTracking()
            .Where(ps => ps.ProgramId == programId && ps.IsActive)
            .Select(ps => ps.SemesterId)
            .ToListAsync();

        var fallbackQuery = query.Where(so => so.Semester != null && programSemesterIds.Contains(so.SemesterId));

        if (curriculumVersionId.HasValue)
        {
            var versionedFallback = fallbackQuery.Where(so => so.CurriculumVersionId == curriculumVersionId.Value);
            var firstSemVer = await versionedFallback
                .Select(so => (int?)so.Semester!.Number).OrderBy(n => n).FirstOrDefaultAsync();
            if (firstSemVer.HasValue)
            {
                return await versionedFallback
                    .Where(so => so.Semester!.Number == firstSemVer.Value)
                    .OrderBy(so => so.DisplayOrder).ToListAsync();
            }
        }

        var firstSemNull = await fallbackQuery
            .Where(so => so.CurriculumVersionId == null)
            .Select(so => (int?)so.Semester!.Number).OrderBy(n => n).FirstOrDefaultAsync();

        if (!firstSemNull.HasValue) return new List<SubjectOffering>();

        return await fallbackQuery
            .Where(so => so.CurriculumVersionId == null && so.Semester!.Number == firstSemNull.Value)
            .OrderBy(so => so.DisplayOrder).ToListAsync();
    }

    public async Task<decimal> GetExamFeeForScheduleAsync(int examScheduleId)
    {
        var schedule = await context.ExamSchedules!
            .AsNoTracking()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(es => es.Id == examScheduleId);

        return schedule?.ExamFee ?? 0;
    }

    public async Task<decimal> GetPracticalSubjectFeeForScheduleAsync(int examScheduleId)
    {
        var schedule = await context.ExamSchedules!
            .AsNoTracking()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(es => es.Id == examScheduleId);

        return schedule?.PracticalSubjectFee ?? 0;
    }

    public async Task<bool> HasExistingPaymentAsync(int examScheduleId, int studentRegistrationId)
    {
        return await context.Set<PaymentRequestLog>()
            .AnyAsync(prl => prl.ExamScheduleId == examScheduleId
                          && prl.StudentRegistrationId == studentRegistrationId
                          && prl.PaymentRequestLogStatus == 1);
    }

    public async Task<bool> IsRejectedOnlyForScheduleAsync(int examScheduleId, string userId)
    {
        var studentErIds = await GetStudentExamRegistrationIdsAsync(userId);
        if (studentErIds.Count == 0) return false;

        var statuses = await context.ExamRegistrations!
            .AsNoTracking()
            .Where(er => er.ExamScheduleId == examScheduleId
                      && studentErIds.Contains(er.Id)
                      && er.IsAppliedByStudent == true
                      && er.IsActive)
            .Select(er => er.Status)
            .ToListAsync();

        return statuses.Count > 0 && statuses.All(s => s == RegistrationStatus.Rejected);
    }

    public async Task<string?> GetLatestRejectionReasonAsync(int examScheduleId, string userId)
    {
        var studentErIds = await GetStudentExamRegistrationIdsAsync(userId);
        if (studentErIds.Count == 0) return null;

        var remarks = await context.ExamRegistrations!
            .AsNoTracking()
            .Where(er => er.ExamScheduleId == examScheduleId
                      && studentErIds.Contains(er.Id)
                      && er.IsAppliedByStudent == true
                      && er.IsActive
                      && er.Status == RegistrationStatus.Rejected)
            .OrderByDescending(er => er.Id)
            .Select(er => er.Remarks)
            .FirstOrDefaultAsync();

        if (string.IsNullOrWhiteSpace(remarks)) return null;

        var lastEntry = remarks
            .Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(line => line.Contains("[Rejected by", StringComparison.OrdinalIgnoreCase));

        if (lastEntry == null) return remarks.Trim();

        var idx = lastEntry.IndexOf(']');
        return idx >= 0 && idx + 1 < lastEntry.Length
            ? lastEntry[(idx + 1)..].Trim()
            : lastEntry;
    }

    public async Task<(bool Success, string Message)> ReapplyExamRegistrationAsync(
        int examScheduleId, string userId, int studentRegistrationId, List<int> subjectOfferingIds, Dictionary<int, ReExamLegs>? subjectLegs = null)
    {
        var requestedIds = (subjectOfferingIds ?? [])
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        if (requestedIds.Count == 0)
            return (false, "At least one subject must be selected.");

        var studentErIds = await GetStudentExamRegistrationIdsAsync(userId);
        if (studentErIds.Count == 0)
            return (false, "No exam application found for this schedule.");

        var registrations = await context.ExamRegistrations!
            .Where(er => er.ExamScheduleId == examScheduleId
                      && studentErIds.Contains(er.Id)
                      && er.IsAppliedByStudent == true
                      && er.IsActive)
            .ToListAsync();

        if (registrations.Any(er => er.Status != RegistrationStatus.Rejected))
            return (false, "This exam form is not rejected.");

        var target = registrations
            .OrderByDescending(er => er.Id)
            .First();

        var hasAdmitCard = await context.AdmitCards!
            .AsNoTracking()
            .AnyAsync(ac => ac.ExamRegistrationId == target.Id && ac.IsActive);
        if (hasAdmitCard)
            return (false, "This form cannot be re-applied because an admit card already exists.");

        var schedule = await context.ExamSchedules!
            .Include(es => es.SemesterInstance!)
                .ThenInclude(si => si.Semester)
            .Include(es => es.ExamType)
            .FirstOrDefaultAsync(es => es.Id == examScheduleId);

        if (schedule?.SemesterInstance == null)
            return (false, "Exam schedule not found.");

        var semesterNumber = schedule.SemesterInstance.Semester?.Number ?? 0;

        // Re-exam forms draw subjects from the student's own failure history,
        // which may reference an older curriculum version than the schedule
        // resolves to — membership is checked on program + semester number
        // only (mirrors ValidateReExamSubjectSelectionAsync and
        // ExamRegistrationService.UpdateExamFormSubjectsAsync). Regular forms
        // stay pinned to the schedule's resolved version.
        var isReExamSchedule = IsReExamType(schedule.ExamType?.Name);
        var resolvedVersion = isReExamSchedule
            ? null
            : await CurriculumVersionResolver.ResolveAsync(
                context, schedule.ProgramId, schedule.SemesterInstance.AcademicYearId);

        var validOfferings = await context.SubjectOfferings!
            .AsNoTracking()
            .Where(so => requestedIds.Contains(so.Id)
                      && so.ProgramId == schedule.ProgramId
                      && so.Semester != null && so.Semester.Number == semesterNumber
                      && (resolvedVersion == null || so.CurriculumVersionId == resolvedVersion.Value || so.CurriculumVersionId == null))
            .ToDictionaryAsync(so => so.Id);

        if (validOfferings.Count != requestedIds.Count)
            return (false, "One or more selected subjects are not offered for this exam schedule.");

        var paymentLog = await context.PaymentRequestLogs!
            .Where(prl => prl.ExamScheduleId == examScheduleId
                       && prl.StudentRegistrationId == studentRegistrationId
                       && prl.PaymentRequestLogStatus == 1)
            .OrderByDescending(pl => pl.Id)
            .FirstOrDefaultAsync();

        if (paymentLog == null)
            return (false, "Payment has not been confirmed for this form yet.");

        var existingResults = await context.ExamSubjectResults!
            .Where(esr => esr.ExamRegistrationId == target.Id)
            .ToListAsync();

        var activeByOffering = existingResults
            .Where(esr => esr.IsActive)
            .GroupBy(esr => esr.SubjectOfferingId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(esr => esr.Id).First());

        var finalIds = validOfferings.Keys.ToHashSet();

        foreach (var result in activeByOffering.Values.Where(r => !finalIds.Contains(r.SubjectOfferingId)))
        {
            result.IsActive = false;
        }

        // Subjects kept from the previous attempt may change legs at re-apply
        // (e.g. practical added after paying theory only). Patch those rows in
        // place so admit cards and marks grids match the rewritten log tokens.
        foreach (var offeringId in finalIds.Where(activeByOffering.ContainsKey))
        {
            if (subjectLegs == null || !subjectLegs.TryGetValue(offeringId, out var legs) || legs == ReExamLegs.None)
                continue;

            var row = activeByOffering[offeringId];
            var addedPractical = legs.HasFlag(ReExamLegs.Practical) && row.IsPracticalRegistered != true;
            row.IsTheoryRegistered = legs.HasFlag(ReExamLegs.Theory);
            row.IsPracticalRegistered = legs.HasFlag(ReExamLegs.Practical);

            // A newly re-sat practical needs a blank external for fresh entry;
            // internal marks always carry forward.
            if (addedPractical)
                row.ObtainedMarksPractical = null;
        }

        HashSet<int>? previousScheduleIds = null;
        if (target.IsSupplementary)
        {
            previousScheduleIds = await context.ExamSchedules!
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(es => es.IsActive
                          && es.ProgramId == schedule.ProgramId
                          && es.SemesterInstance!.SemesterId == schedule.SemesterInstance.SemesterId
                          && es.Id != examScheduleId
                          && es.ExamType != null
                          && es.ExamType.Name != "Entrance")
                .Select(es => es.Id)
                .ToHashSetAsync();
        }

        foreach (var offeringId in finalIds.Where(id => !activeByOffering.ContainsKey(id)))
        {
            var offering = validOfferings[offeringId];

            float? carriedPractical = null;
            float? carriedPracticalInternal = null;
            float? carriedTheory = null;
            float? carriedTheoryInternal = null;

            var legs = ResolveRegistrationLegs(subjectLegs, offeringId, offering);

            if (target.IsSupplementary && previousScheduleIds is { Count: > 0 })
            {
                // Only this student's own earlier result is carried forward.
                var previousResult = await ExamRegistrationBinder.FindPreviousResultForStudentAsync(
                    context, studentRegistrationId, offeringId, previousScheduleIds);

                if (previousResult != null)
                {
                    // Marks carry forward; only the external marks of a re-sat
                    // leg are cleared for fresh entry.
                    var retakesPractical = legs.HasFlag(ReExamLegs.Practical);
                    var retakesTheory = legs.HasFlag(ReExamLegs.Theory);
                    carriedPractical = retakesPractical ? null : previousResult.ObtainedMarksPractical;
                    carriedTheory = retakesTheory ? null : previousResult.ObtainedMarksTheory;
                    carriedPracticalInternal = previousResult.ObtainedMarksPracticalInternal;
                    carriedTheoryInternal = previousResult.ObtainedMarksTheoryInternal;
                }
            }

            context.ExamSubjectResults!.Add(new ExamSubjectResult
            {
                TenantId = target.TenantId,
                ExamRegistrationId = target.Id,
                SubjectOfferingId = offeringId,
                ExamScheduleId = examScheduleId,
                ExamTypeId = schedule.ExamTypeId,
                IsTheoryRegistered = legs.HasFlag(ReExamLegs.Theory),
                IsPracticalRegistered = legs.HasFlag(ReExamLegs.Practical),
                IsActive = true,
                IsSubmitted = false,
                IsSupplementary = target.IsSupplementary,
                ObtainedMarksTheory = carriedTheory,
                ObtainedMarksPractical = carriedPractical,
                ObtainedMarksPracticalInternal = carriedPracticalInternal,
                ObtainedMarksTheoryInternal = carriedTheoryInternal
            });
        }

        var username = (await context.Users.FindAsync(userId))?.UserName ?? "student";
        target.Remarks = $"[Re-applied by {username} on {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC]";
        target.Status = RegistrationStatus.Pending;
        target.RegistrationDate = DateTime.UtcNow;

        var finalSelection = subjectLegs is { Count: > 0 }
            ? subjectLegs.Where(kvp => finalIds.Contains(kvp.Key)).ToDictionary(kvp => kvp.Key, kvp => kvp.Value)
            : new Dictionary<int, ReExamLegs>();
        paymentLog.SelectedSubjectIds = finalSelection.Count > 0
            ? ReExamSubjectSelection.Format(finalSelection)
            : string.Join(",", finalIds.OrderBy(id => id));

        // Keep the practical-count child row in sync with the final selection.
        if (finalSelection.Count > 0)
        {
            var practicalCountRow = await context.Set<PaymentPracticalSubjects>()
                .FirstOrDefaultAsync(pps => pps.PaymentRequestLogId == paymentLog.Id);
            if (practicalCountRow != null)
                practicalCountRow.PracticalSubjectsCount =
                    finalSelection.Values.Count(v => v.HasFlag(ReExamLegs.Practical));
        }

        await context.SaveChangesAsync();
        _studentExamRegistrationIdsCache.Remove(userId);
        InvalidateSemesterResultCaches();
        logger.LogInformation("ReapplyExamRegistrationAsync: ExamRegistration {RegId} re-applied for scheduleId={ScheduleId}, userId={UserId}, subjects={SubjectCount}",
            target.Id, examScheduleId, userId, finalIds.Count);

        return (true, "Your exam form has been re-applied successfully.");
    }

    public async Task<bool> HasExistingExamRegistrationAsync(int examScheduleId, string userId)
    {
        var studentErIds = await GetStudentExamRegistrationIdsAsync(userId);

        return await context.ExamRegistrations!
            .AsNoTracking()
            .AnyAsync(er => er.ExamScheduleId == examScheduleId
                         && studentErIds.Contains(er.Id)
                         && er.IsAppliedByStudent == true
                         && er.Status != RegistrationStatus.Rejected);
    }

    public async Task<List<PaymentType>> GetActivePaymentTypesAsync()
    {
        return await context.Set<PaymentType>()
            .AsNoTracking()
            .Where(pt => pt.IsActive)
            .ToListAsync();
    }

    public async Task<List<ResultRecord>> GetResultRecordsAsync(string registrationNumber)
    {
        var resultRecords = await context.ResultRecords!
            .AsNoTracking()
            .Include(rr => rr.AcademicYear)
            .Include(rr => rr.Program)
                .ThenInclude(p => p!.Faculty)
            .Include(rr => rr.ExamType)
            .Include(rr => rr.College)
            .Where(rr => rr.RegistrationNumber != null && rr.RegistrationNumber == registrationNumber)
            .ToListAsync();

        var schedules = await LoadExamSchedulesByIdsAsync(resultRecords.Select(rr => rr.ExamScheduleId).OfType<int>());
        foreach (var rr in resultRecords)
        {
            if (rr.ExamScheduleId.HasValue)
                rr.ExamSchedule = schedules.FirstOrDefault(s => s.Id == rr.ExamScheduleId.Value);
        }

        // RegistrationNumber survives a transfer, so the query above would keep serving the
        // old program's marksheets. ResultRecord carries its own immutable ProgramsId, so
        // filter on that: the student's CURRENT program only. Staff read results through
        // their own service, so the closed rows stay reachable for them.
        //
        // Program-based, not semester-based, so a Semester 3 student still sees their own
        // Semester 1/2 results. When the program cannot be resolved, results are left
        // untouched so legacy students are unaffected.
        var currentProgramId = await GetCurrentProgramIdByRegistrationNumberAsync(registrationNumber);
        if (currentProgramId.HasValue)
        {
            resultRecords = resultRecords
                .Where(rr => rr.ProgramsId == currentProgramId.Value)
                .ToList();
        }

        return resultRecords;
    }

    public async Task<List<ExamSubjectResult>> GetExamSubjectResultsAsync(int examRegistrationId)
    {
        return await context.ExamSubjectResults!
            .AsNoTracking()
            .Include(esr => esr.SubjectOffering).ThenInclude(so => so!.SubjectCatalog)
            .Where(esr => esr.ExamRegistrationId == examRegistrationId)
            .ToListAsync();
    }

    public async Task<StudentAdmission?> GetStudentAdmissionByUserIdAsync(string userId)
    {
        return await ResolveStudentAdmissionAsync(userId);
    }

    public async Task<ExamSchedule?> GetExamScheduleByIdAsync(int examScheduleId)
    {
        return await context.ExamSchedules!
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Include(es => es.ExamType)
            .Include(es => es.Program)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(es => es.Level)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .FirstOrDefaultAsync(es => es.Id == examScheduleId);
    }

    public async Task<List<ExamSchedule>> GetExamSchedulesByIdsAsync(IEnumerable<int> ids)
    {
        return await LoadExamSchedulesByIdsAsync(ids);
    }

    public async Task<List<ExamRegistration>> GetStudentExamRegistrationsAsync(string userId)
    {
        var studentErIds = await GetStudentExamRegistrationIdsAsync(userId);
        if (studentErIds.Count == 0) return new();

        var registrations = await context.ExamRegistrations!
            .AsNoTracking()
            .Include(er => er.ExamSubjectResults!)
                .ThenInclude(esr => esr.SubjectOffering)
                    .ThenInclude(so => so!.SubjectCatalog)
            .Where(er => studentErIds.Contains(er.Id) && er.IsActive)
            .OrderByDescending(er => er.RegistrationDate)
            .ToListAsync();

        var schedules = await LoadExamSchedulesByIdsAsync(registrations.Select(er => er.ExamScheduleId));
        foreach (var er in registrations)
        {
            er.ExamSchedule = schedules.FirstOrDefault(s => s.Id == er.ExamScheduleId);
        }

        return registrations;
    }

    public async Task<ExamSubjectResult?> GetOwnPublishedSubjectResultAsync(string userId, int examSubjectResultId)
    {
        var ownFormIds = await GetStudentExamRegistrationIdsAsync(userId);
        if (ownFormIds.Count == 0) return null;

        var result = await context.ExamSubjectResults!
            .AsNoTracking()
            .Include(esr => esr.SubjectOffering)
                .ThenInclude(so => so!.SubjectCatalog)
            .Include(esr => esr.ExamRegistration)
            .FirstOrDefaultAsync(esr => esr.Id == examSubjectResultId
                                     && esr.IsActive
                                     && ownFormIds.Contains(esr.ExamRegistrationId));
        if (result?.ExamRegistration == null) return null;

        // Marks are the student's to see only once the result is published, which is
        // what puts it on their marksheet.
        var registration = await GetStudentRegistrationByUserIdAsync(userId);
        if (string.IsNullOrEmpty(registration?.RegistrationNumber)) return null;

        var examScheduleId = result.ExamRegistration.ExamScheduleId;
        var published = await context.ResultRecords!
            .AsNoTracking()
            .AnyAsync(rr => rr.RegistrationNumber == registration.RegistrationNumber
                         && rr.ExamScheduleId == examScheduleId);

        return published ? result : null;
    }

    public async Task<List<ExamSubjectResult>> GetExamSubjectResultsForStudentAsync(string userId, int examScheduleId)
    {
        var studentErIds = await GetStudentExamRegistrationIdsAsync(userId);
        if (studentErIds.Count == 0) return new();

        var registrations = await context.ExamRegistrations!
            .AsNoTracking()
            .Include(er => er.ExamSubjectResults!)
                .ThenInclude(esr => esr.SubjectOffering)
                    .ThenInclude(so => so!.SubjectCatalog)
            .Where(er => studentErIds.Contains(er.Id)
                      && er.ExamScheduleId == examScheduleId
                      && er.IsActive)
            .ToListAsync();

        return registrations
            .SelectMany(er => er.ExamSubjectResults ?? Enumerable.Empty<ExamSubjectResult>())
            .Where(esr => esr.IsActive)
            .GroupBy(esr => esr.SubjectOfferingId)
            .Select(g => g.OrderByDescending(esr => esr.Id).First())
            .ToList();
    }

    public async Task<PaymentCompletionOutcome> CompletePaymentOnceAsync(
        int logId, string reference, string responseData, string? responseMessage, Func<Task> completeRegistrationAsync)
    {
        var snapshot = await context.Set<PaymentRequestLog>()
            .AsNoTracking()
            .Where(prl => prl.Id == logId)
            .Select(prl => new { prl.PaymentProvider, prl.PaymentRequestLogStatus, prl.ExamScheduleId, prl.StudentRegistrationId })
            .FirstOrDefaultAsync();
        if (snapshot == null)
            return PaymentCompletionOutcome.NotFound;
        if (snapshot.PaymentRequestLogStatus == 1)
            return PaymentCompletionOutcome.AlreadyCompleted;

        // Only real gateway references are deduplicated across logs. Waiver and manual
        // confirmation references are internal and say nothing about money received.
        var isGatewayProvider =
            string.Equals(snapshot.PaymentProvider, PaymentProviders.Khalti, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(snapshot.PaymentProvider, PaymentProviders.Esewa, StringComparison.OrdinalIgnoreCase);
        var settlementKey = isGatewayProvider && !string.IsNullOrWhiteSpace(reference)
            ? $"{snapshot.PaymentProvider}:{reference.Trim()}"
            : null;

        if (settlementKey != null)
        {
            // Covers rows completed before GatewaySettlementKey existed; the unique index
            // covers two logs racing each other with the same reference.
            var usedByAnotherLog = await context.Set<PaymentRequestLog>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(prl => prl.Id != logId
                              && prl.PaymentRequestLogStatus == 1
                              && (prl.GatewaySettlementKey == settlementKey
                                  || (prl.PaymentProvider == snapshot.PaymentProvider
                                      && (prl.ProviderTransactionId == reference || prl.TransactionId == reference))));
            if (usedByAnotherLog)
            {
                logger.LogWarning("CompletePaymentOnceAsync: reference {Reference} already settled another log; refusing to complete logId={LogId}",
                    reference, logId);
                return PaymentCompletionOutcome.DuplicateGatewayTransaction;
            }
        }

        // Join the caller's transaction when there is one; otherwise own it.
        var transaction = context.Database.CurrentTransaction == null
            ? await context.Database.BeginTransactionAsync()
            : null;
        try
        {
            // Two different logs for the same student and schedule (a double click that
            // created two payment attempts) must not both create an exam registration.
            // The registration step checks "does one exist?" before inserting, so the
            // completions are run one at a time per student and schedule. The lock is
            // released when the transaction ends.
            if (snapshot.StudentRegistrationId.HasValue && context.Database.IsSqlServer())
            {
                var lockResource = $"exam-form:{snapshot.ExamScheduleId}:{snapshot.StudentRegistrationId.Value}";
                await context.Database.ExecuteSqlInterpolatedAsync($@"
DECLARE @lockResult int;
EXEC @lockResult = sp_getapplock @Resource = {lockResource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @lockResult < 0 THROW 51000, 'Could not acquire the payment completion lock.', 1;");
            }

            // The claim: exactly one caller can move the log from "not paid" to "paid".
            // A concurrent caller blocks on the row lock until this transaction ends,
            // then matches zero rows (or proceeds, if this one rolled back).
            int claimed;
            try
            {
                claimed = await context.Set<PaymentRequestLog>()
                    .Where(prl => prl.Id == logId && prl.PaymentRequestLogStatus != 1)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(prl => prl.PaymentRequestLogStatus, (int?)1)
                        .SetProperty(prl => prl.PaymentStatus, PaymentStatusValues.Completed)
                        .SetProperty(prl => prl.GatewaySettlementKey, settlementKey));
            }
            catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
            {
                // Unique index on GatewaySettlementKey: another log completed with the
                // same gateway reference between the check above and this statement.
                if (transaction != null) await transaction.RollbackAsync();
                logger.LogWarning("CompletePaymentOnceAsync: reference {Reference} was settled concurrently by another log; logId={LogId} left untouched",
                    reference, logId);
                return PaymentCompletionOutcome.DuplicateGatewayTransaction;
            }

            if (claimed == 0)
            {
                if (transaction != null) await transaction.RollbackAsync();
                return PaymentCompletionOutcome.AlreadyCompleted;
            }

            await completeRegistrationAsync();
            await UpdatePaymentRequestLogAsync(logId, reference, true, responseData, responseMessage);

            if (transaction != null) await transaction.CommitAsync();
            return PaymentCompletionOutcome.Completed;
        }
        catch
        {
            if (transaction != null) await transaction.RollbackAsync();
            // Drop half-saved entities so a later SaveChanges on this context cannot
            // write the "paid" state that was just rolled back.
            context.ChangeTracker.Clear();
            throw;
        }
        finally
        {
            if (transaction != null) await transaction.DisposeAsync();
        }
    }

    public async Task UpdatePaymentRequestLogAsync(int logId, string transactionId, bool isSuccess, string responseData, string? responseMessage = null)
    {
        var log = await context.Set<PaymentRequestLog>().FirstOrDefaultAsync(prl => prl.Id == logId);
        if (log == null) return;

        // The claim in CompletePaymentOnceAsync is a set-based UPDATE the change tracker
        // does not see, so refresh a previously tracked copy before deciding anything.
        await context.Entry(log).ReloadAsync();

        // A completed payment is final: a late or replayed "failed" callback must not
        // turn a paid log back into an unpaid one.
        if (!isSuccess && log.PaymentRequestLogStatus == 1)
        {
            logger.LogWarning("UpdatePaymentRequestLogAsync: ignored a failure update for completed logId={LogId}", logId);
            return;
        }

        log.TransactionId = transactionId;
        log.ProviderTransactionId = string.IsNullOrEmpty(transactionId) ? log.ProviderTransactionId : transactionId;
        log.PaymentRequestLogStatus = isSuccess ? 1 : 0;
        log.PaymentStatus = isSuccess ? PaymentStatusValues.Completed : PaymentStatusValues.Failed;
        if (isSuccess)
        {
            log.PaidAt ??= DateTime.UtcNow;
            log.VerifiedAt ??= DateTime.UtcNow;
        }

        context.Set<PaymentResponseLog>().Add(new PaymentResponseLog
        {
            PaymentRequestLogId = logId,
            ResponseTimestamp = DateTime.UtcNow,
            IsSuccess = isSuccess,
            ResponseMessage = responseMessage ?? (isSuccess ? "Payment verified via callback" : "Payment failed via callback"),
            FullResponse = responseData
        });

        await context.SaveChangesAsync();
    }

    public async Task UpdatePaymentRequestLogTransactionIdAsync(int logId, string transactionId)
    {
        var log = await context.Set<PaymentRequestLog>().FirstOrDefaultAsync(prl => prl.Id == logId);
        if (log == null || string.IsNullOrEmpty(transactionId)) return;

        log.TransactionId = transactionId;
        if (string.IsNullOrEmpty(log.ProviderReferenceId))
            log.ProviderReferenceId = transactionId;
        await context.SaveChangesAsync();
    }

    public async Task<PaymentRequestLog?> GetPaymentLogByIdAsync(int logId)
    {
        return await context.Set<PaymentRequestLog>()
            .AsNoTracking()
            .FirstOrDefaultAsync(prl => prl.Id == logId);
    }

    // Server-side fee recomputation: the flat schedule exam fee plus one
    // practical charge per ticked practical leg. The client-posted amount is
    // never trusted; gateway initiation and reapply deltas both derive from this.
    // Legacy plain-id tokens ("101", no leg suffix) mean both available papers
    // were registered, so their practical legs are charged too — matching how
    // ResolveRegistrationLegs stamps the registration rows.
    public async Task<decimal> ComputeSelectionFeeAsync(int examScheduleId, Dictionary<int, ReExamLegs> selection, string userId)
    {
        var schedule = await context.ExamSchedules!
            .AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(es => es.Id == examScheduleId);

        // University fee waiver for disabled students: an admission flagged as
        // fee-exempt pays no exam fee at all. The exemption is read from the DB
        // record (never the client), so it cannot be toggled by the student.
        if (await IsStudentFeeExemptAsync(userId))
            return 0m;

        var examFee = schedule?.ExamFee ?? 0;
        var practicalFee = schedule?.PracticalSubjectFee ?? 0;

        var sel = selection ?? new Dictionary<int, ReExamLegs>();
        if (sel.Count == 0)
            return examFee;

        var practicalLegs = sel.Values.Count(v => v.HasFlag(ReExamLegs.Practical));

        var legacyIds = sel.Where(kvp => kvp.Value == ReExamLegs.None)
            .Select(kvp => kvp.Key)
            .ToList();
        if (legacyIds.Count > 0)
        {
            practicalLegs += await context.SubjectOfferings!.AsNoTracking()
                .Where(so => legacyIds.Contains(so.Id) && so.HasPractical)
                .CountAsync();
        }

        var extendedCharge = 0m;
        if (schedule?.ExtendedDate.HasValue == true && schedule.EndDate.HasValue)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var effectiveEnd = DateOnly.FromDateTime(schedule.ExtendedDate.Value);
            if (today > schedule.EndDate.Value && today <= effectiveEnd)
            {
                extendedCharge = schedule.ExtendedDateCharge ?? 0;
            }
        }

        return examFee + practicalLegs * practicalFee + extendedCharge;
    }

    // A confirmed payment on a rejected form is a reapply top-up when an older
    // confirmed payment for the same schedule already exists. Completing it must
    // revive the rejected registration with THIS log's subject tokens instead of
    // creating a duplicate registration.
    public async Task<bool> TryCompleteApplyAgainTopUpAsync(int logId, string userId)
    {
        var log = await context.Set<PaymentRequestLog>()
            .AsNoTracking()
            .FirstOrDefaultAsync(prl => prl.Id == logId);
        if (log?.StudentRegistrationId == null)
            return false;

        if (!await IsRejectedOnlyForScheduleAsync(log.ExamScheduleId, userId))
            return false;

        var hasPriorConfirmedPayment = await context.Set<PaymentRequestLog>()
            .AsNoTracking()
            .AnyAsync(prl => prl.ExamScheduleId == log.ExamScheduleId
                          && prl.StudentRegistrationId == log.StudentRegistrationId
                          && prl.Id != log.Id
                          && prl.PaymentRequestLogStatus == 1);
        if (!hasPriorConfirmedPayment)
            return false;

        var selection = ReExamSubjectSelection.Parse(log.SelectedSubjectIds);
        if (selection.Count == 0)
        {
            logger.LogWarning("TryCompleteApplyAgainTopUpAsync: no subject tokens on top-up logId={LogId}", logId);
            return false;
        }

        logger.LogInformation("TryCompleteApplyAgainTopUpAsync: completing reapply top-up for logId={LogId}, scheduleId={ScheduleId}, subjects={SubjectCount}",
            logId, log.ExamScheduleId, selection.Count);
        await ReapplyExamRegistrationAsync(
            log.ExamScheduleId, userId, log.StudentRegistrationId.Value, selection.Keys.ToList(), selection);
        return true;
    }

    // Marks stale unpaid attempts as superseded so at most one open top-up
    // exists per student and schedule. Status 2 = superseded/cancelled;
    // 1 stays reserved for confirmed payments.
    public async Task SupersedeOpenApplyAgainPaymentsAsync(int examScheduleId, int studentRegistrationId, int exceptLogId)
    {
        // Only genuinely-open attempts (no status yet / pending). Confirmed (1)
        // stays untouched; superseded (2) is never revisited.
        var openLogs = await context.Set<PaymentRequestLog>()
            .Where(prl => prl.ExamScheduleId == examScheduleId
                       && prl.StudentRegistrationId == studentRegistrationId
                       && prl.Id != exceptLogId
                       && (prl.PaymentRequestLogStatus ?? 0) == 0)
            .ToListAsync();

        if (openLogs.Count == 0)
            return;

        foreach (var log in openLogs)
        {
            log.PaymentRequestLogStatus = 2;
            context.Set<PaymentResponseLog>().Add(new PaymentResponseLog
            {
                PaymentRequestLogId = log.Id,
                ResponseTimestamp = DateTime.UtcNow,
                IsSuccess = false,
                ResponseMessage = "Superseded by a newer payment attempt for this exam form."
            });
        }

        await context.SaveChangesAsync();
    }

    public async Task<bool> HasOpenApplyAgainPaymentAsync(int examScheduleId, int studentRegistrationId)
    {
        // Open = still pending (no status / 0); confirmed (1) and superseded
        // (2) attempts do not count.
        return await context.Set<PaymentRequestLog>()
            .AsNoTracking()
            .AnyAsync(prl => prl.ExamScheduleId == examScheduleId
                          && prl.StudentRegistrationId == studentRegistrationId
                          && !string.IsNullOrEmpty(prl.SelectedSubjectIds)
                          && (prl.PaymentRequestLogStatus ?? 0) == 0);
    }

    public async Task CreateExamRegistrationAsync(int examScheduleId, string userId, decimal amount, List<int> subjectOfferingIds, int studentRegistrationId, Dictionary<int, ReExamLegs>? subjectLegs = null)
    {
        var schedule = await context.ExamSchedules!
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.Semester)
            .FirstOrDefaultAsync(es => es.Id == examScheduleId);

        if (schedule == null)
        {
            logger.LogWarning("CreateExamRegistrationAsync: ExamSchedule not found for scheduleId={ScheduleId}", examScheduleId);
            return;
        }

        var studentReg = await context.StudentRegistrations!
            .AsNoTracking()
            .FirstOrDefaultAsync(sr => sr.Id == studentRegistrationId);

        var admission = await FindAdmissionByAppUserIdAsync(userId);

        // A student's admission is the one their own registration points at. It is never
        // picked by college and program: that hands a classmate's admission, semester
        // enrolment and fee exemption to whichever student applies first, for good.
        if (admission == null && studentReg?.StudentAdmissionId != null)
        {
            admission = await context.StudentAdmissions!
                .AsNoTracking()
                .FirstOrDefaultAsync(sa => sa.Id == studentReg.StudentAdmissionId.Value);
        }

        if (admission != null && string.IsNullOrEmpty(admission.AppUserId))
        {
            var trackedAdmission = await context.StudentAdmissions!
                .FirstOrDefaultAsync(sa => sa.Id == admission.Id);

            if (trackedAdmission != null)
            {
                trackedAdmission.AppUserId = userId;
                await context.SaveChangesAsync();
                InvalidateAdmissionCaches(userId);
                logger.LogInformation("CreateExamRegistrationAsync: Linked AppUserId={UserId} to admissionId={AdmissionId}", userId, trackedAdmission.Id);
            }
        }

        int collegeId;
        int programsId;

        if (admission != null)
        {
            collegeId = admission.CollegeId;
            programsId = admission.ProgramsId;
        }
        else if (studentReg != null)
        {
            collegeId = studentReg.CollegeId;
            programsId = schedule.ProgramId;
            logger.LogInformation("CreateExamRegistrationAsync: No admission found, using StudentRegistration CollegeId={CollegeId} and ExamSchedule ProgramId={ProgramId} for userId={UserId}", collegeId, programsId, userId);
        }
        else
        {
            logger.LogWarning("CreateExamRegistrationAsync: Neither StudentAdmission nor StudentRegistration found for userId={UserId}, studentRegistrationId={SrId}", userId, studentRegistrationId);
            return;
        }

        var studentName = studentReg != null
            ? studentReg.FirstName.GetFullName(studentReg.MiddleName, studentReg.LastName)
            : "";

        var voucherNumber = $"VCH-{DateTime.UtcNow:yyyyMMdd}-{examScheduleId}-{studentRegistrationId}";
        var voucher = new ApplicationVoucher
        {
            TenantId = schedule.TenantId,
            VoucherNumber = voucherNumber,
            StudentName = studentName,
            StudentRegistrationId = studentRegistrationId,
            ContactNumber = studentReg?.ContactNumber ?? "",
            Amount = amount,
            VoucherDate = DateTime.UtcNow,
            Timestamp = DateTime.UtcNow,
            ExamScheduleId = examScheduleId
        };
        context.ApplicationVouchers!.Add(voucher);
        await context.SaveChangesAsync();

        var academicYearId = schedule.SemesterInstance!.AcademicYearId;

        int? semesterEnrollmentId = null;
        if (admission != null)
        {
            semesterEnrollmentId = await context.SemesterEnrollments!
                .AsNoTracking()
                .Where(se => se.StudentAdmissionId == admission.Id
                          && se.SemesterInstanceId == schedule.SemesterInstanceId
                          && se.EnrollmentStatus == StudentEnrollmentStatus.Active)
                .Select(se => (int?)se.Id)
                .FirstOrDefaultAsync();
        }

        var registration = new ExamRegistration
        {
            ExamScheduleId = examScheduleId,
            CollegeId = collegeId,
            AcademicYearId = academicYearId,
            ProgramsId = programsId,
            FeeEnclosed = amount,
            RegistrationDate = DateTime.UtcNow,
            Status = RegistrationStatus.Pending,
            IsActive = true,
            IsAppliedByStudent = true,
            ApplicationVoucherId = voucher.Id,
            StudentRegistrationId = studentReg?.Id,
            IsSupplementary = IsReExamType(schedule.ExamType?.Name)
        };

        context.ExamRegistrations!.Add(registration);
        if (semesterEnrollmentId.HasValue)
        {
            registration.SemesterEnrollmentId = semesterEnrollmentId.Value;
        }
        await context.SaveChangesAsync();
        _studentExamRegistrationIdsCache.Remove(userId);
        InvalidateSemesterResultCaches();
        logger.LogInformation("CreateExamRegistrationAsync: ExamRegistration created. RegId={RegId}, ScheduleId={ScheduleId}, UserId={UserId}, VoucherId={VoucherId}", registration.Id, examScheduleId, userId, voucher.Id);

        // Resolve the batch grading scheme once so every row created below is
        // graded against the student's cohort scheme rather than the schedule
        // year's (they differ for partial/re-exam forms from older cohorts).
        var batchYears = await ExamRegistrationBinder.ResolveBatchAcademicYearIdsAsync(context, new[] { registration.Id });
        var gradingSchemeId = (await ExamRegistrationBinder.ResolveBatchSchemeIdsAsync(
            context, programsId, batchYears)).GetValueOrDefault(registration.Id);

        var subjectOfferings = await context.SubjectOfferings!
            .AsNoTracking()
            .Where(so => subjectOfferingIds.Contains(so.Id))
            .ToListAsync();
        var subjectOfferingDict = subjectOfferings.ToDictionary(so => so.Id);

        HashSet<int>? previousScheduleIds = null;
        if (registration.IsSupplementary)
        {
            previousScheduleIds = await context.ExamSchedules!
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(es => es.IsActive
                          && es.ProgramId == programsId
                          && es.SemesterInstance!.SemesterId == schedule.SemesterInstance!.SemesterId
                          && es.Id != examScheduleId
                          && es.ExamType != null
                          && es.ExamType.Name != "Entrance")
                .Select(es => es.Id)
                .ToHashSetAsync();
        }

        foreach (var subjectOfferingId in subjectOfferingIds)
        {
            if (!subjectOfferingDict.TryGetValue(subjectOfferingId, out var subjectOffering))
                continue;

            float? carriedPractical = null;
            float? carriedPracticalInternal = null;
            float? carriedTheory = null;
            float? carriedTheoryInternal = null;

            var legs = ResolveRegistrationLegs(subjectLegs, subjectOfferingId, subjectOffering);

            if (registration.IsSupplementary && previousScheduleIds != null && previousScheduleIds.Count > 0)
            {
                // Only this student's own earlier result is carried forward.
                var previousResult = await ExamRegistrationBinder.FindPreviousResultForStudentAsync(
                    context, studentReg?.Id, subjectOfferingId, previousScheduleIds);

                if (previousResult != null)
                {
                    // Marks carry forward; only the external marks of a re-sat
                    // leg are cleared for fresh entry.
                    var retakesPractical = legs.HasFlag(ReExamLegs.Practical);
                    var retakesTheory = legs.HasFlag(ReExamLegs.Theory);
                    carriedPractical = retakesPractical ? null : previousResult.ObtainedMarksPractical;
                    carriedTheory = retakesTheory ? null : previousResult.ObtainedMarksTheory;
                    carriedPracticalInternal = previousResult.ObtainedMarksPracticalInternal;
                    carriedTheoryInternal = previousResult.ObtainedMarksTheoryInternal;
                }
            }

            context.ExamSubjectResults!.Add(new ExamSubjectResult
            {
                ExamRegistrationId = registration.Id,
                SubjectOfferingId = subjectOfferingId,
                ExamScheduleId = examScheduleId,
                ExamTypeId = schedule.ExamTypeId,
                GradingSchemeId = gradingSchemeId,
                IsTheoryRegistered = legs.HasFlag(ReExamLegs.Theory),
                IsPracticalRegistered = legs.HasFlag(ReExamLegs.Practical),
                IsActive = true,
                IsSubmitted = false,
                IsSupplementary = registration.IsSupplementary,
                ObtainedMarksTheory = carriedTheory,
                ObtainedMarksPractical = carriedPractical,
                ObtainedMarksPracticalInternal = carriedPracticalInternal,
                ObtainedMarksTheoryInternal = carriedTheoryInternal
            });
        }

        await context.SaveChangesAsync();
    }

    public async Task<int?> GetCurrentSemesterIdForStudentAsync(string userId)
    {
        var admission = await ResolveStudentAdmissionAsync(userId);
        if (admission == null) return null;

        return await context.SemesterEnrollments!
            .AsNoTracking()
            .Where(se => se.StudentAdmissionId == admission.Id
                      && se.EnrollmentStatus == StudentEnrollmentStatus.Active)
            .OrderByDescending(se => se.SemesterInstance!.AcademicYearId)
            .ThenByDescending(se => se.SemesterInstance!.Semester!.Number)
            .ThenByDescending(se => se.EnrolledDate)
            .Select(se => (int?)se.SemesterInstance!.SemesterId)
            .FirstOrDefaultAsync();
    }

    public async Task<Semester?> GetCurrentSemesterForStudentAsync(string userId)
    {
        var admission = await ResolveStudentAdmissionAsync(userId);
        if (admission == null) return null;

        return await context.SemesterEnrollments!
            .AsNoTracking()
            .Where(se => se.StudentAdmissionId == admission.Id
                      && se.EnrollmentStatus == StudentEnrollmentStatus.Active)
            .Include(se => se.SemesterInstance)
                .ThenInclude(si => si!.Semester)
            .Include(se => se.SemesterInstance)
                .ThenInclude(si => si!.AcademicYear)
            .OrderByDescending(se => se.SemesterInstance!.AcademicYearId)
            .ThenByDescending(se => se.SemesterInstance!.Semester!.Number)
            .ThenByDescending(se => se.EnrolledDate)
            .Select(se => se.SemesterInstance!.Semester)
            .FirstOrDefaultAsync();
    }

    public async Task<bool> HasFailedSubjectsInSemesterAsync(string userId, int semesterId, int programId)
    {

        var failedIds = await GetFailedSubjectOfferingIdsForSemesterAsync(userId, semesterId, programId);
        return failedIds.Count > 0;
    }

    public async Task<bool> HasAnyExamResultsInSemesterAsync(string userId, int semesterId, int programId)
    {
        var cacheKey = (userId, semesterId, programId);
        if (_hasAnyResultsCache.TryGetValue(cacheKey, out var cached))
            return cached;

        var scheduleIds = await context.ExamSchedules!
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(es => es.IsActive
                      && es.ProgramId == programId
                      && es.SemesterInstance!.SemesterId == semesterId)
            .Select(es => es.Id)
            .ToListAsync();

        if (scheduleIds.Count == 0)
        {
            _hasAnyResultsCache[cacheKey] = false;
            return false;
        }

        var studentErIds = await GetStudentExamRegistrationIdsAsync(userId);
        if (studentErIds.Count == 0)
        {
            _hasAnyResultsCache[cacheKey] = false;
            return false;
        }

        var hasResults = await context.ExamSubjectResults!
            .AsNoTracking()
            .Where(esr => esr.ExamScheduleId.HasValue
                       && scheduleIds.Contains(esr.ExamScheduleId.Value)
                       && esr.IsActive
                       && esr.ExamRegistration != null
                       && esr.ExamRegistration.IsActive
                       && studentErIds.Contains(esr.ExamRegistrationId)
                       && !string.IsNullOrEmpty(esr.GradeLetter))
            .AnyAsync();

        _hasAnyResultsCache[cacheKey] = hasResults;
        return hasResults;
    }

    public async Task<bool> IsEligibleForReExamAsync(string userId, ExamSchedule schedule, StudentRegistration student)
    {
        var semesterId = schedule.SemesterInstance?.SemesterId ?? 0;
        var programId = schedule.ProgramId;

        // Students with recorded failures qualify normally.
        if (await HasFailedSubjectsInSemesterAsync(userId, semesterId, programId))
            return true;

        // Students with any recorded result history (and no failures) are not eligible.
        if (await HasAnyExamResultsInSemesterAsync(userId, semesterId, programId))
            return false;

        // No result history: allow partial/re-exam forms only for students from an
        // academic year below the exam schedule's academic year.
        return IsAcademicYearBelowSchedule(student, schedule);
    }

    private static bool IsAcademicYearBelowSchedule(StudentRegistration student, ExamSchedule schedule)
    {
        var studentAy = student.AcademicYear;
        var scheduleAy = schedule.SemesterInstance?.AcademicYear;

        if (studentAy == null || scheduleAy == null)
            return false;

        if (studentAy.StartDate.HasValue && scheduleAy.StartDate.HasValue)
            return studentAy.StartDate.Value < scheduleAy.StartDate.Value;

        if (TryExtractYear(studentAy.AcademicYearCode) is int sy && TryExtractYear(scheduleAy.AcademicYearCode) is int scy)
            return sy < scy;
        if (TryExtractYear(studentAy.AcademicYearName) is int syn && TryExtractYear(scheduleAy.AcademicYearName) is int scyn)
            return syn < scyn;

        return studentAy.Id < scheduleAy.Id;
    }

    private static int? TryExtractYear(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        for (var i = 0; i <= value.Length - 4; i++)
        {
            if (!char.IsDigit(value[i]) || !char.IsDigit(value[i + 1]) || !char.IsDigit(value[i + 2]) || !char.IsDigit(value[i + 3]))
                continue;

            if (int.TryParse(value.AsSpan(i, 4), out var year) && year >= 1900 && year <= 2100)
                return year;
        }

        return null;
    }

    public async Task<List<FailedSubjectOption>> GetFailedSubjectOptionsForStudentAsync(int examScheduleId, string userId)
    {
        var schedule = await context.ExamSchedules!
            .AsNoTracking()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(es => es.Id == examScheduleId);

        if (schedule == null) return [];

        var instance = await context.SemesterInstances!
            .AsNoTracking()
            .Where(si => si.Id == schedule.SemesterInstanceId)
            .Select(si => new { si.SemesterId })
            .FirstOrDefaultAsync();
        if (instance == null) return [];

        var latestResults = await GetLatestResultsPerSubjectForSemesterAsync(userId, instance.SemesterId, schedule.ProgramId);
        var failedById = latestResults.Where(IsFailedResult).ToDictionary(r => r.SubjectOfferingId);
        if (failedById.Count == 0) return [];

        var failedIds = failedById.Keys.ToList();
        var offerings = await context.SubjectOfferings!
            .AsNoTracking()
            .Include(so => so.SubjectCatalog)
                .ThenInclude(sc => sc!.SubjectType)
            .Where(so => failedIds.Contains(so.Id))
            .OrderBy(so => so.DisplayOrder)
            .ToListAsync();

        var options = new List<FailedSubjectOption>();
        foreach (var offering in offerings)
        {
            var legs = ResolveFailedLegs(failedById[offering.Id], offering);
            if (legs != ReExamLegs.None)
                options.Add(new FailedSubjectOption { Offering = offering, FailedLegs = legs });
        }

        return options;
    }

    public async Task<List<int>> GetFailedSubjectOfferingIdsForSemesterAsync(string userId, int semesterId, int programId)
    {
        var latestPerSubject = await GetLatestResultsPerSubjectForSemesterAsync(userId, semesterId, programId);

        return latestPerSubject
            .Where(IsFailedResult)
            .Select(esr => esr.SubjectOfferingId)
            .ToList();
    }

    private async Task<List<ExamSubjectResult>> GetLatestResultsPerSubjectForSemesterAsync(string userId, int semesterId, int programId)
    {
        var cacheKey = (userId, semesterId, programId);
        if (_latestResultsCache.TryGetValue(cacheKey, out var cached))
            return cached;

        var scheduleIds = await context.ExamSchedules!
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(es => es.IsActive
                      && es.ProgramId == programId
                      && es.SemesterInstance!.SemesterId == semesterId)
            .Select(es => es.Id)
            .ToListAsync();

        if (scheduleIds.Count == 0)
        {
            _latestResultsCache[cacheKey] = [];
            return [];
        }

        var studentErIds = await GetStudentExamRegistrationIdsAsync(userId);

        // Never fall back to "all results for the semester" when the student has no
        // voucher-linked registrations: that matched every student's graded rows,
        // leaked other students' failures and drove the database to 100% DTU.
        // Legacy admin-created registrations have no student link at all, so the
        // only safe answer for this student is "no results".
        if (studentErIds.Count == 0)
        {
            _latestResultsCache[cacheKey] = [];
            return [];
        }

        // Project only the columns the eligibility checks need. Loading the full
        // 30+ column rows just to group them in memory was the other half of the
        // cost: every re-exam schedule repeated the same wide result set.
        var rows = await context.ExamRegistrations!
            .AsNoTracking()
            .Where(er => scheduleIds.Contains(er.ExamScheduleId)
                      && er.IsActive
                      && studentErIds.Contains(er.Id))
            .SelectMany(er => er.ExamSubjectResults!)
            .Where(esr => esr.IsActive
                       && (!string.IsNullOrEmpty(esr.GradeLetter)
                        || !string.IsNullOrEmpty(esr.GradeLetterTheory)
                        || !string.IsNullOrEmpty(esr.GradeLetterPractical)))
            .OrderByDescending(esr => esr.Id)
            .Select(esr => new
            {
                esr.Id,
                esr.SubjectOfferingId,
                esr.GradeLetter,
                esr.GradeLetterTheory,
                esr.GradeLetterPractical
            })
            .ToListAsync();

        // Ordered by Id descending, so the first row per offering is the latest.
        var results = rows
            .GroupBy(r => r.SubjectOfferingId)
            .Select(g => g.First())
            .Select(r => new ExamSubjectResult
            {
                Id = r.Id,
                SubjectOfferingId = r.SubjectOfferingId,
                GradeLetter = r.GradeLetter,
                GradeLetterTheory = r.GradeLetterTheory,
                GradeLetterPractical = r.GradeLetterPractical
            })
            .ToList();

        _latestResultsCache[cacheKey] = results;
        return results;
    }

    private static bool IsFailedResult(ExamSubjectResult esr) =>
        IsFailedGrade(esr.GradeLetter)
        || IsFailedGrade(esr.GradeLetterTheory)
        || IsFailedGrade(esr.GradeLetterPractical);

    internal static ReExamLegs ResolveFailedLegs(ExamSubjectResult esr, SubjectOffering offering)
    {
        var legs = ReExamLegs.None;
        if (IsFailedGrade(esr.GradeLetterTheory)) legs |= ReExamLegs.Theory;
        if (IsFailedGrade(esr.GradeLetterPractical)) legs |= ReExamLegs.Practical;

        if (legs == ReExamLegs.None && IsFailedGrade(esr.GradeLetter))
        {
            // Legacy row without per-part grades: assume the theory paper,
            // unless the offering has no theory at all.
            legs = offering.HasTheory ? ReExamLegs.Theory
                 : offering.HasPractical ? ReExamLegs.Practical
                 : ReExamLegs.None;
        }

        return legs;
    }

    /// <summary>
    /// Maps a student's chosen legs onto an offering. Missing/empty choices fall
    /// back to the offering's own flags; explicit legs are clamped to what the
    /// offering actually provides.
    /// </summary>
    private static ReExamLegs ResolveRegistrationLegs(Dictionary<int, ReExamLegs>? selection, int offeringId, SubjectOffering offering)
    {
        if (selection != null && selection.TryGetValue(offeringId, out var chosen) && chosen != ReExamLegs.None)
        {
            var resolved = ReExamLegs.None;
            if (offering.HasTheory && chosen.HasFlag(ReExamLegs.Theory)) resolved |= ReExamLegs.Theory;
            if (offering.HasPractical && chosen.HasFlag(ReExamLegs.Practical)) resolved |= ReExamLegs.Practical;
            if (resolved != ReExamLegs.None) return resolved;
        }

        return (offering.HasTheory ? ReExamLegs.Theory : ReExamLegs.None)
             | (offering.HasPractical ? ReExamLegs.Practical : ReExamLegs.None);
    }

    private async Task<StudentAdmission?> ResolveStudentAdmissionAsync(string userId)
    {
        if (_studentAdmissionCache.TryGetValue(userId, out var cached))
            return cached;

        var resolved = await FindAdmissionByAppUserIdAsync(userId);
        if (resolved == null)
        {
            var user = await context.Users.FindAsync(userId);
            if (user?.UserName != null)
            {
                var sr = await context.StudentRegistrations!
                    .AsNoTracking()
                    .FirstOrDefaultAsync(s => s.RegistrationNumber == user.UserName);

                // Only the admission the student's own registration points at. A student
                // whose registration has none yet has no admission here; the old fallback
                // (newest active admission in the same college and program) showed them a
                // classmate's semester and, worse, a classmate's fee exemption.
                if (sr?.StudentAdmissionId != null)
                {
                    resolved = await context.StudentAdmissions!
                        .AsNoTracking()
                        .FirstOrDefaultAsync(sa => sa.Id == sr.StudentAdmissionId.Value);
                }
            }
        }

        _studentAdmissionCache[userId] = resolved;
        return resolved;
    }

    public async Task<bool> IsStudentFeeExemptAsync(string userId)
    {
        var admission = await ResolveStudentAdmissionAsync(userId);
        return admission?.HasFeeExemption == true;
    }

    private async Task<List<int>> GetStudentExamRegistrationIdsAsync(string userId)
    {
        if (_studentExamRegistrationIdsCache.TryGetValue(userId, out var cached))
            return cached;

        var ids = await LoadStudentExamRegistrationIdsAsync(userId);
        _studentExamRegistrationIdsCache[userId] = ids;
        return ids;
    }

    private async Task<List<int>> LoadStudentExamRegistrationIdsAsync(string userId)
    {
        var user = await context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        if (user?.Email == null) return [];

        var sr = await context.StudentRegistrations!
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Email == user.Email && s.IsActive);
        if (sr == null) return [];

        var voucherIds = await context.ApplicationVouchers!
            .AsNoTracking()
            .Where(av => av.StudentRegistrationId == sr.Id)
            .Select(av => av.Id)
            .ToListAsync();

        if (voucherIds.Count == 0) return [];

        var baseFilter = context.ExamRegistrations!
            .AsNoTracking()
            .Where(er => er.ApplicationVoucherId != null
                      && voucherIds.Contains(er.ApplicationVoucherId!.Value)
                      && er.IsActive);

        // A transfer keeps RegistrationNumber, so the filter above still matches the OLD
        // program's registrations — which would keep serving the old program's exam forms,
        // marksheets, subject results, rejections, admit cards and payments. Narrow to the
        // student's CURRENT program via the schedule.
        //
        // Deliberately program-based rather than "active semester instance" based: a student
        // who is in Semester 3 must still see Semester 1/2 results and re-exam forms of their
        // OWN program, and those schedules sit in semester instances that are long closed.
        // A closed enrollment is a history record, not a visibility boundary.
        if (sr.ProgramId == null)
            return await baseFilter.Select(er => er.Id).ToListAsync();

        var currentProgramId = sr.ProgramId.Value;
        return await baseFilter
            .Where(er => context.ExamSchedules!
                .IgnoreQueryFilters()
                .Any(es => es.Id == er.ExamScheduleId
                       && es.ProgramId == currentProgramId))
            .Select(er => er.Id)
            .ToListAsync();
    }

    private async Task<List<ExamSchedule>> LoadExamSchedulesByIdsAsync(IEnumerable<int> scheduleIds)
    {
        var ids = scheduleIds.Distinct().ToList();
        if (ids.Count == 0) return new();

        return await context.ExamSchedules!
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(es => es.Level)
            .Include(es => es.ExamType)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Include(es => es.Program)
                .ThenInclude(p => p!.Faculty)
            .Where(es => ids.Contains(es.Id))
            .ToListAsync();
    }

    private static bool IsFailedGrade(string? gradeLetter)
    {
        if (string.IsNullOrEmpty(gradeLetter)) return false;
        var upper = gradeLetter.Trim().ToUpperInvariant();
        return upper is "F" or "NG";
    }

    private static readonly HashSet<string> ReExamTypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Supplementary", "Partial", "Chance", "Special Chance"
    };

    public static bool IsReExamTypeStatic(string? examTypeName) =>
        !string.IsNullOrEmpty(examTypeName) && ReExamTypeNames.Contains(examTypeName);

    public bool IsReExamType(string? examTypeName) => IsReExamTypeStatic(examTypeName);

    public async Task<int> CreatePaymentRequestLogWithSubjectsAsync(int examScheduleId, int studentRegistrationId, decimal amount, string paymentMethod, string invoiceNumber, Dictionary<int, ReExamLegs> subjectSelection, string? fullName = null, string? email = null, string? mobileNumber = null, string? dateOfBirthAd = null, string? transactionUuid = null)
    {
        var paymentTypes = await context.Set<PaymentType>()
            .AsNoTracking()
            .Where(pt => pt.IsActive && pt.PaymentTypeName != null)
            .ToListAsync();
        var paymentType = paymentTypes.FirstOrDefault(pt =>
            paymentMethod.Contains(pt.PaymentTypeName, StringComparison.OrdinalIgnoreCase));

        DateTime? dob = null;
        if (!string.IsNullOrEmpty(dateOfBirthAd) && DateTime.TryParse(dateOfBirthAd, out var parsedDob))
            dob = parsedDob;

        var subjectIds = subjectSelection.Keys.OrderBy(id => id).ToList();
        var selectedSubjectIds = ReExamSubjectSelection.Format(subjectSelection);

        var requestContent = $"{{\"method\":\"{paymentMethod}\",\"amount\":{amount},\"subjects\":[{string.Join(",", subjectIds)}]}}";
        if (!string.IsNullOrEmpty(transactionUuid))
            requestContent = requestContent[..^1] + $",\"transaction_uuid\":\"{transactionUuid}\"}}";

        var log = new PaymentRequestLog
        {
            ExamScheduleId = examScheduleId,
            StudentRegistrationId = studentRegistrationId,
            Amount = amount,
            InvoiceNumber = invoiceNumber,
            FullName = fullName ?? "",
            Email = email,
            MobileNumber = mobileNumber,
            CollegeId = userContext.CollegeId,
            DateOfBirthAd = dob,
            FullRequestContent = requestContent,
            PaymentTypeId = paymentType?.Id ?? paymentTypes.FirstOrDefault()?.Id ?? 0,
            PaymentProvider = PaymentProviders.Normalize(paymentMethod),
            PaymentStatus = PaymentStatusValues.Created,
            ForwardedTimestamp = DateTime.UtcNow,
            StudentCount = subjectIds.Count,
            SelectedSubjectIds = selectedSubjectIds,
            TransactionId = string.IsNullOrEmpty(transactionUuid) ? null : transactionUuid,
            ProviderReferenceId = string.IsNullOrEmpty(transactionUuid) ? null : transactionUuid
        };

        context.Set<PaymentRequestLog>().Add(log);
        await context.SaveChangesAsync();

        if (subjectIds.Count > 0)
        {
            context.Set<PaymentPracticalSubjects>().Add(new PaymentPracticalSubjects
            {
                PaymentRequestLogId = log.Id,
                PracticalSubjectsCount = subjectSelection.Values.Count(v => v.HasFlag(ReExamLegs.Practical)),
                TotalAmount = amount
            });
        }
        await context.SaveChangesAsync();

        return log.Id;
    }

    public async Task<int> CreatePaymentRequestLogAsync(int examScheduleId, int studentRegistrationId, decimal amount, string paymentMethod, string invoiceNumber, string? fullName = null, string? email = null, string? mobileNumber = null, string? dateOfBirthAd = null, string? transactionUuid = null)
    {
        var paymentTypes = await context.Set<PaymentType>()
            .AsNoTracking()
            .Where(pt => pt.IsActive && pt.PaymentTypeName != null)
            .ToListAsync();
        var paymentType = paymentTypes.FirstOrDefault(pt =>
            paymentMethod.Contains(pt.PaymentTypeName, StringComparison.OrdinalIgnoreCase));

        DateTime? dob = null;
        if (!string.IsNullOrEmpty(dateOfBirthAd) && DateTime.TryParse(dateOfBirthAd, out var parsedDob))
            dob = parsedDob;

        var requestContent = $"{{\"method\":\"{paymentMethod}\",\"amount\":{amount}}}";
        if (!string.IsNullOrEmpty(transactionUuid))
            requestContent = requestContent[..^1] + $",\"transaction_uuid\":\"{transactionUuid}\"}}";

        var log = new PaymentRequestLog
        {
            ExamScheduleId = examScheduleId,
            StudentRegistrationId = studentRegistrationId,
            Amount = amount,
            InvoiceNumber = invoiceNumber,
            FullName = fullName ?? "",
            Email = email,
            MobileNumber = mobileNumber,
            CollegeId = userContext.CollegeId,
            DateOfBirthAd = dob,
            FullRequestContent = requestContent,
            PaymentTypeId = paymentType?.Id ?? paymentTypes.FirstOrDefault()?.Id ?? 0,
            PaymentProvider = PaymentProviders.Normalize(paymentMethod),
            PaymentStatus = PaymentStatusValues.Created,
            ForwardedTimestamp = DateTime.UtcNow,
            StudentCount = 1,
            TransactionId = string.IsNullOrEmpty(transactionUuid) ? null : transactionUuid,
            ProviderReferenceId = string.IsNullOrEmpty(transactionUuid) ? null : transactionUuid
        };

        context.Set<PaymentRequestLog>().Add(log);
        await context.SaveChangesAsync();
        return log.Id;
    }

    // Initiates the Khalti ePayment request for an already-created log and persists the
    // returned pidx (ProviderReferenceId) in the same save as the status transition, so the
    // pidx is recorded BEFORE the payment URL is handed back to the frontend. The Khalti
    // secret key is used only inside IKhaltiService and is never returned or logged here.
    public async Task<(string Pidx, string PaymentUrl)?> InitiateKhaltiPaymentAsync(
        int logId, string returnUrl, string websiteUrl,
        string? customerFullName = null, string? customerEmail = null, string? customerPhone = null)
    {
        var log = await context.Set<PaymentRequestLog>()
            .FirstOrDefaultAsync(prl => prl.Id == logId);
        if (log == null)
            throw new InvalidOperationException($"Payment log {logId} not found.");

        if (string.IsNullOrWhiteSpace(customerEmail))
            customerEmail = null;
        else if (!IsValidEmail(customerEmail))
            customerEmail = null;

        var khaltiRequest = new KhaltiInitiateRequest
        {
            ReturnUrl = returnUrl,
            WebsiteUrl = websiteUrl,
            Amount = (long)(log.Amount * 100m),
            PurchaseOrderId = log.InvoiceNumber,
            PurchaseOrderName = $"Exam Fee #{log.InvoiceNumber}",
            CustomerInfo = new KhaltiCustomerInfo
            {
                Name = string.IsNullOrWhiteSpace(customerFullName) ? null : customerFullName,
                Email = customerEmail,
                Phone = string.IsNullOrWhiteSpace(customerPhone) ? null : customerPhone
            }
        };

        KhaltiInitiateResponse? response;
        try
        {
            response = await khaltiService.InitiatePaymentAsync(khaltiRequest);
        }
        catch (Exception)
        {
            log.PaymentStatus = PaymentStatusValues.Failed;
            log.PaymentRequestLogStatus = PaymentRequestLogStatuses.Failed;
            context.Set<PaymentResponseLog>().Add(new PaymentResponseLog
            {
                PaymentRequestLogId = log.Id,
                ResponseTimestamp = DateTime.UtcNow,
                IsSuccess = false,
                ResponseMessage = "Khalti initiate failed.",
                FullResponse = "Khalti initiate failed."
            });
            await context.SaveChangesAsync();
            throw;
        }

        if (response?.Pidx == null)
        {
            log.PaymentStatus = PaymentStatusValues.Failed;
            log.PaymentRequestLogStatus = PaymentRequestLogStatuses.Failed;
            context.Set<PaymentResponseLog>().Add(new PaymentResponseLog
            {
                PaymentRequestLogId = log.Id,
                ResponseTimestamp = DateTime.UtcNow,
                IsSuccess = false,
                ResponseMessage = "Khalti did not return a pidx.",
                FullResponse = string.IsNullOrEmpty(response?.PaymentUrl) ? "{ }" : $"{{\"payment_url\":\"{response.PaymentUrl}\"}}"
            });
            await context.SaveChangesAsync();
            return null;
        }

        // Persist the pidx (and payment URL) with the status transition BEFORE returning to
        // the caller. The secret key is not part of any of this.
        log.ProviderReferenceId = response.Pidx;
        log.TransactionId = response.Pidx;
        log.PaymentStatus = PaymentStatusValues.Initiated;
        log.InitiatedAt = DateTime.UtcNow;
        log.PaymentRequestLogStatus = PaymentRequestLogStatuses.Pending;

        context.Set<PaymentResponseLog>().Add(new PaymentResponseLog
        {
            PaymentRequestLogId = log.Id,
            ResponseTimestamp = DateTime.UtcNow,
            IsSuccess = true,
            ResponseMessage = "Khalti initiate succeeded.",
            FullResponse = System.Text.Json.JsonSerializer.Serialize(response)
        });

        await context.SaveChangesAsync();

        logger.LogInformation("InitiateKhaltiPaymentAsync: logId={LogId}, invoice={Invoice}, providerReferenceId={Pidx}",
            log.Id, log.InvoiceNumber, response.Pidx);

        return (response.Pidx, response.PaymentUrl ?? string.Empty);
    }

    private static bool IsValidEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return false;
        try
        {
            _ = new System.Net.Mail.MailAddress(email);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// The student's current program, or null when it cannot be resolved (legacy rows).
    /// This — not enrollment status — is the boundary for student-facing reads after a
    /// transfer: a closed enrollment is a history record, but a different program is a
    /// different course entirely.
    /// </summary>
    private async Task<int?> GetCurrentProgramIdAsync(int studentRegistrationId)
    {
        return await context.StudentRegistrations!
            .AsNoTracking()
            .Where(s => s.Id == studentRegistrationId)
            .Select(s => (int?)s.ProgramId)
            .FirstOrDefaultAsync();
    }

    private async Task<int?> GetCurrentProgramIdByRegistrationNumberAsync(string registrationNumber)
    {
        if (string.IsNullOrWhiteSpace(registrationNumber)) return null;

        var studentRegistrationId = await context.StudentRegistrations!
            .AsNoTracking()
            .Where(s => s.RegistrationNumber == registrationNumber)
            .Select(s => (int?)s.Id)
            .FirstOrDefaultAsync();

        if (studentRegistrationId == null) return null;

        return await GetCurrentProgramIdAsync(studentRegistrationId.Value);
    }

    public async Task<List<AdmitCard>> GetAdmitCardsForStudentAsync(string userId, int studentRegistrationId)
    {
        var studentErIds = await GetStudentExamRegistrationIdsAsync(userId);
        var currentProgramId = await GetCurrentProgramIdAsync(studentRegistrationId);

        // The direct StudentRegistrationId arm is narrowed to the student's CURRENT program.
        // Unchanged, it would keep serving admit cards of the old program's schedules even
        // though the exam-registration lookup above is already filtered.
        var admitCards = await context.Set<AdmitCard>()
            .AsNoTracking()
            .Where(ac => ac.IsActive
                      && (studentErIds.Contains(ac.ExamRegistrationId)
                          || (ac.StudentRegistrationId == studentRegistrationId
                              && (currentProgramId == null
                                  || context.ExamSchedules!
                                      .IgnoreQueryFilters()
                                      .Any(es => es.Id == ac.ExamScheduleId
                                             && es.ProgramId == currentProgramId.Value)))))
            .OrderByDescending(ac => ac.GeneratedDate)
            .ToListAsync();

        var schedules = await LoadExamSchedulesByIdsAsync(admitCards.Select(ac => ac.ExamScheduleId));
        foreach (var ac in admitCards)
        {
            ac.ExamSchedule = schedules.FirstOrDefault(s => s.Id == ac.ExamScheduleId);
        }

        return admitCards;
    }

    public async Task<bool> HasAdmitCardForScheduleAsync(int examScheduleId, string userId, int studentRegistrationId)
    {
        var studentErIds = await GetStudentExamRegistrationIdsAsync(userId);
        var currentProgramId = await GetCurrentProgramIdAsync(studentRegistrationId);

        return await context.Set<AdmitCard>()
            .AsNoTracking()
            .AnyAsync(ac => ac.ExamScheduleId == examScheduleId
                         && ac.IsActive
                         && (studentErIds.Contains(ac.ExamRegistrationId)
                             || (ac.StudentRegistrationId == studentRegistrationId
                                 && (currentProgramId == null
                                     || context.ExamSchedules!
                                         .IgnoreQueryFilters()
                                         .Any(es => es.Id == ac.ExamScheduleId
                                                && es.ProgramId == currentProgramId.Value)))));
    }

    public async Task<int?> GetAdmitCardIdForScheduleAsync(int examScheduleId, string userId, int studentRegistrationId)
    {
        var studentErIds = await GetStudentExamRegistrationIdsAsync(userId);
        var currentProgramId = await GetCurrentProgramIdAsync(studentRegistrationId);

        return await context.Set<AdmitCard>()
            .AsNoTracking()
            .Where(ac => ac.ExamScheduleId == examScheduleId
                      && ac.IsActive
                      && (studentErIds.Contains(ac.ExamRegistrationId)
                          || (ac.StudentRegistrationId == studentRegistrationId
                              && (currentProgramId == null
                                  || context.ExamSchedules!
                                      .IgnoreQueryFilters()
                                      .Any(es => es.Id == ac.ExamScheduleId
                                             && es.ProgramId == currentProgramId.Value)))))
            .Select(ac => (int?)ac.Id)
            .FirstOrDefaultAsync();
    }


    public async Task<List<PaymentRequestLog>> GetPaymentHistoryForStudentAsync(int studentRegistrationId)
    {
        var payments = await context.Set<PaymentRequestLog>()
            .AsNoTracking()
            .Include(prl => prl.PaymentType)
            .Where(prl => prl.StudentRegistrationId == studentRegistrationId
                       && (prl.PaymentRequestLogStatus == 1 || prl.PaymentRequestLogStatus == 3))
            .OrderByDescending(prl => prl.ForwardedTimestamp)
            .ToListAsync();

        var schedules = await LoadExamSchedulesByIdsAsync(payments.Select(prl => prl.ExamScheduleId));
        foreach (var payment in payments)
        {
            payment.ExamSchedule = schedules.FirstOrDefault(s => s.Id == payment.ExamScheduleId);
        }

        logger.LogInformation("GetPaymentHistoryForStudentAsync: studentRegId={StudentRegId}, paymentCount={Count}", studentRegistrationId, payments.Count);
        return payments;
    }

    public async Task<PaymentRequestLog?> GetPaymentLogByInvoiceNumberAsync(string invoiceNumber)
    {
        return await context.Set<PaymentRequestLog>()
            .AsNoTracking()
            .FirstOrDefaultAsync(prl => prl.InvoiceNumber == invoiceNumber);
    }

    public async Task<PaymentRequestLog?> GetPaymentLogByProviderReferenceAsync(string providerReferenceId)
    {
        if (string.IsNullOrWhiteSpace(providerReferenceId))
            return null;

        return await context.Set<PaymentRequestLog>()
            .AsNoTracking()
            .Where(prl => (prl.ProviderReferenceId != null && prl.ProviderReferenceId == providerReferenceId)
                       || (prl.TransactionId != null && prl.TransactionId == providerReferenceId))
            .OrderByDescending(prl => prl.ForwardedTimestamp)
            .FirstOrDefaultAsync();
    }

    public async Task<PaymentRequestLog?> FindPendingPaymentLogByStudentAsync(int studentRegistrationId)
    {
        return await context.Set<PaymentRequestLog>()
            .AsNoTracking()
            .Where(prl => prl.StudentRegistrationId == studentRegistrationId
                       && prl.PaymentRequestLogStatus == null)
            .OrderByDescending(prl => prl.ForwardedTimestamp)
            .FirstOrDefaultAsync();
    }

    public async Task<PaymentRequestLog?> FindPaymentLogByTransactionUuidAsync(string transactionUuid)
    {
        return await context.Set<PaymentRequestLog>()
            .AsNoTracking()
            .FirstOrDefaultAsync(prl => prl.TransactionId == transactionUuid);
    }

    /// <summary>
    /// Returns true when the student has at least one active exam registration, on a
    /// currently active and non-expired exam schedule, with an explicit verified status
    /// (CollegeVerified, AdminVerified, Registered or Withheld). Used to lock the student's
    /// profile so verified photo/signature and mandatory details cannot be changed
    /// from the student portal. Forms belonging to expired or deactivated schedules
    /// no longer lock the profile, so students can update their details for a new
    /// exam schedule.
    /// </summary>
    public async Task<bool> HasVerifiedExamFormAsync(string userId)
    {
        var registration = await GetStudentRegistrationByUserIdAsync(userId);
        if (registration == null) return false;

        var voucherIds = await context.ApplicationVouchers!
            .AsNoTracking()
            .Where(av => av.StudentRegistrationId == registration.Id)
            .Select(av => av.Id)
            .ToListAsync();

        if (voucherIds.Count == 0) return false;

        var today = DateOnly.FromDateTime(DateTime.Today);
        var todayDateTime = DateTime.Today;

        return await context.ExamRegistrations!
            .AsNoTracking()
            .AnyAsync(er => er.ApplicationVoucherId != null
                          && voucherIds.Contains(er.ApplicationVoucherId!.Value)
                          && er.IsActive
                          // Only an explicitly verified status locks the profile.
                          // Pending (1), Rejected (6) and undefined values (e.g. 0
                          // on admin-created rows) are not verified forms.
                          && (er.Status == RegistrationStatus.CollegeVerified
                              || er.Status == RegistrationStatus.AdminVerified
                              || er.Status == RegistrationStatus.Registered
                              || er.Status == RegistrationStatus.Withheld)
                          && er.ExamSchedule != null
                          && er.ExamSchedule.IsActive
                          // Same definition of "expired" used by the exam schedule screen:
                          // EndDate unless a still-valid ExtendedDate overrides it.
                          && (!er.ExamSchedule.EndDate.HasValue
                              || er.ExamSchedule.EndDate.Value >= today
                              || (er.ExamSchedule.ExtendedDate.HasValue
                                  && er.ExamSchedule.ExtendedDate.Value >= todayDateTime)));
    }

    public async Task<List<string>> GetMissingMandatoryProfileFieldsAsync(string? userId, string? userEmail, string? phoneNumber, string? profilePath, string? signaturePath)
    {
        var missing = new List<string>();

        var registration = !string.IsNullOrWhiteSpace(userId)
            ? await GetStudentRegistrationByUserIdAsync(userId)
            : await GetStudentRegistrationByEmailAsync(userEmail ?? "");
        var hasPhone = !string.IsNullOrWhiteSpace(phoneNumber)
            || (registration != null && (!string.IsNullOrWhiteSpace(registration.ContactNumber) || !string.IsNullOrWhiteSpace(registration.Phone)));

        if (!hasPhone)
            missing.Add("Phone Number");

        if (registration == null)
        {
            missing.Add("Province");
            missing.Add("District");
            missing.Add("Local Level");
            missing.Add("Gender");
            missing.Add("Ethnicity");
        }
        else
        {
            var permanentAddress = registration.PermanentAddress;
            if (permanentAddress?.LocalLevel == null)
                missing.Add("Local Level");
            if (permanentAddress?.LocalLevel?.District == null)
                missing.Add("District");
            if (permanentAddress?.LocalLevel?.District?.Province == null)
                missing.Add("Province");
            if (registration.Gender == null || registration.GenderId <= 0)
                missing.Add("Gender");
            if (registration.Ethnicity == null)
                missing.Add("Ethnicity");
        }

        if (string.IsNullOrWhiteSpace(profilePath))
            missing.Add("Profile Photo");

        if (string.IsNullOrWhiteSpace(signaturePath))
            missing.Add("Student Signature");

        return missing;
    }

    // Callback recovery: the gateway confirmed the payment (COMPLETE / Completed)
    // but the callback could not resolve the originating payment log (e.g. the
    // session was lost before the callback). Instead of silently dropping the
    // payment, record an unlinked log flagged as "pending verification" (status 3)
    // so the exam office can verify the payment receipt against the gateway and
    // complete the registration manually.
    public async Task<int> RecordUnresolvedCompletedPaymentAsync(
        int? examScheduleId,
        int studentRegistrationId,
        decimal amount,
        string paymentMethod,
        string transactionId,
        string responseData,
        string responseMessage,
        string? invoiceNumber = null,
        string? selectedSubjectIds = null)
    {
        var registration = await context.Set<StudentRegistration>()
            .AsNoTracking()
            .FirstOrDefaultAsync(sr => sr.Id == studentRegistrationId);

        // If the schedule could not be pinned down from the callback, fall back
        // to the student's most recent pending log so the record stays useful
        // for admin reconciliation.
        var resolvedScheduleId = examScheduleId;
        if (!resolvedScheduleId.HasValue)
        {
            var pending = await context.Set<PaymentRequestLog>()
                .AsNoTracking()
                .Where(prl => prl.StudentRegistrationId == studentRegistrationId
                           && prl.PaymentRequestLogStatus == null)
                .OrderByDescending(prl => prl.ForwardedTimestamp)
                .FirstOrDefaultAsync();
            if (pending != null) resolvedScheduleId = pending.ExamScheduleId;
        }

        var paymentType = await context.Set<PaymentType>()
            .AsNoTracking()
            .Where(pt => pt.IsActive && pt.PaymentTypeName != null)
            .FirstOrDefaultAsync(pt => paymentMethod.Contains(pt.PaymentTypeName, StringComparison.OrdinalIgnoreCase));

        var log = new PaymentRequestLog
        {
            ExamScheduleId = resolvedScheduleId ?? 0,
            StudentRegistrationId = studentRegistrationId,
            Amount = amount,
            InvoiceNumber = string.IsNullOrWhiteSpace(invoiceNumber)
                ? $"UNLINKED-{DateTime.UtcNow:yyyyMMddHHmmss}-{studentRegistrationId}"
                : invoiceNumber,
            FullName = registration?.FirstName != null
                ? registration.FirstName.GetFullName(registration.MiddleName, registration.LastName)
                : "Unknown Student",
            Email = registration?.Email,
            MobileNumber = registration?.ContactNumber ?? registration?.Phone,
            CollegeId = registration?.CollegeId,
            DateOfBirthAd = DateTime.TryParse(registration?.DateOfBirthAD, out var dob) ? dob : null,
            FullRequestContent = responseData,
            PaymentTypeId = paymentType?.Id ?? 0,
            PaymentProvider = PaymentProviders.Normalize(paymentMethod),
            PaymentStatus = PaymentStatusValues.Pending,
            ForwardedTimestamp = DateTime.UtcNow,
            StudentCount = string.IsNullOrWhiteSpace(selectedSubjectIds) ? 1 : selectedSubjectIds.Split(',').Length,
            SelectedSubjectIds = selectedSubjectIds,
            TransactionId = string.IsNullOrWhiteSpace(transactionId) ? null : transactionId,
            PaymentRequestLogStatus = 3
        };

        context.Set<PaymentRequestLog>().Add(log);
        await context.SaveChangesAsync();

        context.Set<PaymentResponseLog>().Add(new PaymentResponseLog
        {
            PaymentRequestLogId = log.Id,
            ResponseTimestamp = DateTime.UtcNow,
            IsSuccess = false,
            ResponseMessage = responseMessage,
            FullResponse = responseData
        });

        await context.SaveChangesAsync();
        return log.Id;
    }

    public async Task<bool> HasPaymentUnderVerificationAsync(int examScheduleId, int studentRegistrationId)
    {
        return await context.Set<PaymentRequestLog>()
            .AsNoTracking()
            .AnyAsync(prl => prl.ExamScheduleId == examScheduleId
                          && prl.StudentRegistrationId == studentRegistrationId
                          && (prl.PaymentRequestLogStatus == 3 || prl.PaymentRequestLogStatus == null));
    }

    public async Task<PaymentRequestLog?> MarkLatestPendingPaymentForVerificationAsync(
        int studentRegistrationId, string transactionId, string responseData, string responseMessage)
    {
        var log = await context.Set<PaymentRequestLog>()
            .Where(prl => prl.StudentRegistrationId == studentRegistrationId
                       && prl.PaymentRequestLogStatus == null
                       && (prl.TransactionId == null || prl.TransactionId == (string.IsNullOrWhiteSpace(transactionId) ? null : transactionId)))
            .OrderByDescending(prl => prl.ForwardedTimestamp)
            .FirstOrDefaultAsync();
        if (log == null) return null;

        log.TransactionId = string.IsNullOrWhiteSpace(transactionId) ? log.TransactionId : transactionId;
        if (string.IsNullOrEmpty(log.ProviderReferenceId) && !string.IsNullOrWhiteSpace(transactionId))
            log.ProviderReferenceId = transactionId;
        log.PaymentRequestLogStatus = 3;
        log.PaymentStatus = PaymentStatusValues.Pending;

        context.Set<PaymentResponseLog>().Add(new PaymentResponseLog
        {
            PaymentRequestLogId = log.Id,
            ResponseTimestamp = DateTime.UtcNow,
            IsSuccess = false,
            ResponseMessage = responseMessage,
            FullResponse = responseData
        });

        await context.SaveChangesAsync();
        return log;
    }

    public async Task<PaymentRequestLog?> MarkPaymentLogPendingVerificationAsync(int logId, string responseData, string responseMessage)
    {
        var log = await context.Set<PaymentRequestLog>().FirstOrDefaultAsync(prl => prl.Id == logId);
        if (log == null) return null;

        await context.Entry(log).ReloadAsync();

        // A completed payment is final: a repeat callback that can no longer be
        // verified must not push a paid log back to "pending verification".
        if (log.PaymentRequestLogStatus == 1)
        {
            logger.LogWarning("MarkPaymentLogPendingVerificationAsync: ignored for completed logId={LogId}", logId);
            return log;
        }

        log.PaymentRequestLogStatus = 3;
        log.PaymentStatus = PaymentStatusValues.Pending;

        context.Set<PaymentResponseLog>().Add(new PaymentResponseLog
        {
            PaymentRequestLogId = logId,
            ResponseTimestamp = DateTime.UtcNow,
            IsSuccess = false,
            ResponseMessage = responseMessage,
            FullResponse = responseData
        });

        await context.SaveChangesAsync();
        return log;
    }
}
