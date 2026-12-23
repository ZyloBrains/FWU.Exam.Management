using System.Text;
using ClosedXML.Excel;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data;
using FWU.Exam.Management.Infrastructure.Data.Models;
using FWU.Exam.Management.Web.Authorization;
using FWU.Exam.Management.Web.Helpers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Web.Areas.Exams.Controllers;

[Area("Exams")]
[RequirePermission("admitcards.view")]
[MaxPageSize(MaxPageSizeAttribute.ShowAll)]
public class AdmitCardsController(
    IAdmitCardService admitCardService,
    AppDbContext context,
    IUserContext userContext,
    IWebHostEnvironment env) : Controller
{
    public async Task<IActionResult> Index()
    {
        ViewBag.ExamSchedules = new SelectList(await context.ExamSchedules.AsNoTracking().ApplyScope(userContext).Select(es => new { es.Id, es.ExamScheduleName }).ToListAsync(), "Id", "ExamScheduleName");
        ViewBag.Colleges = new SelectList(await context.Colleges.AsNoTracking().ApplyScope(userContext).OrderBy(c => c.Name).ToListAsync(), "Id", "Name");
        ViewBag.Levels = new SelectList(await context.Levels.AsNoTracking().OrderBy(l => l.LevelName).ToListAsync(), "Id", "LevelName");
        ViewBag.Programs = new SelectList(await context.Programs.AsNoTracking().ApplyScope(userContext).OrderBy(p => p.ProgramName).ToListAsync(), "Id", "ProgramName");

        return View();
    }

    [HttpGet]
    public async Task<IActionResult> GetPagedData(string searchTerm = "", int page = 1, int pageSize = 10,
        string sort = "Id", string sortDir = "asc",
        int? examScheduleId = null, int? collegeId = null, int? levelId = null,
        int? programId = null, string? status = null)
    {
        var (items, totalCount) = await admitCardService.GetPagedDataAsync(
            searchTerm, page, pageSize, sort, sortDir,
            examScheduleId, collegeId, levelId, programId, status);

        return Json(new { data = items, totalCount });
    }

    [RequirePermission("admitcards.generate")]
    public async Task<IActionResult> Generate(int? examScheduleId)
    {
        ViewData["ExamScheduleId"] = new SelectList(context.ExamSchedules.AsNoTracking().ApplyScope(userContext).Select(es => new { es.Id, es.ExamScheduleName }), "Id", "ExamScheduleName", examScheduleId);

        if (examScheduleId.HasValue)
        {
            var registrations = await context.ExamRegistrations
                .Where(er => er.ExamScheduleId == examScheduleId.Value && er.IsActive)
                .Where(Domain.Constants.RegistrationStatusRules.Cleared)
                .ApplyScope(userContext)
                .Include(er => er.College)
                .ToListAsync();

            var existingTicketIds = await context.AdmitCards
                .Where(ht => ht.ExamScheduleId == examScheduleId.Value && ht.IsActive)
                .Select(ht => ht.ExamRegistrationId)
                .ToListAsync();

            var pendingRegistrations = registrations.Where(r => !existingTicketIds.Contains(r.Id)).ToList();
            var missingSymbolCount = pendingRegistrations.Count(r => string.IsNullOrEmpty(r.SymbolNumber));
            ViewBag.PendingCount = pendingRegistrations.Count;
            ViewBag.TotalCount = registrations.Count;
            ViewBag.ExistingCount = existingTicketIds.Count;
            ViewBag.MissingSymbolCount = missingSymbolCount;
            ViewBag.SelectedScheduleId = examScheduleId.Value;
        }

        return View();
    }

    [HttpPost]
    [RequirePermission("admitcards.generate")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GenerateConfirmed(int examScheduleId)
    {
        try
        {
            var admitCards = await admitCardService.GenerateBulkAdmitCardsAsync(examScheduleId);
            TempData["SuccessMessage"] = $"{admitCards.Count} admit card(s) generated successfully!";
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }
        return RedirectToAction(nameof(Index), new { examScheduleId });
    }

    [RequirePermission("admitcards.download")]
    public async Task<IActionResult> DownloadAll(int? examScheduleId, int? collegeId, int? levelId,
        int? programId, string? status, string? search = null)
    {
        var items = await admitCardService.GetAdmitCardsForDownloadAsync(
            examScheduleId, collegeId, levelId, programId, status, search);

        if (items.Count == 0)
        {
            TempData["ErrorMessage"] = "No admit cards found for the selected filters.";
            return RedirectToAction(nameof(Index));
        }

        var zipBytes = AdmitCardPdfExporter.BuildZip(items, env.WebRootPath);
        return File(zipBytes, "application/zip", $"AdmitCards_{DateTime.Now:yyyyMMdd_HHmmss}.zip");
    }

    [RequirePermission("admitcards.download")]
    public async Task<IActionResult> Download(int? id)
    {
        if (id == null) return NotFound();

        var admitCard = await admitCardService.GetAdmitCardByIdAsync(id.Value);
        if (admitCard == null) return NotFound();

        admitCard.IsDownloaded = true;
        admitCard.DownloadedDate = DateTime.UtcNow;
        await admitCardService.UpdateAdmitCardAsync(admitCard);

        return View("PrintAdmitCard", admitCard);
    }

    [RequirePermission("admitcards.delete")]
    public async Task<IActionResult> Delete(int? id)
    {
        if (id == null) return NotFound();

        var admitCard = await admitCardService.GetAdmitCardByIdAsync(id.Value);
        if (admitCard == null) return NotFound();

        return View(admitCard);
    }

    [HttpPost, ActionName("Delete")]
    [RequirePermission("admitcards.delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        try
        {
            await admitCardService.DeleteAdmitCardAsync(id);
            return RedirectToAction(nameof(Index));
        }
        catch (DbUpdateException)
        {
            TempData["ErrorMessage"] = "Cannot delete this record because it is referenced by other records. Please remove or reassign dependent records first.";
            return RedirectToAction(nameof(Index));
        }
        catch (Exception ex)
        {
            TempData["ErrorMessage"] = $"An error occurred while deleting: {ex.Message}";
            return RedirectToAction(nameof(Index));
        }
    }

    [RequirePermission("admitcards.delete")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAjax(int id)
    {
        try
        {
            await admitCardService.DeleteAdmitCardAsync(id);
            return Json(new { success = true, message = "Admit card deleted successfully!" });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = ex.Message });
        }
    }

    public async Task<IActionResult> Details(int? id)
    {
        if (id == null) return NotFound();

        var admitCard = await admitCardService.GetAdmitCardByIdAsync(id.Value);
        if (admitCard == null) return NotFound();

        return View(admitCard);
    }

    public async Task<IActionResult> ExportToCsv(string? search = null, int? examScheduleId = null)
    {
        var items = await admitCardService.GetFilteredItemsAsync(search, examScheduleId);

        var sb = new StringBuilder();
        sb.AppendLine("ID,Admit Card Number,Exam Schedule,Generated Date,Downloaded,Is Active");

        foreach (var item in items)
        {
            sb.AppendLine($"{item.Id},{(item.AdmitCardNumber ?? "").EscapeCsv()},{(item.ExamSchedule?.ExamScheduleName ?? "").EscapeCsv()},{item.GeneratedDate:yyyy-MM-dd},{(item.IsDownloaded ? "Yes" : "No")},{(item.IsActive ? "Yes" : "No")}");
        }

        var csvBytes = Encoding.UTF8.GetBytes(sb.ToString());
        return File(csvBytes, "text/csv", "AdmitCards.csv");
    }

    public async Task<IActionResult> ExportToPdf(string? search = null, int? examScheduleId = null)
    {
        var items = await admitCardService.GetFilteredItemsAsync(search, examScheduleId);
        return View("PrintPdf", items);
    }

    [HttpGet]
    public async Task<IActionResult> ExportToExcel(string? search = null, int? examScheduleId = null)
    {
        var items = await admitCardService.GetFilteredItemsAsync(search, examScheduleId);

        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("AdmitCards");

        var headers = new[] { "ID", "Admit Card Number", "Exam Schedule", "Generated Date", "Downloaded", "Is Active" };
        for (int i = 0; i < headers.Length; i++)
        {
            var cell = worksheet.Cell(1, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.Gray;
        }

        int row = 2;
        foreach (var item in items)
        {
            worksheet.Cell(row, 1).Value = item.Id;
            worksheet.Cell(row, 2).Value = item.AdmitCardNumber ?? "";
            worksheet.Cell(row, 3).Value = item.ExamSchedule?.ExamScheduleName ?? "";
            worksheet.Cell(row, 4).Value = item.GeneratedDate.ToString("yyyy-MM-dd");
            worksheet.Cell(row, 5).Value = item.IsDownloaded ? "Yes" : "No";
            worksheet.Cell(row, 6).Value = item.IsActive ? "Yes" : "No";
            row++;
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var content = stream.ToArray();
        return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "AdmitCards.xlsx");
    }

}
