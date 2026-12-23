using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using FWU.Exam.Management.Web.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Web.Areas.Exams.Controllers;

[Area("Exams")]
[RequirePermission("resultrecords.manage")]
public class PublishResultsController(
    IPublishResultsService publishResultsService,
    IUserContext userContext,
    AppDbContext context) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Preview(int examScheduleId, int? collegeId)
    {
        var schedule = await context.ExamSchedules
            .AsNoTracking()
            .ApplyScope(userContext)
            .Include(s => s.SemesterInstance)
            .ThenInclude(s => s!.AcademicYear)
            .Include(s => s.SemesterInstance)
            .ThenInclude(s => s!.Semester)
            .Include(s => s.Program)
            .Include(s => s.ExamType)
            .FirstOrDefaultAsync(s => s.Id == examScheduleId);

        if (schedule == null) return NotFound();

        var colleges = await GetCollegesForScheduleAsync(examScheduleId);

        if (colleges.Count == 0)
        {
            TempData["ErrorMessage"] = "No colleges have registered students for this exam schedule.";
            return RedirectToAction("Details", "ExamSchedules", new { id = examScheduleId });
        }

        if (!collegeId.HasValue && colleges.Count == 1)
            collegeId = int.Parse(colleges[0].Value!);

        ViewBag.Colleges = new SelectList(colleges, "Value", "Text", collegeId?.ToString());
        ViewBag.ExamScheduleId = examScheduleId;
        ViewBag.ScheduleName = schedule.ExamScheduleName;
        ViewBag.ProgramName = schedule.Program?.ProgramName;
        ViewBag.SemesterName = schedule.SemesterInstance?.Semester?.Name;
        ViewBag.AcademicYearName = schedule.SemesterInstance?.AcademicYear?.AcademicYearName;
        ViewBag.ExamTypeName = schedule.ExamType?.Name;

        if (!collegeId.HasValue)
            return View(new Application.DTOs.PublishResultsPreviewDto { ExamScheduleId = examScheduleId });

        if (!await CanManageResultsForAsync(examScheduleId, collegeId.Value))
            return Forbid();

        var preview = await publishResultsService.GetPreviewAsync(examScheduleId, collegeId.Value);
        return View(preview ?? new Application.DTOs.PublishResultsPreviewDto { ExamScheduleId = examScheduleId });
    }

    /// <summary>
    /// The marksheets of an exam and college, one page per student, to check and print
    /// before the results are published. With <paramref name="examRegistrationId"/> only
    /// that student's marksheet is shown.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Marksheets(int examScheduleId, int collegeId, int? examRegistrationId)
    {
        if (!await CanManageResultsForAsync(examScheduleId, collegeId))
            return Forbid();

        var preview = await publishResultsService.GetPreviewAsync(examScheduleId, collegeId);
        if (preview == null) return NotFound();

        if (examRegistrationId.HasValue)
        {
            preview.Students = preview.Students
                .Where(s => s.ExamRegistrationId == examRegistrationId.Value)
                .ToList();

            if (preview.Students.Count == 0) return NotFound();
        }

        ViewBag.SingleStudent = examRegistrationId.HasValue;
        return View(preview);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Publish(int examScheduleId, int collegeId)
    {
        if (!await CanManageResultsForAsync(examScheduleId, collegeId))
            return Forbid();

        var userId = userContext.UserId;
        var result = await publishResultsService.PublishResultsAsync(examScheduleId, collegeId, userId ?? "system");

        if (result.Success)
            TempData["SuccessMessage"] = result.Message;
        else
            TempData["ErrorMessage"] = result.Message;

        return RedirectToAction("Preview", new { examScheduleId, collegeId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LoadPreview(int examScheduleId, int? collegeId)
    {
        // "-- Select College --" posts no college: show the page without one, not Access Denied.
        if (collegeId is null or <= 0)
            return RedirectToAction("Preview", new { examScheduleId });

        return RedirectToAction("Preview", new { examScheduleId, collegeId });
    }

    // The college and schedule ids arrive from the query string or a form, so both are
    // checked against what the signed-in admin is allowed to manage: a college admin only
    // their own college, a faculty admin only their faculty's colleges and programs.
    private async Task<bool> CanManageResultsForAsync(int examScheduleId, int collegeId) =>
        await context.Colleges.AsNoTracking().ApplyScope(userContext).AnyAsync(c => c.Id == collegeId) &&
        await context.ExamSchedules.AsNoTracking().ApplyScope(userContext).AnyAsync(s => s.Id == examScheduleId);

    private async Task<List<SelectListItem>> GetCollegesForScheduleAsync(int examScheduleId)
    {
        var query = context.ExamRegistrations
            .AsNoTracking()
            .ApplyScope(userContext)
            .Where(r => r.ExamScheduleId == examScheduleId && r.IsActive);

        return await query
            .Select(r => r.College!)
            .Where(c => c != null)
            .Distinct()
            .OrderBy(c => c!.Name)
            .Select(c => new SelectListItem { Value = c!.Id.ToString(), Text = c.Name ?? $"College {c.Id}" })
            .ToListAsync();
    }
}
