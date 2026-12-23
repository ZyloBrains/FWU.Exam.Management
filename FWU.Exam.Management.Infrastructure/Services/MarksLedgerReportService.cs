using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// The marks ledger report (FWUEMIS VwLedgerDetail). The same ledger the exam marks export
/// builds, reached through the ordinary user scope (a college admin their college, a faculty
/// admin their faculty's colleges and programs) and the reports.marksledger permission.
/// </summary>
public class MarksLedgerReportService(
    AppDbContext context,
    IUserContext userContext,
    IGradeCalculationService gradeCalculationService) : IMarksLedgerReportService
{
    public async Task<ExamMarksLedgerDto?> BuildAsync(int examScheduleId, int collegeId, CancellationToken ct = default)
    {
        var schedule = await context.ExamSchedules
            .AsNoTracking()
            .ApplyScope(userContext)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(es => es.Program).ThenInclude(p => p!.Level)
            .Include(es => es.ExamType)
            .FirstOrDefaultAsync(es => es.Id == examScheduleId, ct);
        if (schedule == null) return null;

        var collegeInScope = await context.Colleges
            .AsNoTracking()
            .ApplyScope(userContext)
            .AnyAsync(c => c.Id == collegeId, ct);
        if (!collegeInScope) return null;

        // The same forms the exam marks export lists: active, not withheld or rejected.
        var registrationQuery = context.ExamRegistrations
            .ApplyScope(userContext)
            .Where(er => er.ExamScheduleId == schedule.Id
                      && er.CollegeId == collegeId
                      && er.IsActive
                      && er.Status != RegistrationStatus.Withheld
                      && er.Status != RegistrationStatus.Rejected);

        // The exam's grading scheme, by the schedule's program and academic year, gives
        // each grade its grade point (FWUEMIS GP) and so each subject its grade value.
        var scheme = gradeCalculationService.ResolveSchemeForProgram(
            schedule.ProgramId, schedule.SemesterInstance?.AcademicYearId);

        return await ExamMarksLedgerBuilder.LoadAsync(
            context, schedule, collegeId, registrationQuery, scheme,
            gradeCalculationService.GetGradePointValue, ct);
    }

    public async Task<List<SelectOption>> GetCollegesAsync(int examScheduleId)
    {
        var collegeIds = context.ExamRegistrations
            .ApplyScope(userContext)
            .Where(er => er.ExamScheduleId == examScheduleId && er.IsActive)
            .Select(er => er.CollegeId);

        return await context.Colleges
            .AsNoTracking()
            .ApplyScope(userContext)
            .Where(c => collegeIds.Contains(c.Id))
            .OrderBy(c => c.Name)
            .Select(c => new SelectOption { Id = c.Id, Name = c.Name })
            .ToListAsync();
    }
}
