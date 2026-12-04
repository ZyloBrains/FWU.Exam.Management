using System.Globalization;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data;
using FWU.Exam.Management.Web.Authorization;
using FWU.Exam.Management.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Web.Areas.Exams.Controllers;

/// <summary>
/// Results → Marksheets. The user chooses a college and an exam, sees its students,
/// and opens or prints their marksheets. The marksheets are the ones Publish Results
/// shows, so they can be checked before the results are published.
/// </summary>
[Area("Exams")]
[RequirePermission("resultrecords.manage")]
public class MarksheetsController(
    IPublishResultsService publishResultsService,
    IUserContext userContext,
    AppDbContext context) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int? collegeId, int? examScheduleId)
    {
        var model = new MarksheetListViewModel { Colleges = await CollegesAsync() };

        // When only one college is offered, as always for a college admin, it is chosen.
        if (!collegeId.HasValue && model.Colleges.Count == 1)
            collegeId = int.Parse(model.Colleges[0].Value, CultureInfo.InvariantCulture);

        if (!collegeId.HasValue)
            return View(model);

        if (!await context.Colleges.AsNoTracking().ApplyScope(userContext).AnyAsync(c => c.Id == collegeId.Value))
            return Forbid();

        model.CollegeId = collegeId;
        model.Exams = await ExamsAsync(collegeId.Value);

        // An exam is used only when the chosen college has forms for it, which also
        // keeps it within the user's scope. Another one (left over after the college
        // was changed) is ignored, and the user chooses again.
        var examKey = examScheduleId?.ToString(CultureInfo.InvariantCulture);
        if (examKey != null && model.Exams.Any(e => e.Value == examKey))
        {
            model.ExamScheduleId = examScheduleId;
            model.Preview = await publishResultsService.GetPreviewAsync(examScheduleId!.Value, collegeId.Value);
        }

        return View(model);
    }

    private async Task<List<SelectListItem>> CollegesAsync()
    {
        var colleges = await context.Colleges
            .AsNoTracking()
            .ApplyScope(userContext)
            .Where(c => context.ExamRegistrations.Any(er => er.CollegeId == c.Id && er.IsActive))
            .Select(c => new { c.Id, c.Name })
            .ToListAsync();

        return colleges
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => new SelectListItem
            {
                Value = c.Id.ToString(CultureInfo.InvariantCulture),
                Text = string.IsNullOrWhiteSpace(c.Name) ? $"College {c.Id}" : c.Name
            })
            .ToList();
    }

    private async Task<List<SelectListItem>> ExamsAsync(int collegeId)
    {
        var scheduleIds = context.ExamRegistrations
            .AsNoTracking()
            .ApplyScope(userContext)
            .Where(er => er.CollegeId == collegeId && er.IsActive)
            .Select(er => er.ExamScheduleId);

        var exams = await context.ExamSchedules
            .AsNoTracking()
            .ApplyScope(userContext)
            .Where(es => scheduleIds.Contains(es.Id))
            .Select(es => new
            {
                es.Id,
                es.ExamScheduleName,
                Year = es.SemesterInstance != null && es.SemesterInstance.AcademicYear != null
                    ? es.SemesterInstance.AcademicYear.AcademicYearName
                    : null
            })
            .ToListAsync();

        return exams
            .OrderByDescending(e => e.Year, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.ExamScheduleName, StringComparer.OrdinalIgnoreCase)
            .Select(e => new SelectListItem
            {
                Value = e.Id.ToString(CultureInfo.InvariantCulture),
                Text = string.IsNullOrWhiteSpace(e.Year) ? e.ExamScheduleName : $"{e.ExamScheduleName} ({e.Year})"
            })
            .ToList();
    }
}
