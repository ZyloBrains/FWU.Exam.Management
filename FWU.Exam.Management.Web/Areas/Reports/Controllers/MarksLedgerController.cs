using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data;
using FWU.Exam.Management.Web.Authorization;
using FWU.Exam.Management.Web.Helpers;
using FWU.Exam.Management.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Web.Areas.Reports.Controllers;

/// <summary>
/// The marks ledger report (FWUEMIS VwLedgerDetail): every student of an exam at one college
/// with each subject's marks, grade, grade point, credits and grade value, totals, SGPA and
/// result. Shown on screen, printed, or downloaded as Excel in the FWUEMIS layout or as the
/// PDF ledger the exam marks export also produces.
/// </summary>
[Area("Reports")]
[RequirePermission("reports.marksledger")]
public class MarksLedgerController(
    IMarksLedgerReportService ledgerService,
    IUserContext userContext,
    AppDbContext context) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int? academicYearId, int? programId, int? examScheduleId, int? collegeId)
    {
        var model = new MarksLedgerReportViewModel
        {
            AcademicYearId = academicYearId,
            ProgramId = programId,
            ExamScheduleId = examScheduleId,
            CollegeId = collegeId ?? (userContext.IsCollegeAdmin ? userContext.CollegeId : null)
        };

        await PopulateFiltersAsync(model);

        if (model.ExamScheduleId.HasValue && model.CollegeId.HasValue)
        {
            model.Ledger = await ledgerService.BuildAsync(model.ExamScheduleId.Value, model.CollegeId.Value);
            model.NotFound = model.Ledger == null;
        }

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Excel(int examScheduleId, int collegeId, CancellationToken cancellationToken)
    {
        var ledger = await ledgerService.BuildAsync(examScheduleId, collegeId, cancellationToken);
        if (ledger == null) return NotFound();

        var bytes = MarksLedgerExcelExporter.Build(ledger);
        return File(bytes, MarksLedgerExcelExporter.ContentType,
            $"{MarksPreviewExporter.SanitizeFileName("Ledger_" + ledger.ExamScheduleName + "_" + (ledger.CollegeCode ?? ledger.CollegeName))}.xlsx");
    }

    [HttpGet]
    public async Task<IActionResult> Pdf(int examScheduleId, int collegeId, CancellationToken cancellationToken)
    {
        var ledger = await ledgerService.BuildAsync(examScheduleId, collegeId, cancellationToken);
        if (ledger == null) return NotFound();

        var bytes = ExamMarksLedgerPdfExporter.Build(ledger);
        return File(bytes, ExamMarksLedgerPdfExporter.ContentType,
            $"{MarksPreviewExporter.SanitizeFileName("Ledger_" + ledger.ExamScheduleName + "_" + (ledger.CollegeCode ?? ledger.CollegeName))}.pdf");
    }

    /// <summary>
    /// Cascading lists: academic years that have exams in scope, programs of that year,
    /// exams of that program and year (finished exams included, since marks come in after
    /// the application window closes), and the colleges with forms on the chosen exam.
    /// </summary>
    private async Task PopulateFiltersAsync(MarksLedgerReportViewModel model)
    {
        var schedules = context.ExamSchedules
            .AsNoTracking()
            .ApplyScope(userContext)
            .Where(es => es.SemesterInstance != null);

        var years = await schedules
            .Select(es => new { es.SemesterInstance!.AcademicYearId, es.SemesterInstance.AcademicYear!.AcademicYearName })
            .Distinct()
            .OrderByDescending(y => y.AcademicYearName)
            .ToListAsync();
        model.AcademicYears = years
            .Select(y => new SelectListItem(y.AcademicYearName, y.AcademicYearId.ToString(), y.AcademicYearId == model.AcademicYearId))
            .ToList();

        if (!model.AcademicYearId.HasValue) return;

        var yearSchedules = schedules.Where(es => es.SemesterInstance!.AcademicYearId == model.AcademicYearId.Value);

        var programs = await yearSchedules
            .Where(es => es.Program != null)
            .Select(es => new { es.ProgramId, es.Program!.ProgramName })
            .Distinct()
            .OrderBy(p => p.ProgramName)
            .ToListAsync();
        model.Programs = programs
            .Select(p => new SelectListItem(p.ProgramName, p.ProgramId.ToString(), p.ProgramId == model.ProgramId))
            .ToList();

        if (!model.ProgramId.HasValue) return;

        var exams = await yearSchedules
            .Where(es => es.ProgramId == model.ProgramId.Value)
            .OrderBy(es => es.SemesterInstance!.Semester!.Number)
            .ThenBy(es => es.ExamScheduleName)
            .Select(es => new { es.Id, es.ExamScheduleName, ExamType = es.ExamType != null ? es.ExamType.Name : "" })
            .ToListAsync();
        model.ExamSchedules = exams
            .Select(e => new SelectListItem(
                string.IsNullOrEmpty(e.ExamType) ? e.ExamScheduleName : $"{e.ExamScheduleName} ({e.ExamType})",
                e.Id.ToString(), e.Id == model.ExamScheduleId))
            .ToList();

        if (!model.ExamScheduleId.HasValue) return;

        var colleges = await ledgerService.GetCollegesAsync(model.ExamScheduleId.Value);
        model.Colleges = colleges
            .Select(c => new SelectListItem(c.Name ?? $"College {c.Id}", c.Id.ToString(), c.Id == model.CollegeId))
            .ToList();

        // One college in scope (a college admin, or an exam sat at one college): pick it.
        if (!model.CollegeId.HasValue && colleges.Count == 1)
        {
            model.CollegeId = colleges[0].Id;
            model.Colleges[0].Selected = true;
        }
    }
}
