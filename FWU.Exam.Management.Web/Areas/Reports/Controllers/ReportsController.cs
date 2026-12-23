using FWU.Exam.Management.Application.Helpers;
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

[Area("Reports")]
[RequirePermission("reports.summary")]
public class ReportsController(
    AppDbContext context,
    IUserContext userContext,
    ISubjectTriplicateService subjectTriplicateService,
    IAttendanceSheetService attendanceSheetService,
    IDuplicateRecordsReportService duplicateRecordsReportService) : Controller
{
    public IActionResult Index()
    {
        return View();
    }

    [RequirePermission("reports.collegepayments")]
    public async Task<IActionResult> CollegePayments(ReportFilterViewModel filter)
    {
        await PopulateSelectLists(filter);
        return View(filter);
    }

    [RequirePermission("reports.subjectcount")]
    public async Task<IActionResult> SubjectCount(ReportFilterViewModel filter)
    {
        await PopulateSelectLists(filter);
        return View(filter);
    }

    [RequirePermission("reports.subjecttriplicate")]
    public async Task<IActionResult> SubjectTriplicate(ReportFilterViewModel filter)
    {
        await PopulateSelectLists(filter);

        ViewData["ShowAcademicYearFilter"] = false;
        ViewData["ShowProgramFilter"] = false;
        ViewData["ShowSemesterFilter"] = false;
        ViewData["ShowExamTypeFilter"] = false;

        if (!filter.CollegeId.HasValue && userContext.CollegeId.HasValue)
            filter.CollegeId = userContext.CollegeId;

        var report = filter.ExamScheduleId.HasValue
            ? await subjectTriplicateService.BuildAsync(filter.ExamScheduleId, filter.CollegeId, filter.ProgramId)
            : null;

        return View(new SubjectTriplicateReportViewModel { Filter = filter, Report = report });
    }

    [RequirePermission("reports.subjecttriplicate")]
    public async Task<IActionResult> SubjectTriplicateExport(string format, ReportFilterViewModel filter)
    {
        var collegeId = filter.CollegeId ?? userContext.CollegeId;
        if (!filter.ExamScheduleId.HasValue)
            return NotFound();

        var report = await subjectTriplicateService.BuildAsync(filter.ExamScheduleId, collegeId, filter.ProgramId);
        if (report == null) return NotFound();

        var (contentType, extension) = SubjectTriplicateExporter.ResolveFormat(format);
        var bytes = string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase)
            ? SubjectTriplicateExporter.BuildPdf(report)
            : SubjectTriplicateExporter.BuildExcel(report);

        var fileName = $"SubjectTriplicate_{DateTime.Now:yyyyMMdd_HHmmss}.{extension}";
        return File(bytes, contentType, fileName);
    }

    [RequirePermission("reports.summary")]
    public async Task<IActionResult> Summary(ReportFilterViewModel filter)
    {
        await PopulateSelectLists(filter);
        return View(filter);
    }

    [RequirePermission("reports.tabulationtriplicate")]
    public async Task<IActionResult> TabulationTriplicate(ReportFilterViewModel filter)
    {
        await PopulateSelectLists(filter);
        return View(filter);
    }

    [RequirePermission("reports.programwisestudent")]
    public async Task<IActionResult> ProgramWiseStudent(ReportFilterViewModel filter)
    {
        await PopulateSelectLists(filter);
        return View(filter);
    }

    [RequirePermission("reports.attendanceheet")]
    public async Task<IActionResult> AttendanceSheet(ReportFilterViewModel filter)
    {
        await PopulateSelectLists(filter);

        ViewData["ShowAcademicYearFilter"] = false;
        ViewData["ShowProgramFilter"] = false;
        ViewData["ShowSemesterFilter"] = false;
        ViewData["ShowExamTypeFilter"] = false;

        var report = filter.ExamScheduleId.HasValue
            ? await attendanceSheetService.BuildAsync(
                filter.ExamScheduleId,
                filter.CollegeId ?? userContext.CollegeId,
                filter.ProgramId)
            : null;

        return View(new AttendanceSheetReportViewModel { Filter = filter, Report = report });
    }

    [RequirePermission("reports.attendanceheet")]
    public async Task<IActionResult> AttendanceSheetPrint(int? examScheduleId, int? collegeId, int? programId)
    {
        if (!examScheduleId.HasValue)
            return NotFound();

        var report = await attendanceSheetService.BuildAsync(
            examScheduleId.Value,
            collegeId ?? userContext.CollegeId,
            programId);

        if (report == null)
            return NotFound();

        return View(report);
    }

    [RequirePermission("reports.marksfoil")]
    public async Task<IActionResult> MarksFoil(ReportFilterViewModel filter)
    {
        await PopulateSelectLists(filter);
        return View(filter);
    }

    /// <summary>
    /// Rows that exist more than once under a key new rows can no longer repeat (H10).
    /// Read-only: the exam office decides what to do with each pair.
    /// </summary>
    [RequirePermission("reports.duplicates")]
    public async Task<IActionResult> Duplicates(CancellationToken cancellationToken)
    {
        var report = await duplicateRecordsReportService.BuildAsync(cancellationToken);
        return View(report);
    }

    [RequirePermission("reports.duplicates")]
    public async Task<IActionResult> DuplicatesExport(CancellationToken cancellationToken)
    {
        var report = await duplicateRecordsReportService.BuildAsync(cancellationToken);
        var bytes = DuplicateRecordsExporter.BuildExcel(report);
        var fileName = $"DuplicateRecords_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
    }

    [RequirePermission("reports.bankvoucherlist")]
    public async Task<IActionResult> BankVoucherList(ReportFilterViewModel filter)
    {
        await PopulateSelectLists(filter);
        return View(filter);
    }

    private async Task PopulateSelectLists(ReportFilterViewModel filter)
    {
        ViewData["AcademicYearId"] = new SelectList(
            await context.AcademicYears.AsNoTracking()
                .OrderByDescending(a => a.AcademicYearCode)
                .Select(a => new { a.Id, a.AcademicYearCode })
                .ToListAsync(),
            "Id", "AcademicYearCode", filter.AcademicYearId);

        ViewData["ExamScheduleId"] = new SelectList(
            await context.ExamSchedules.AsNoTracking()
                .ApplyScope(userContext)
                .OrderByDescending(e => e.ExamScheduleCode)
                .Select(e => new { e.Id, e.ExamScheduleName })
                .ToListAsync(),
            "Id", "ExamScheduleName", filter.ExamScheduleId);

        ViewData["ProgramId"] = new SelectList(
            await context.Programs.AsNoTracking()
                .ApplyScope(userContext)
                .Where(p => p.IsActive)
                .OrderBy(p => p.ProgramName)
                .Select(p => new { p.Id, p.ProgramName })
                .ToListAsync(),
            "Id", "ProgramName", filter.ProgramId);

        ViewData["CollegeId"] = new SelectList(
            await context.Colleges.AsNoTracking()
                .ApplyScope(userContext)
                .Where(c => c.IsActive)
                .OrderBy(c => c.Name)
                .Select(c => new { c.Id, c.Name })
                .ToListAsync(),
            "Id", "Name", filter.CollegeId);
        ViewData["ShowCollegeFilter"] = userContext.IsSuperAdmin || userContext.IsFacultyAdmin;

        ViewData["SemesterId"] = new SelectList(
            await context.Semesters.AsNoTracking()
                .OrderBy(s => s.Code)
                .Select(s => new
                {
                    s.Id,
                    Name = SemesterDisplayHelper.Format(s)
                })
                .ToListAsync(),
            "Id", "Name", filter.SemesterId);

        ViewData["ExamTypeId"] = new SelectList(
            await context.ExamTypes.AsNoTracking()
                .OrderBy(e => e.Name)
                .Select(e => new { e.Id, e.Name })
                .ToListAsync(),
            "Id", "Name", filter.ExamTypeId);
    }
}
