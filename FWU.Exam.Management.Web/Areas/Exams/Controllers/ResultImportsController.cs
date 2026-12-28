using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Entities.Permissions;
using FWU.Exam.Management.Web.Authorization;
using FWU.Exam.Management.Web.Helpers;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace FWU.Exam.Management.Web.Areas.Exams.Controllers;

[Area("Exams")]
public class ResultImportsController(
    IExamResultImportService resultImportService,
    ILogger<ResultImportsController> logger) : Controller
{
    private const long MaxUploadBytes = 20 * 1024 * 1024;

    private const string XlsxContentType =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static readonly JsonSerializerOptions StreamJsonOptions = new(JsonSerializerDefaults.Web);

    [RequirePermission(Permissions.ResultsImport)]
    public async Task<IActionResult> Index()
    {
        try
        {
            // The service refuses everyone but a super admin or a faculty admin,
            // even when the permission was granted to another role by hand.
            var model = await resultImportService.GetPageAsync();
            return View(model);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpGet]
    [RequirePermission(Permissions.ResultsImport)]
    public async Task<IActionResult> GetFaculties() =>
        Json(await resultImportService.GetFacultiesAsync());

    [HttpGet]
    [RequirePermission(Permissions.ResultsImport)]
    public async Task<IActionResult> GetColleges(int? facultyId) =>
        Json(await resultImportService.GetCollegesAsync(facultyId));

    [HttpGet]
    [RequirePermission(Permissions.ResultsImport)]
    public async Task<IActionResult> GetAcademicYears(int collegeId) =>
        Json(await resultImportService.GetAcademicYearsAsync(collegeId));

    [HttpGet]
    [RequirePermission(Permissions.ResultsImport)]
    public async Task<IActionResult> GetLevels(int collegeId, int academicYearId) =>
        Json(await resultImportService.GetLevelsAsync(collegeId, academicYearId));

    [HttpGet]
    [RequirePermission(Permissions.ResultsImport)]
    public async Task<IActionResult> GetExamSchedules(int collegeId, int academicYearId, int levelId) =>
        Json(await resultImportService.GetExamSchedulesAsync(collegeId, academicYearId, levelId));

    [HttpGet]
    [RequirePermission(Permissions.ResultsImport)]
    public async Task<IActionResult> GetScheduleDetail(int examScheduleId, int collegeId)
    {
        try
        {
            return Json(await resultImportService.GetScheduleDetailAsync(examScheduleId, collegeId));
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpGet]
    [RequirePermission(Permissions.ResultsImport)]
    public async Task<IActionResult> GetSubjects(int examScheduleId, int collegeId)
    {
        try
        {
            return Json(await resultImportService.GetSubjectsByScheduleAsync(examScheduleId, collegeId));
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpGet]
    [RequirePermission(Permissions.ResultsImport)]
    public async Task<IActionResult> DownloadTemplate(int? examScheduleId, int? subjectOfferingId, int? collegeId)
    {
        try
        {
            var bytes = await resultImportService.DownloadTemplateAsync(examScheduleId, subjectOfferingId, collegeId);
            var fileBase = examScheduleId is > 0 && subjectOfferingId is > 0
                ? $"ResultImportTemplate_{examScheduleId}_{subjectOfferingId}"
                : "ResultImportTemplate";
            return File(bytes, XlsxContentType, $"{MarksPreviewExporter.SanitizeFileName(fileBase)}.xlsx");
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpGet]
    [RequirePermission(Permissions.ResultsExport)]
    public async Task<IActionResult> Export(int? examScheduleId, int? subjectOfferingId, int? collegeId, string? token)
    {
        try
        {
            var bytes = await resultImportService.ExportResultsAsync(
                examScheduleId, subjectOfferingId, collegeId, token);

            var fileBase = !string.IsNullOrWhiteSpace(token)
                ? "Results_ValidatedUpload"
                : $"Results_{examScheduleId}_{subjectOfferingId}";
            return File(bytes, XlsxContentType, $"{MarksPreviewExporter.SanitizeFileName(fileBase)}.xlsx");
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }

    /// <summary>Colleges for the exam marks export (a super admin's list comes from the forms).</summary>
    [HttpGet]
    [RequirePermission(Permissions.ResultsExport)]
    public async Task<IActionResult> GetCollegesForMarksExport(int? facultyId, CancellationToken cancellationToken)
    {
        try
        {
            return Json(await resultImportService.GetCollegesForMarksExportAsync(facultyId, cancellationToken));
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    /// <summary>The exams of a college for the exam marks export, active or finished.</summary>
    [HttpGet]
    [RequirePermission(Permissions.ResultsExport)]
    public async Task<IActionResult> GetExamsForMarksExport(int collegeId, CancellationToken cancellationToken)
    {
        try
        {
            return Json(await resultImportService.GetExamsForMarksExportAsync(collegeId, cancellationToken));
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    /// <summary>
    /// Every student's marks for one exam at one college: Excel in the result
    /// import layout, PDF as a ledger, or (format "core") Excel in the EMIS table
    /// layout for the office's core system. Marks not entered are blank cells.
    /// </summary>
    [HttpGet]
    [RequirePermission(Permissions.ResultsExport)]
    public async Task<IActionResult> ExportExamMarks(
        int examScheduleId,
        int collegeId,
        string? format,
        CancellationToken cancellationToken)
    {
        try
        {
            if (string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase))
            {
                var ledger = await resultImportService.GetExamMarksLedgerForPdfAsync(
                    examScheduleId, collegeId, cancellationToken);
                var pdf = ExamMarksLedgerPdfExporter.Build(ledger);
                return File(pdf, ExamMarksLedgerPdfExporter.ContentType,
                    $"{MarksPreviewExporter.SanitizeFileName(ledger.FileBaseName)}.pdf");
            }

            if (string.Equals(format, "core", StringComparison.OrdinalIgnoreCase))
            {
                var ledger = await resultImportService.GetExamMarksLedgerForCoreSystemAsync(
                    examScheduleId, collegeId, cancellationToken);
                return File(CoreSystemMarksExporter.Build(ledger), CoreSystemMarksExporter.ContentType,
                    $"{MarksPreviewExporter.SanitizeFileName(CoreSystemMarksExporter.FileBaseName(ledger))}.xlsx");
            }

            var excel = await resultImportService.ExportExamMarksExcelAsync(
                examScheduleId, collegeId, cancellationToken);
            return File(excel.Content, XlsxContentType,
                $"{MarksPreviewExporter.SanitizeFileName(excel.FileBaseName)}.xlsx");
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }

    [HttpPost]
    [RequirePermission(Permissions.ResultsImport)]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxUploadBytes + (1024 * 1024))]
    public async Task<IActionResult> Validate(
        IFormFile? file,
        int? examScheduleId,
        int? subjectOfferingId,
        int? collegeId,
        bool allowUpdate = false,
        bool createMissingForms = false)
    {
        if (file == null || file.Length == 0)
            return Json(new { success = false, message = "Select an .xlsx workbook to upload." });

        if (!string.Equals(Path.GetExtension(file.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
            return Json(new { success = false, message = "Only .xlsx workbooks are accepted." });

        if (file.Length > MaxUploadBytes)
            return Json(new { success = false, message = "The workbook exceeds the maximum size of 20 MB." });

        var hasSchedule = examScheduleId is > 0;
        var hasOffering = subjectOfferingId is > 0;
        if (hasSchedule != hasOffering)
            return Json(new { success = false, message = "Select both an exam schedule and a subject, or leave both unselected." });

        try
        {
            await using var stream = file.OpenReadStream();
            var result = await resultImportService.ValidateAsync(
                stream,
                file.FileName,
                file.Length,
                examScheduleId,
                subjectOfferingId,
                collegeId,
                allowUpdate,
                createMissingForms: createMissingForms);

            return Json(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (KeyNotFoundException ex)
        {
            return Json(new { success = false, message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return Json(new { success = false, message = ex.Message });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Result import validation failed for schedule {ExamScheduleId}, offering {SubjectOfferingId}.",
                examScheduleId, subjectOfferingId);
            return Json(new { success = false, message = "The workbook could not be validated. Please review the file and try again." });
        }
    }

    /// <summary>
    /// Same validation as <see cref="Validate"/>, but streams newline-delimited
    /// progress notifications (`type: "progress"`) before the final
    /// `type: "result"` payload so the upload UI can show column, row and data
    /// validation stages while they run.
    /// </summary>
    [HttpPost]
    [RequirePermission(Permissions.ResultsImport)]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxUploadBytes + (1024 * 1024))]
    public async Task ValidateProgress(
        IFormFile? file,
        int? examScheduleId,
        int? subjectOfferingId,
        int? collegeId,
        bool allowUpdate = false,
        bool createMissingForms = false)
    {
        Response.ContentType = "application/x-ndjson; charset=utf-8";
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Accel-Buffering"] = "no";

        var aborted = HttpContext.RequestAborted;

        async Task WriteLineAsync(object payload)
        {
            if (aborted.IsCancellationRequested) return;

            var json = JsonSerializer.Serialize(payload, StreamJsonOptions);
            var bytes = System.Text.Encoding.UTF8.GetBytes(json + "\n");
            await Response.Body.WriteAsync(bytes, aborted);
            await Response.Body.FlushAsync(aborted);
        }

        Task WriteResultAsync(object result) => WriteLineAsync(new { type = "result", result });

        if (file == null || file.Length == 0)
        {
            await WriteResultAsync(new { success = false, message = "Select an .xlsx workbook to upload." });
            return;
        }

        if (!string.Equals(Path.GetExtension(file.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            await WriteResultAsync(new { success = false, message = "Only .xlsx workbooks are accepted." });
            return;
        }

        if (file.Length > MaxUploadBytes)
        {
            await WriteResultAsync(new { success = false, message = "The workbook exceeds the maximum size of 20 MB." });
            return;
        }

        var hasSchedule = examScheduleId is > 0;
        var hasOffering = subjectOfferingId is > 0;
        if (hasSchedule != hasOffering)
        {
            await WriteResultAsync(new
            {
                success = false,
                message = "Select both an exam schedule and a subject, or leave both unselected."
            });
            return;
        }

        try
        {
            await using var stream = file.OpenReadStream();
            var result = await resultImportService.ValidateAsync(
                stream,
                file.FileName,
                file.Length,
                examScheduleId,
                subjectOfferingId,
                collegeId,
                allowUpdate,
                aborted,
                progress => WriteLineAsync(new
                {
                    type = "progress",
                    stage = progress.Stage,
                    percent = progress.Percent,
                    message = progress.Message
                }),
                createMissingForms);

            await WriteResultAsync(result);
        }
        catch (UnauthorizedAccessException ex)
        {
            // The service says which rule refused the upload (for example, who may
            // create exam forms); nothing in its messages is sensitive.
            await WriteLineAsync(new
            {
                type = "error",
                message = string.IsNullOrWhiteSpace(ex.Message)
                    ? "You are not authorised to validate this workbook."
                    : ex.Message
            });
        }
        catch (KeyNotFoundException ex)
        {
            await WriteResultAsync(new { success = false, message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            await WriteResultAsync(new { success = false, message = ex.Message });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Result import validation stream failed for schedule {ExamScheduleId}, offering {SubjectOfferingId}.",
                examScheduleId, subjectOfferingId);
            await WriteLineAsync(new
            {
                type = "error",
                message = "The workbook could not be validated. Please review the file and try again."
            });
        }
    }

    [HttpPost]
    [RequirePermission(Permissions.ResultsImport)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Commit(string? token, bool allowUpdate = false)
    {
        try
        {
            return Json(await resultImportService.CommitAsync(token ?? string.Empty, allowUpdate));
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (KeyNotFoundException ex)
        {
            return Json(new { success = false, message = ex.Message });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Result import commit failed.");
            return Json(new { success = false, message = "The import could not be completed. No changes were saved." });
        }
    }

    [HttpGet]
    [RequirePermission(Permissions.ResultsImport)]
    public async Task<IActionResult> DownloadErrorReport(string token)
    {
        try
        {
            var bytes = await resultImportService.DownloadErrorReportAsync(token);
            return File(bytes, XlsxContentType, "ResultImportErrors.xlsx");
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ex.Message);
        }
    }
}
