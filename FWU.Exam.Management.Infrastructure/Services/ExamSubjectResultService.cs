using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure;
using Microsoft.EntityFrameworkCore;
using FWU.Exam.Management.Infrastructure.Data;

namespace FWU.Exam.Management.Infrastructure.Services;

public class ExamSubjectResultService(AppDbContext context, IUserContext userContext) : IExamSubjectResultService
{
    public async Task<(List<ExamSubjectResult> Items, int TotalCount)> GetExamSubjectResultsAsync(int page, int pageSize, string? search, string sort, string sortDir, int? examScheduleId = null, int? examRegistrationId = null)
    {
        var query = BuildQuery(search, sort, sortDir, examScheduleId, examRegistrationId);

        var totalCount = await query.CountAsync();
        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new ExamSubjectResult
            {
                Id = e.Id,
                ExamRegistrationId = e.ExamRegistrationId,
                ExamTypeId = e.ExamTypeId,
                SubjectOfferingId = e.SubjectOfferingId,
                ExamScheduleId = e.ExamScheduleId,
                ObtainedMarksTheory = e.ObtainedMarksTheory,
                ObtainedMarksTheoryConfirm = e.ObtainedMarksTheoryConfirm,
                ObtainedMarksPractical = e.ObtainedMarksPractical,
                ObtainedMarksPracticalConfirm = e.ObtainedMarksPracticalConfirm,
                ObtainedMarksTheoryInternal = e.ObtainedMarksTheoryInternal,
                ObtainedMarksPracticalInternal = e.ObtainedMarksPracticalInternal,
                GradeLetter = e.GradeLetter,
                Remarks = e.Remarks,
                IsActive = e.IsActive,
                IsSubmitted = e.IsSubmitted,
                ObtainedMarks = e.ObtainedMarks,
                ExamRegistration = e.ExamRegistration,
                ExamType = e.ExamType,
                SubjectOffering = e.SubjectOffering,
                ExamSchedule = e.ExamSchedule
            })
            .ToListAsync();

        return (items, totalCount);
    }

    public async Task<List<ExamSubjectResult>> GetFilteredItemsAsync(string? search, int? examScheduleId = null)
    {
        var query = BuildQuery(search, "Id", "asc", examScheduleId, null);
        return await query
            .Select(e => new ExamSubjectResult
            {
                Id = e.Id,
                ExamRegistrationId = e.ExamRegistrationId,
                ExamTypeId = e.ExamTypeId,
                SubjectOfferingId = e.SubjectOfferingId,
                ExamScheduleId = e.ExamScheduleId,
                ObtainedMarksTheory = e.ObtainedMarksTheory,
                GradeLetter = e.GradeLetter,
                IsSubmitted = e.IsSubmitted,
                ExamRegistration = e.ExamRegistration,
                ExamType = e.ExamType,
                SubjectOffering = e.SubjectOffering
            })
            .ToListAsync();
    }

    public async Task<ExamSubjectResult?> GetExamSubjectResultByIdAsync(int id)
    {
        return await ApplyUserScope(context.ExamSubjectResults)
            .AsNoTracking()
            .Include(e => e.ExamRegistration)
            .Include(e => e.ExamType)
            .Include(e => e.SubjectOffering)
                .ThenInclude(so => so!.SubjectCatalog)
            .Include(e => e.ExamSchedule)
            .FirstOrDefaultAsync(e => e.Id == id);
    }

    public const string DuplicateResultMessage = "This exam form already has an active result for this subject.";

    public async Task<(bool Success, string? Error)> CreateExamSubjectResultAsync(ExamSubjectResult examSubjectResult)
    {
        // One active result per form and subject (H10): the same rule the unique index
        // applies to rows added after its release.
        if (examSubjectResult.IsActive && await ActiveResultExistsAsync(examSubjectResult.ExamRegistrationId, examSubjectResult.SubjectOfferingId))
            return (false, DuplicateResultMessage);

        if (await IsFormConfirmedAsync(examSubjectResult.ExamRegistrationId))
            return (false, ResultConfirmationRules.LockedMessage);

        ApplyMarkStatuses(examSubjectResult);
        context.ExamSubjectResults.Add(examSubjectResult);
        try
        {
            await context.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            context.Entry(examSubjectResult).State = EntityState.Detached;
            return (false, DuplicateResultMessage);
        }
        return (true, null);
    }

    private Task<bool> ActiveResultExistsAsync(int examRegistrationId, int subjectOfferingId) =>
        context.ExamSubjectResults
            .IgnoreQueryFilters()
            .AnyAsync(r => r.IsActive
                        && r.ExamRegistrationId == examRegistrationId
                        && r.SubjectOfferingId == subjectOfferingId);

    public async Task UpdateExamSubjectResultAsync(ExamSubjectResult examSubjectResult)
    {
        var existing = await ApplyUserScope(context.ExamSubjectResults).FirstOrDefaultAsync(e => e.Id == examSubjectResult.Id);
        if (existing != null)
        {
            if (await IsFormConfirmedAsync(existing.ExamRegistrationId) || await IsFormConfirmedAsync(examSubjectResult.ExamRegistrationId))
                throw new InvalidOperationException(ResultConfirmationRules.LockedMessage);

            examSubjectResult.TenantId = existing.TenantId;
            ApplyMarkStatuses(examSubjectResult);
            context.Entry(existing).CurrentValues.SetValues(examSubjectResult);
            await context.SaveChangesAsync();
        }
    }

    /// <summary>A confirmed result (FWUEMIS IsResultConfirm) is locked against the editor too.</summary>
    private Task<bool> IsFormConfirmedAsync(int examRegistrationId) =>
        context.ExamRegistrations
            .IgnoreQueryFilters()
            .AnyAsync(er => er.Id == examRegistrationId && er.IsResultConfirmed);

    /// <summary>
    /// The raw result editor sets the three component statuses by hand. The combined
    /// status follows them, a component with a status keeps no number, and when the
    /// subject has a status its grade letter is the FWUEMIS token.
    /// </summary>
    private static void ApplyMarkStatuses(ExamSubjectResult result)
    {
        if (result.TheoryMarkStatus != MarkStatus.Normal)
        {
            result.ObtainedMarksTheory = null;
            result.ObtainedMarksTheoryConfirm = null;
        }

        if (result.PracticalMarkStatus != MarkStatus.Normal)
        {
            result.ObtainedMarksPractical = null;
            result.ObtainedMarksPracticalConfirm = null;
        }

        if (result.InternalMarkStatus != MarkStatus.Normal)
        {
            result.ObtainedMarksTheoryInternal = null;
            result.ObtainedMarksPracticalInternal = null;
        }

        result.MarkStatus = MarkStatusRules.Combine(result.TheoryMarkStatus, result.PracticalMarkStatus, result.InternalMarkStatus);
        if (result.MarkStatus != MarkStatus.Normal)
            result.GradeLetter = MarkStatusRules.Token(result.MarkStatus);
    }

    public async Task DeleteExamSubjectResultAsync(int id)
    {
        var examSubjectResult = await ApplyUserScope(context.ExamSubjectResults).FirstOrDefaultAsync(e => e.Id == id);
        if (examSubjectResult != null)
        {
            if (await IsFormConfirmedAsync(examSubjectResult.ExamRegistrationId))
                throw new InvalidOperationException(ResultConfirmationRules.LockedMessage);

            context.ExamSubjectResults.Remove(examSubjectResult);
            await context.SaveChangesAsync();
        }
    }

    public async Task<bool> ExamSubjectResultExistsAsync(int id)
    {
        return await context.ExamSubjectResults.AnyAsync(e => e.Id == id);
    }

    public async Task<ExamSubjectResultSelectListsDto> GetSelectListDataAsync(ExamSubjectResult? examSubjectResult = null)
    {
        var examRegistrationsQuery = context.ExamRegistrations
            .AsNoTracking()
            .Include(er => er.ApplicationVoucher)
            .AsQueryable();
        if (!userContext.IsSuperAdmin)
        {
            if (userContext.IsCollegeAdmin && userContext.CollegeId.HasValue)
                examRegistrationsQuery = examRegistrationsQuery.Where(er => er.CollegeId == userContext.CollegeId.Value);
            else if (userContext.IsFacultyAdmin && userContext.FacultyId.HasValue)
                examRegistrationsQuery = examRegistrationsQuery.Where(er => er.ExamSchedule != null && er.ExamSchedule.Program != null && er.ExamSchedule.Program.FacultyId == userContext.FacultyId.Value);
        }
        var examRegistrations = await examRegistrationsQuery.ToListAsync();

        var erIds = examRegistrations.Select(er => er.Id).ToList();
        var studentNames = await GetStudentNamesForExamRegistrationsAsync(erIds);

        var subjectOfferings = await context.SubjectOfferings.AsNoTracking()
            .Select(so => new { so.Id, SubjectName = so.SubjectCatalog != null ? so.SubjectCatalog.SubjectName : null })
            .ToListAsync();
        var examTypes = await context.ExamTypes.AsNoTracking().ToListAsync();

        var examSchedulesQuery = context.ExamSchedules.AsNoTracking();
        if (!userContext.IsSuperAdmin)
        {
            if (userContext.IsCollegeAdmin && userContext.CollegeId.HasValue)
            {
                var collegeProgramIds = await context.CollegePrograms.AsNoTracking()
                    .Where(cp => cp.CollegeId == userContext.CollegeId.Value)
                    .Select(cp => cp.ProgramId)
                    .ToListAsync();
                examSchedulesQuery = examSchedulesQuery.Where(es => es.Program != null && collegeProgramIds.Contains(es.Program.Id));
            }
            else if (userContext.IsFacultyAdmin && userContext.FacultyId.HasValue)
                examSchedulesQuery = examSchedulesQuery.Where(es => es.Program != null && es.Program.FacultyId == userContext.FacultyId.Value);
        }
        var examSchedules = await examSchedulesQuery.ToListAsync();

        return new ExamSubjectResultSelectListsDto
        {
            ExamRegistrations = examRegistrations.Select(er =>
            {
                studentNames.TryGetValue(er.Id, out var name);
                if (string.IsNullOrEmpty(name))
                    name = er.ApplicationVoucher?.StudentName;
                var label = !string.IsNullOrEmpty(er.SymbolNumber) ? er.SymbolNumber : $"Reg #{er.Id}";
                if (!string.IsNullOrEmpty(name)) label += $" - {name}";
                return new SelectOption { Id = er.Id, Name = label };
            }).ToList(),
            SubjectOfferings = subjectOfferings.Select(so => new SelectOption { Id = so.Id, Name = so.SubjectName ?? $"Offering #{so.Id}" }).ToList(),
            ExamTypes = examTypes.Select(et => new SelectOption { Id = et.Id, Name = et.Name }).ToList(),
            ExamSchedules = examSchedules.Select(es => new SelectOption { Id = es.Id, Name = es.ExamScheduleName }).ToList()
        };
    }

    // The rows a user may see or change: a faculty admin their faculty's programs, a
    // college admin their own college. The list and the by-id reads and writes share it,
    // so a row that is not in the list cannot be opened, edited or deleted by its id.
    private IQueryable<ExamSubjectResult> ApplyUserScope(IQueryable<ExamSubjectResult> query)
    {
        if (userContext.IsSuperAdmin)
            return query;

        if (userContext.IsFacultyAdmin && userContext.FacultyId.HasValue)
            return query.Where(e => e.SubjectOffering != null && e.SubjectOffering.Program != null && e.SubjectOffering.Program.FacultyId == userContext.FacultyId.Value);

        if (userContext.IsCollegeAdmin && userContext.CollegeId.HasValue)
            return query.Where(e => e.ExamRegistration != null && e.ExamRegistration.CollegeId == userContext.CollegeId.Value);

        return query;
    }

    private IQueryable<ExamSubjectResult> BuildQuery(string? search, string sort, string sortDir, int? examScheduleId = null, int? examRegistrationId = null)
    {
        var query = ApplyUserScope(context.ExamSubjectResults.AsNoTracking());

        if (examScheduleId.HasValue)
            query = query.Where(e => e.ExamScheduleId == examScheduleId.Value);

        if (examRegistrationId.HasValue)
            query = query.Where(e => e.ExamRegistrationId == examRegistrationId.Value);

        if (!string.IsNullOrEmpty(search))
        {
            query = query.Where(e =>
                (e.GradeLetter != null && e.GradeLetter.Contains(search)) ||
                (e.Remarks != null && e.Remarks.Contains(search)) ||
                (e.SubjectOffering != null && e.SubjectOffering.SubjectCatalog != null && e.SubjectOffering.SubjectCatalog.SubjectName != null && e.SubjectOffering.SubjectCatalog.SubjectName.Contains(search)));
        }

        var descending = sortDir.Equals("desc", StringComparison.OrdinalIgnoreCase);
        return sort.ToLower() switch
        {
            "grade" => descending ? query.OrderByDescending(e => e.GradeLetter) : query.OrderBy(e => e.GradeLetter),
            "subject" => descending
                ? query.OrderByDescending(e => e.SubjectOffering != null ? e.SubjectOffering.Id : 0)
                : query.OrderBy(e => e.SubjectOffering != null ? e.SubjectOffering.Id : 0),
            "issubmitted" => descending ? query.OrderByDescending(e => e.IsSubmitted) : query.OrderBy(e => e.IsSubmitted),
            _ => descending ? query.OrderByDescending(e => e.Id) : query.OrderBy(e => e.Id)
        };
    }

    public async Task<(List<ExamRegistrationGroupedDto> Items, int TotalCount)> GetRegistrationsWithSubjectResultsAsync(int page, int pageSize, string? search, int? examScheduleId = null)
    {
        var registrationsQuery = context.ExamRegistrations
            .AsNoTracking()
            .Include(er => er.ExamSchedule)
            .Include(er => er.College)
            .Include(er => er.AcademicYear)
            .Include(er => er.Program)
            .Include(er => er.ApplicationVoucher)
            .Include(er => er.ExamSubjectResults!)
                .ThenInclude(sr => sr.SubjectOffering!)
                    .ThenInclude(so => so!.SubjectCatalog)
            .Include(er => er.ExamSubjectResults!)
                .ThenInclude(sr => sr.ExamType)
            .AsQueryable();

        if (!userContext.IsSuperAdmin)
        {
            if (userContext.IsCollegeAdmin && userContext.CollegeId.HasValue)
                registrationsQuery = registrationsQuery.Where(er => er.CollegeId == userContext.CollegeId.Value);
            else if (userContext.IsFacultyAdmin && userContext.FacultyId.HasValue)
                registrationsQuery = registrationsQuery.Where(er => er.Program != null && er.Program.FacultyId == userContext.FacultyId.Value);
        }

        if (examScheduleId.HasValue)
            registrationsQuery = registrationsQuery.Where(er => er.ExamScheduleId == examScheduleId.Value);

        if (!string.IsNullOrEmpty(search))
        {
            registrationsQuery = registrationsQuery.Where(er =>
                (er.ExamRollNumber != null && er.ExamRollNumber.Contains(search)) ||
                (er.SymbolNumber != null && er.SymbolNumber.Contains(search)) ||
                (er.ExamSchedule != null && er.ExamSchedule.ExamScheduleName != null && er.ExamSchedule.ExamScheduleName.Contains(search)) ||
                (er.College != null && er.College.Name != null && er.College.Name.Contains(search)) ||
                (er.Program != null && er.Program.ProgramName != null && er.Program.ProgramName.Contains(search)) ||
                (er.ApplicationVoucher != null && er.ApplicationVoucher.StudentName != null && er.ApplicationVoucher.StudentName.Contains(search)) ||
                (er.SemesterEnrollment != null && er.SemesterEnrollment.StudentAdmission != null &&
                    (er.SemesterEnrollment.StudentAdmission.FirstName + (er.SemesterEnrollment.StudentAdmission.MiddleName != null ? " " + er.SemesterEnrollment.StudentAdmission.MiddleName : "") + (er.SemesterEnrollment.StudentAdmission.LastName != null ? " " + er.SemesterEnrollment.StudentAdmission.LastName : "")).Contains(search)));
        }

        registrationsQuery = registrationsQuery.OrderByDescending(er => er.Id);

        var totalCount = await registrationsQuery.CountAsync();
        var registrations = await registrationsQuery
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var erIds = registrations.Select(r => r.Id).ToList();
        var studentNames = await GetStudentNamesForExamRegistrationsAsync(erIds);

        var items = registrations.Select(er =>
        {
            studentNames.TryGetValue(er.Id, out var name);
            if (string.IsNullOrEmpty(name))
                name = er.ApplicationVoucher?.StudentName;
            return new ExamRegistrationGroupedDto
            {
                Id = er.Id,
                ExamScheduleId = er.ExamScheduleId,
                ExamScheduleName = er.ExamSchedule?.ExamScheduleName,
                CollegeId = er.CollegeId,
                CollegeName = er.College?.Name,
                AcademicYearId = er.AcademicYearId,
                AcademicYearName = er.AcademicYear?.AcademicYearName,
                ProgramsId = er.ProgramsId,
                ProgramName = er.Program?.ProgramName,
                ExamRollNumber = er.ExamRollNumber,
                SymbolNumber = er.SymbolNumber,
                StudentName = name,
                FeeEnclosed = er.FeeEnclosed,
                Status = er.Status,
                RegistrationDate = er.RegistrationDate,
                IsActive = er.IsActive,
                SubjectResults = er.ExamSubjectResults?.OrderBy(sr => sr.SubjectOffering?.SubjectCatalog?.SubjectCode).ToList() ?? []
            };
        }).ToList();

        return (items, totalCount);
    }

    private async Task<Dictionary<int, string>> GetStudentNamesForExamRegistrationsAsync(List<int> examRegistrationIds)
    {
        var names = new Dictionary<int, string>();

        var semEnrollments = await context.Set<SemesterEnrollment>()
            .AsNoTracking()
            .Include(se => se.StudentAdmission)
            .Include(se => se.ExamRegistrations)
            .Where(se => se.ExamRegistrations!.Any(er => examRegistrationIds.Contains(er.Id)))
            .ToListAsync();

        var userIds = semEnrollments
            .Select(se => se.StudentAdmission?.AppUserId)
            .Where(id => id != null)
            .Distinct()
            .Cast<string>()
            .ToList();

        var userNames = new Dictionary<string, string>();
        if (userIds.Count > 0)
        {
            userNames = await context.Users
                .AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .Select(u => new { u.Id, Name = u.FullName ?? u.Email ?? "" })
                .ToDictionaryAsync(u => u.Id, u => u.Name);
        }

        foreach (var se in semEnrollments)
        {
            if (se.ExamRegistrations == null) continue;
            var admission = se.StudentAdmission;
            var name = "";
            if (admission != null)
            {
                name = admission.FirstName.GetFullName(admission.MiddleName, admission.LastName);
                if (string.IsNullOrWhiteSpace(name) && admission.AppUserId != null
                    && userNames.TryGetValue(admission.AppUserId, out var n))
                    name = n;
            }
            foreach (var er in se.ExamRegistrations.Where(er => examRegistrationIds.Contains(er.Id)))
            {
                if (!string.IsNullOrEmpty(name))
                    names[er.Id] = name;
            }
        }

        return names;
    }
}
