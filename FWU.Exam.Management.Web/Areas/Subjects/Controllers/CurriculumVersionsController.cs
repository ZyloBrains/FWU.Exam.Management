using System.Text;
using ClosedXML.Excel;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Entities.Subjects;
using FWU.Exam.Management.Domain.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

using Microsoft.AspNetCore.Authorization;
using FWU.Exam.Management.Web.Authorization;

namespace FWU.Exam.Management.Web.Areas.Subjects.Controllers;

[Area("Subjects")]
[RequirePermission("curriculumversions.view")]
public class CurriculumVersionsController : Controller
{
    private readonly ICurriculumVersionService _curriculumVersionService;
    private readonly ISubjectOfferingService _subjectOfferingService;

    public CurriculumVersionsController(ICurriculumVersionService curriculumVersionService, ISubjectOfferingService subjectOfferingService)
    {
        _curriculumVersionService = curriculumVersionService;
        _subjectOfferingService = subjectOfferingService;
    }

    public async Task<IActionResult> Index(int page = 1, string? search = null, string sort = "id", string sortDir = "desc", int pageSize = 10)
    {
        var (items, totalCount) = await _curriculumVersionService.GetCurriculumVersionsAsync(page, pageSize, search, sort, sortDir);

        ViewBag.TotalCount = totalCount;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
        ViewBag.PageSize = pageSize;
        ViewBag.Search = search;
        ViewBag.Sort = sort;
        ViewBag.SortDir = sortDir;

        return View(items);
    }


    public async Task<IActionResult> ExportToCsv(int page = 1, int pageSize = 10, string? search = null, string sort = "id", string sortDir = "desc")
    {
        var items = await _curriculumVersionService.GetFilteredItemsAsync(page, pageSize, search, sort, sortDir);

        var sb = new StringBuilder();
        sb.AppendLine("Name,Program,Effective Year,Status");

        foreach (var c in items)
        {
            sb.AppendLine($"{c.Name.EscapeCsv()}," +
                           $"{(c.Program?.ProgramName ?? "-").EscapeCsv()}," +
                           $"{(c.EffectiveAcademicYear?.AcademicYearName ?? "-").EscapeCsv()}," +
                           $"{(c.IsActive ? "Active" : "Inactive")}");
        }

        var fileName = $"CurriculumVersions_Page{page}_{DateTime.Now:yyyyMMdd_HHmmss}.csv";
        var csvBytes = Encoding.UTF8.GetBytes(sb.ToString());
        return File(csvBytes, "text/csv", fileName);
    }

    [HttpGet]
    public async Task<IActionResult> ExportToExcel(int page = 1, int pageSize = 10, string? search = null, string sort = "id", string sortDir = "desc")
    {
        var items = await _curriculumVersionService.GetFilteredItemsAsync(page, pageSize, search, sort, sortDir);

        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Curriculum Versions");

        var headers = new[] { "Name", "Program", "Effective Year", "Status" };
        for (int i = 0; i < headers.Length; i++)
        {
            var cell = worksheet.Cell(1, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.LightGray;
        }

        int row = 2;
        foreach (var c in items)
        {
            worksheet.Cell(row, 1).Value = c.Name ?? "-";
            worksheet.Cell(row, 2).Value = c.Program?.ProgramName ?? "-";
            worksheet.Cell(row, 3).Value = c.EffectiveAcademicYear?.AcademicYearName ?? "-";
            worksheet.Cell(row, 4).Value = c.IsActive ? "Active" : "Inactive";
            row++;
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var content = stream.ToArray();

        var fileName = $"CurriculumVersions_Page{page}_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";
        return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
    }

    public async Task<IActionResult> ExportToPdf(int page = 1, int pageSize = 10, string? search = null, string sort = "id", string sortDir = "desc")
    {
        var (items, totalCount) = await _curriculumVersionService.GetCurriculumVersionsAsync(page, pageSize, search, sort, sortDir);

        ViewBag.CurrentPage = page;
        ViewBag.PageSize = pageSize;
        ViewBag.TotalCount = totalCount;
        ViewBag.Search = search;
        ViewBag.Sort = sort;
        ViewBag.SortDir = sortDir;

        return View("PrintPdf", items);
    }

    public async Task<IActionResult> Details(int? id)
    {
        if (id == null) return NotFound();

        var curriculumVersion = await _curriculumVersionService.GetCurriculumVersionByIdAsync(id.Value);
        if (curriculumVersion == null) return NotFound();

        var offerings = await _subjectOfferingService.GetSubjectOfferingsByCurriculumVersionAsync(id.Value);
        ViewBag.SubjectCount = offerings.Count;
        ViewBag.SubjectOfferings = offerings;

        return View(curriculumVersion);
    }

    [HttpGet]
    [RequirePermission("curriculumversions.create")]
    public async Task<IActionResult> Copy(int? id)
    {
        if (id == null) return NotFound();

        var curriculumVersion = await _curriculumVersionService.GetCurriculumVersionByIdAsync(id.Value);
        if (curriculumVersion == null) return NotFound();

        var (programs, academicYears) = await _curriculumVersionService.GetSelectListsAsync();
        ViewData["EffectiveAcademicYearId"] = new SelectList(academicYears, "Id", "AcademicYearName");
        ViewData["SourceName"] = curriculumVersion.Name;
        ViewData["SourceProgram"] = curriculumVersion.Program?.ProgramName ?? "-";

        return View(curriculumVersion);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("curriculumversions.create")]
    public async Task<IActionResult> Copy(int id, int effectiveAcademicYearId, string name)
    {
        // The source must be a version the user may see; the copy goes to the same program.
        var source = await _curriculumVersionService.GetCurriculumVersionByIdAsync(id);
        if (source == null) return NotFound();

        string? error = effectiveAcademicYearId <= 0 || string.IsNullOrWhiteSpace(name)
            ? "Please provide a version name and target academic year."
            : await _curriculumVersionService.ValidateProgramAndYearAsync(source.ProgramId, effectiveAcademicYearId);
        if (error != null)
        {
            ModelState.AddModelError("", error);
            var (_, academicYears) = await _curriculumVersionService.GetSelectListsAsync();
            ViewData["EffectiveAcademicYearId"] = new SelectList(academicYears, "Id", "AcademicYearName", effectiveAcademicYearId);
            ViewData["SourceName"] = source.Name;
            ViewData["SourceProgram"] = source.Program?.ProgramName ?? "-";
            return View(source);
        }

        var newVersion = await _curriculumVersionService.CopyCurriculumVersionAsync(id, effectiveAcademicYearId, name.Trim());
        if (newVersion == null)
        {
            TempData["ErrorMessage"] = "Copy failed. Source curriculum version not found.";
            return RedirectToAction(nameof(Index));
        }

        TempData["SuccessMessage"] = $"Curriculum version \"{newVersion.Name}\" copied successfully.";
        return RedirectToAction(nameof(Details), new { id = newVersion.Id });
    }

    [RequirePermission("curriculumversions.create")]
    public async Task<IActionResult> Create()
    {
        var (programs, academicYears) = await _curriculumVersionService.GetSelectListsAsync();
        ViewData["ProgramId"] = new SelectList(programs, "Id", "ProgramName");
        ViewData["EffectiveAcademicYearId"] = new SelectList(academicYears, "Id", "AcademicYearName");
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("curriculumversions.create")]
    public async Task<IActionResult> Create([Bind("Id,Name,ProgramId,EffectiveAcademicYearId,Description,IsActive")] CurriculumVersion curriculumVersion)
    {
        if (ModelState.IsValid)
            await AddScopeErrorAsync(curriculumVersion);

        if (ModelState.IsValid)
        {
            await _curriculumVersionService.CreateCurriculumVersionAsync(curriculumVersion);
            TempData["SuccessMessage"] = "Curriculum version created successfully!";
            return RedirectToAction(nameof(Index));
        }
        var (programs, academicYears) = await _curriculumVersionService.GetSelectListsAsync(curriculumVersion.ProgramId, curriculumVersion.EffectiveAcademicYearId);
        ViewData["ProgramId"] = new SelectList(programs, "Id", "ProgramName", curriculumVersion.ProgramId);
        ViewData["EffectiveAcademicYearId"] = new SelectList(academicYears, "Id", "AcademicYearName", curriculumVersion.EffectiveAcademicYearId);
        return View(curriculumVersion);
    }

    [RequirePermission("curriculumversions.edit")]
    public async Task<IActionResult> Edit(int? id)
    {
        if (id == null) return NotFound();

        var curriculumVersion = await _curriculumVersionService.GetCurriculumVersionByIdAsync(id.Value);
        if (curriculumVersion == null) return NotFound();

        var (programs, academicYears) = await _curriculumVersionService.GetSelectListsAsync(curriculumVersion.ProgramId, curriculumVersion.EffectiveAcademicYearId);
        ViewData["ProgramId"] = new SelectList(programs, "Id", "ProgramName", curriculumVersion.ProgramId);
        ViewData["EffectiveAcademicYearId"] = new SelectList(academicYears, "Id", "AcademicYearName", curriculumVersion.EffectiveAcademicYearId);
        return View(curriculumVersion);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("curriculumversions.edit")]
    public async Task<IActionResult> Edit(int id, [Bind("Id,Name,ProgramId,EffectiveAcademicYearId,Description,IsActive")] CurriculumVersion curriculumVersion)
    {
        if (id != curriculumVersion.Id) return NotFound();

        // The version being changed must itself be one the user may see.
        if (await _curriculumVersionService.GetCurriculumVersionByIdAsync(id) == null) return NotFound();

        if (ModelState.IsValid)
            await AddScopeErrorAsync(curriculumVersion);

        if (ModelState.IsValid)
        {
            try
            {
                await _curriculumVersionService.UpdateCurriculumVersionAsync(curriculumVersion);
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!await _curriculumVersionService.CurriculumVersionExistsAsync(curriculumVersion.Id))
                    return NotFound();
                throw;
            }
            TempData["SuccessMessage"] = "Curriculum version updated successfully!";
            return RedirectToAction(nameof(Index));
        }
        var (programs, academicYears) = await _curriculumVersionService.GetSelectListsAsync(curriculumVersion.ProgramId, curriculumVersion.EffectiveAcademicYearId);
        ViewData["ProgramId"] = new SelectList(programs, "Id", "ProgramName", curriculumVersion.ProgramId);
        ViewData["EffectiveAcademicYearId"] = new SelectList(academicYears, "Id", "AcademicYearName", curriculumVersion.EffectiveAcademicYearId);
        return View(curriculumVersion);
    }

    // A faculty admin may only file a version under one of their faculty's programs, and only
    // for one of this tenant's academic years; a posted id is never trusted for either.
    private async Task AddScopeErrorAsync(CurriculumVersion curriculumVersion)
    {
        var error = await _curriculumVersionService.ValidateProgramAndYearAsync(
            curriculumVersion.ProgramId, curriculumVersion.EffectiveAcademicYearId);
        if (error != null)
            ModelState.AddModelError(nameof(CurriculumVersion.ProgramId), error);
    }

    [RequirePermission("curriculumversions.delete")]
    public async Task<IActionResult> Delete(int? id)
    {
        if (id == null) return NotFound();

        var curriculumVersion = await _curriculumVersionService.GetCurriculumVersionByIdAsync(id.Value);
        if (curriculumVersion == null) return NotFound();

        return View(curriculumVersion);
    }

    [HttpPost, ActionName("Delete")]
    [ValidateAntiForgeryToken]
    [RequirePermission("curriculumversions.delete")]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        try
        {
            var (deleted, skipped) = await _curriculumVersionService.DeleteCurriculumVersionAsync(id);
            if (deleted)
                TempData["SuccessMessage"] = "Curriculum version deleted successfully!";
            else
                TempData["ErrorMessage"] = $"{skipped} subject offering(s) are still referenced by exam slots, exam results, or admin assignments and were not removed. The curriculum version was kept.";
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
        [RequirePermission("curriculumversions.delete")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAjax(int id)
    {
        try
        {
            var (deleted, skipped) = await _curriculumVersionService.DeleteCurriculumVersionAsync(id);
            return Json(deleted
                ? new { success = true, message = "Curriculum version deleted successfully!" }
                : new { success = false, message = $"{skipped} subject offering(s) are still referenced by exam slots, exam results, or admin assignments and were not removed. The curriculum version was kept." });
        }
        catch (Exception ex) { return Json(new { success = false, message = ex.Message }); }
    }

}
