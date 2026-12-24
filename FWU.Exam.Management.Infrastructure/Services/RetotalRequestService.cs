using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

public class RetotalRequestService(
    AppDbContext context,
    IUserContext userContext,
    IGradeCalculationService gradeCalculationService,
    IPublishResultsService publishResultsService,
    IAuditLogWriter auditLogWriter) : IRetotalRequestService
{
    public async Task<(List<RetotalRequest> Items, int TotalCount)> GetRetotalRequestsAsync(int page, int pageSize, string? search, string sort, string sortDir)
    {
        var query = BuildQuery(search, sort, sortDir).ApplyScope(userContext);

        var totalCount = await query.CountAsync();
        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new RetotalRequest
            {
                Id = e.Id,
                ExamSubjectResultId = e.ExamSubjectResultId,
                StudentRegistrationId = e.StudentRegistrationId,
                ExamRegistrationId = e.ExamRegistrationId,
                RequestedDate = e.RequestedDate,
                Reason = e.Reason,
                Status = e.Status,
                OriginalGradeLetter = e.OriginalGradeLetter,
                OriginalObtainedMarks = e.OriginalObtainedMarks,
                RetotalledGradeLetter = e.RetotalledGradeLetter,
                RetotalledObtainedMarks = e.RetotalledObtainedMarks,
                ReviewedByUsername = e.ReviewedByUsername,
                ReviewedDate = e.ReviewedDate,
                AdminRemarks = e.AdminRemarks,
                FeeAmount = e.FeeAmount,
                FeePaid = e.FeePaid,
                IsActive = e.IsActive,
                ExamSubjectResult = e.ExamSubjectResult,
                StudentRegistration = e.StudentRegistration,
                ExamRegistration = e.ExamRegistration
            })
            .ToListAsync();

        await AttachSubjectsAsync(items);
        return (items, totalCount);
    }

    public async Task<List<RetotalRequest>> GetFilteredItemsAsync(string? search)
    {
        var query = BuildQuery(search, "Id", "asc").ApplyScope(userContext);
        var items = await query
            .Select(e => new RetotalRequest
            {
                Id = e.Id,
                ExamSubjectResultId = e.ExamSubjectResultId,
                StudentRegistrationId = e.StudentRegistrationId,
                ExamRegistrationId = e.ExamRegistrationId,
                RequestedDate = e.RequestedDate,
                Reason = e.Reason,
                Status = e.Status,
                OriginalGradeLetter = e.OriginalGradeLetter,
                OriginalObtainedMarks = e.OriginalObtainedMarks,
                ReviewedByUsername = e.ReviewedByUsername,
                ReviewedDate = e.ReviewedDate,
                AdminRemarks = e.AdminRemarks,
                FeeAmount = e.FeeAmount,
                FeePaid = e.FeePaid,
                IsActive = e.IsActive,
                ExamSubjectResult = e.ExamSubjectResult,
                StudentRegistration = e.StudentRegistration,
                ExamRegistration = e.ExamRegistration
            })
            .ToListAsync();

        await AttachSubjectsAsync(items);
        return items;
    }

    // A request the signed-in admin may act on: their own college's or faculty's.
    // Students have no admin scope, so none of these paths returns them anything.
    // A deleted request is only marked inactive, so every read leaves inactive rows out.
    private Task<RetotalRequest?> FindInScopeAsync(int id) =>
        context.RetotalRequests.ApplyScope(userContext).FirstOrDefaultAsync(r => r.Id == id && r.IsActive);

    // The list queries project the subject result without its subject. The pages and
    // exports print the subject's name, so it is loaded here for the rows on hand.
    private async Task AttachSubjectsAsync(List<RetotalRequest> items)
    {
        var resultIds = items
            .Where(i => i.ExamSubjectResult != null)
            .Select(i => i.ExamSubjectResult!.Id)
            .Distinct()
            .ToList();
        if (resultIds.Count == 0) return;

        var offerings = await context.ExamSubjectResults.AsNoTracking()
            .Where(esr => resultIds.Contains(esr.Id) && esr.SubjectOffering != null)
            .Select(esr => new { esr.Id, Offering = esr.SubjectOffering!, Catalog = esr.SubjectOffering!.SubjectCatalog })
            .ToDictionaryAsync(x => x.Id);

        foreach (var item in items)
        {
            if (item.ExamSubjectResult == null || !offerings.TryGetValue(item.ExamSubjectResult.Id, out var found)) continue;
            found.Offering.SubjectCatalog = found.Catalog;
            item.ExamSubjectResult.SubjectOffering = found.Offering;
        }
    }

    public async Task<RetotalRequest?> GetRetotalRequestByIdAsync(int id)
    {
        return await context.RetotalRequests
            .ApplyScope(userContext)
            .AsNoTracking()
            .Include(r => r.ExamSubjectResult)
                .ThenInclude(esr => esr!.SubjectOffering)
                    .ThenInclude(so => so!.SubjectCatalog)
            .Include(r => r.StudentRegistration)
            .Include(r => r.ExamRegistration)
                .ThenInclude(er => er!.ExamSchedule)
            .FirstOrDefaultAsync(r => r.Id == id && r.IsActive);
    }

    public async Task CreateRetotalRequestAsync(RetotalRequest retotalRequest)
    {
        context.RetotalRequests.Add(retotalRequest);
        await context.SaveChangesAsync();
    }

    public async Task UpdateRetotalRequestAsync(RetotalRequest retotalRequest)
    {
        var existing = await FindInScopeAsync(retotalRequest.Id);
        if (existing != null)
        {
            retotalRequest.TenantId = existing.TenantId;
            context.Entry(existing).CurrentValues.SetValues(retotalRequest);
            await context.SaveChangesAsync();
        }
    }

    public async Task<bool> DeleteRetotalRequestAsync(int id)
    {
        var retotalRequest = await FindInScopeAsync(id);
        if (retotalRequest == null)
            return false;

        retotalRequest.IsActive = false;
        await context.SaveChangesAsync();
        return true;
    }

    public async Task<bool> RetotalRequestExistsAsync(int id)
    {
        return await context.RetotalRequests.AnyAsync(e => e.Id == id);
    }

    public async Task MarkUnderReviewAsync(int id, string reviewedBy)
    {
        var request = await FindInScopeAsync(id);
        if (request != null && request.Status == RetotalStatus.Pending)
        {
            request.Status = RetotalStatus.UnderReview;
            request.ReviewedByUsername = reviewedBy;
            request.ReviewedDate = DateTime.UtcNow;
            await context.SaveChangesAsync();
        }
    }

    public async Task<RetotalApplyResultDto> ApproveRetotalRequestAsync(int id, string? retotalledGradeLetter, float? retotalledMarks, string? adminRemarks, string reviewedBy)
    {
        var request = await FindInScopeAsync(id);
        if (request == null)
            return new RetotalApplyResultDto { Success = false, Message = "The retotal request was not found or is outside your college or faculty." };

        if (request.Status != RetotalStatus.UnderReview)
            return new RetotalApplyResultDto { Success = false, Message = $"Only a request under review can be approved; this one is {request.Status}." };

        request.Status = RetotalStatus.Approved;
        request.RetotalledGradeLetter = retotalledGradeLetter;
        request.RetotalledObtainedMarks = retotalledMarks;
        request.AdminRemarks = adminRemarks;
        request.ReviewedByUsername = reviewedBy;
        request.ReviewedDate = DateTime.UtcNow;

        // The result the student asked to have re-totalled. A retotal is of the theory
        // paper, so the revised marks replace the theory marks.
        var result = await context.ExamSubjectResults
            .IgnoreQueryFilters()
            .Include(r => r.SubjectOffering).ThenInclude(so => so!.SubjectCatalog)
            .Include(r => r.ExamRegistration)
            .FirstOrDefaultAsync(r => r.Id == request.ExamSubjectResultId);

        if (result == null || !result.IsActive || result.SubjectOffering == null)
        {
            await context.SaveChangesAsync();
            return new RetotalApplyResultDto
            {
                Success = true,
                Message = "The request is approved and recorded, but its subject result no longer exists or is inactive, so no marks were changed."
            };
        }

        if (!retotalledMarks.HasValue)
        {
            await context.SaveChangesAsync();
            return new RetotalApplyResultDto
            {
                Success = true,
                Message = "The request is approved and recorded. No revised marks were entered, so the subject result was not changed."
            };
        }

        var form = result.ExamRegistration
                   ?? await context.ExamRegistrations.IgnoreQueryFilters().FirstAsync(er => er.Id == result.ExamRegistrationId);

        // What the result said before, kept on the request for the record.
        var previousTheory = result.ObtainedMarksTheory;
        var previousGrade = result.GradeLetter;
        request.OriginalObtainedMarks ??= previousTheory ?? result.ObtainedMarks;
        if (string.IsNullOrWhiteSpace(request.OriginalGradeLetter))
            request.OriginalGradeLetter = previousGrade;

        // The revised theory marks are the office's checked figure: they stand as both
        // entries of the double entry, and a theory status (absent and the like) no longer
        // applies once a mark exists.
        result.ObtainedMarksTheory = retotalledMarks;
        result.ObtainedMarksTheoryConfirm = retotalledMarks;
        result.TheoryMarkStatus = MarkStatus.Normal;
        await EnsureGradingSchemeAsync(result, form);
        gradeCalculationService.AssignGrades(result, result.SubjectOffering, result.IsSupplementary);

        // The computed grade is authoritative; the letter the office typed is kept in the
        // remarks when it differs.
        if (!string.IsNullOrWhiteSpace(retotalledGradeLetter)
            && !string.Equals(retotalledGradeLetter.Trim(), result.GradeLetter?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            var note = $"Office entered grade {retotalledGradeLetter.Trim()}; the grade computed from {FormatMarks(retotalledMarks)} marks, {result.GradeLetter}, was applied.";
            request.AdminRemarks = string.IsNullOrWhiteSpace(request.AdminRemarks) ? note : $"{request.AdminRemarks} {note}";
        }

        request.RetotalledGradeLetter = result.GradeLetter;
        request.RetotalledObtainedMarks = retotalledMarks;
        request.Status = RetotalStatus.Completed;

        // Save the marks first: the publish preview below reads them from the database.
        await context.SaveChangesAsync();

        var publishedUpdated = await RecomputePublishedRecordAsync(request, result, form);

        var confirmed = form.IsResultConfirmed;
        await auditLogWriter.LogAsync(
            ActivityTypes.RetotalApplied,
            $"Retotal request {request.Id} applied to subject result {result.Id}: theory {FormatMarks(previousTheory)} -> {FormatMarks(retotalledMarks)}, grade {previousGrade ?? "-"} -> {result.GradeLetter ?? "-"}"
            + (publishedUpdated ? "; the published result record was recomputed" : "")
            + (confirmed ? "; the exam form's result was confirmed" : "") + ".",
            new
            {
                requestId = request.Id,
                resultId = result.Id,
                examRegistrationId = form.Id,
                previousTheory,
                retotalledMarks,
                previousGrade,
                newGrade = result.GradeLetter,
                publishedRecordUpdated = publishedUpdated,
                resultWasConfirmed = confirmed,
                reviewedBy
            },
            severity: confirmed ? AuditSeverity.Warning : AuditSeverity.Info,
            entityName: nameof(RetotalRequest),
            entityId: request.Id.ToString(),
            actorUserId: userContext.UserId);

        var message = $"Retotal applied: theory marks {FormatMarks(previousTheory)} -> {FormatMarks(retotalledMarks)}, grade {previousGrade ?? "-"} -> {result.GradeLetter ?? "-"}."
                      + (publishedUpdated
                          ? " The student's published result was recomputed."
                          : " No published result exists for this student and exam yet; the change shows once it is published.")
                      + (confirmed ? " The exam form's result was confirmed; the retotal overrode the lock and is in the audit log." : "");

        return new RetotalApplyResultDto { Success = true, ResultUpdated = true, PublishedRecordUpdated = publishedUpdated, Message = message };
    }

    /// <summary>
    /// A row saved before grading schemes were stored per result has no scheme pinned; pin the
    /// one marks entry would use (the student's batch scheme for a re-exam, else the schedule's),
    /// so the regrade reads the same scale as the rest of the marks.
    /// </summary>
    private async Task EnsureGradingSchemeAsync(ExamSubjectResult result, ExamRegistration form)
    {
        if (result.GradingSchemeId.HasValue || result.SubjectOffering == null)
            return;

        var programId = result.SubjectOffering.ProgramId;
        var scheduleId = result.ExamScheduleId ?? form.ExamScheduleId;

        var schedule = await context.ExamSchedules
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.Id == scheduleId)
            .Select(s => new { ExamTypeName = s.ExamType != null ? s.ExamType.Name : null, s.SemesterInstance!.AcademicYearId })
            .FirstOrDefaultAsync();

        if (schedule?.ExamTypeName != null && StudentDashboardService.IsReExamTypeStatic(schedule.ExamTypeName))
        {
            var batchYears = await ExamRegistrationBinder.ResolveBatchAcademicYearIdsAsync(context, [form.Id]);
            var batchSchemes = await ExamRegistrationBinder.ResolveBatchSchemeIdsAsync(context, programId, batchYears);
            if (batchSchemes.TryGetValue(form.Id, out var batchScheme) && batchScheme.HasValue)
            {
                result.GradingSchemeId = batchScheme.Value;
                return;
            }
        }

        var scheme = gradeCalculationService.ResolveSchemeForProgram(programId, schedule?.AcademicYearId);
        if (scheme != null)
            result.GradingSchemeId = scheme.Id;
    }

    /// <summary>
    /// When the student's result for this exam is published, recompute their record from the
    /// marks as publishing would, and update it in place. Returns false when there is no
    /// published record, or when publishing would not list the student (for example a form
    /// that is not cleared).
    /// </summary>
    private async Task<bool> RecomputePublishedRecordAsync(RetotalRequest request, ExamSubjectResult result, ExamRegistration form)
    {
        var scheduleId = result.ExamScheduleId ?? form.ExamScheduleId;
        var registrationNumber = await context.StudentRegistrations
            .IgnoreQueryFilters()
            .Where(s => s.Id == request.StudentRegistrationId)
            .Select(s => s.RegistrationNumber)
            .FirstOrDefaultAsync();

        if (string.IsNullOrEmpty(registrationNumber))
            return false;

        var record = await context.ResultRecords
            .IgnoreQueryFilters()
            .Where(r => r.ExamScheduleId == scheduleId && r.RegistrationNumber == registrationNumber && r.CollegeId == form.CollegeId)
            .OrderBy(r => r.Id)
            .FirstOrDefaultAsync();

        if (record == null)
            return false;

        var preview = await publishResultsService.GetPreviewAsync(scheduleId, form.CollegeId);
        var student = preview?.Students.FirstOrDefault(s => s.ExamRegistrationId == form.Id);
        if (student == null)
            return false;

        float? theoryObtained = null, internalObtained = null, practicalObtained = null, totalObtained = null;
        foreach (var subject in student.Subjects)
        {
            if (subject.TheoryMarks.HasValue) theoryObtained = (theoryObtained ?? 0) + subject.TheoryMarks.Value;
            if (subject.InternalMarks.HasValue) internalObtained = (internalObtained ?? 0) + subject.InternalMarks.Value;
            if (subject.PracticalMarks.HasValue) practicalObtained = (practicalObtained ?? 0) + subject.PracticalMarks.Value;
            if (subject.TotalMarks.HasValue) totalObtained = (totalObtained ?? 0) + subject.TotalMarks.Value;
        }

        record.TheoryObtainedMarks = FormatMarks(theoryObtained);
        record.InternalObtainedMarks = FormatMarks(internalObtained);
        record.PracticalObtainedMarks = FormatMarks(practicalObtained);
        record.TotalObtainedMarks = FormatMarks(totalObtained);
        record.TotalGradePoints = student.GPA?.ToString("F2");
        record.Gpa = student.GPA?.ToString("F2");
        record.Result = student.Result;

        await context.SaveChangesAsync();
        return true;
    }

    /// <summary>The same formatting publishing uses for a result record's marks.</summary>
    private static string FormatMarks(float? marks)
    {
        if (!marks.HasValue) return "";
        return marks.Value % 1 == 0 ? ((int)marks.Value).ToString() : marks.Value.ToString("F1");
    }

    public async Task RejectRetotalRequestAsync(int id, string? adminRemarks, string reviewedBy)
    {
        var request = await FindInScopeAsync(id);
        if (request != null && (request.Status == RetotalStatus.Pending || request.Status == RetotalStatus.UnderReview))
        {
            request.Status = RetotalStatus.Rejected;
            request.AdminRemarks = adminRemarks;
            request.ReviewedByUsername = reviewedBy;
            request.ReviewedDate = DateTime.UtcNow;
            await context.SaveChangesAsync();
        }
    }

    public async Task<RetotalRequestSelectListsDto> GetSelectListDataAsync(RetotalRequest? retotalRequest = null)
    {
        var examSchedules = await context.ExamSchedules.AsNoTracking().ToListAsync();
        var students = await context.StudentRegistrations.AsNoTracking().ToListAsync();
        var subjects = await context.SubjectCatalogs.AsNoTracking().ToListAsync();

        return new RetotalRequestSelectListsDto
        {
            ExamSchedules = examSchedules.Select(es => new SelectOption { Id = es.Id, Name = es.ExamScheduleName }).ToList(),
            Students = students.Select(s => new SelectOption { Id = s.Id, Name = s.FirstName.GetFullName(s.MiddleName, s.LastName) }).ToList(),
            Subjects = subjects.Select(s => new SelectOption { Id = s.Id, Name = s.SubjectName }).ToList()
        };
    }

    private IQueryable<RetotalRequest> BuildQuery(string? search, string sort, string sortDir)
    {
        IQueryable<RetotalRequest> query = context.RetotalRequests.AsNoTracking()
            .Where(r => r.IsActive)
            .Include(r => r.ExamSubjectResult)
            .Include(r => r.StudentRegistration)
            .Include(r => r.ExamRegistration);

        if (!string.IsNullOrEmpty(search))
        {
            query = query.Where(r =>
                (r.Reason != null && r.Reason.Contains(search)) ||
                (r.ExamSubjectResult != null && r.ExamSubjectResult.GradeLetter != null && r.ExamSubjectResult.GradeLetter.Contains(search)) ||
                (r.StudentRegistration != null && r.StudentRegistration.RegistrationNumber != null && r.StudentRegistration.RegistrationNumber.Contains(search)) ||
                (r.StudentRegistration != null && (r.StudentRegistration.FirstName + (r.StudentRegistration.MiddleName != null ? " " + r.StudentRegistration.MiddleName : "") + (r.StudentRegistration.LastName != null ? " " + r.StudentRegistration.LastName : "")).Contains(search)));
        }

        var descending = sortDir.Equals("desc", StringComparison.OrdinalIgnoreCase);
        return sort.ToLower() switch
        {
            "status" => descending ? query.OrderByDescending(r => r.Status) : query.OrderBy(r => r.Status),
            "date" => descending ? query.OrderByDescending(r => r.RequestedDate) : query.OrderBy(r => r.RequestedDate),
            "student" => descending
                ? query.OrderByDescending(r => r.StudentRegistration != null ? r.StudentRegistration.FirstName : string.Empty)
                : query.OrderBy(r => r.StudentRegistration != null ? r.StudentRegistration.FirstName : string.Empty),
            _ => descending ? query.OrderByDescending(r => r.Id) : query.OrderBy(r => r.Id)
        };
    }
}
