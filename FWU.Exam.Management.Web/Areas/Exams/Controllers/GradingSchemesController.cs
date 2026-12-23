using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data.Models;
using Microsoft.AspNetCore.Authorization;
using FWU.Exam.Management.Web.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Web.Areas.Exams.Controllers;

[Area("Exams")]
[RequirePermission("gradingschemes.view")]
public class GradingSchemesController(
    IGradingSchemeService gradingSchemeService) : Controller
{
    public async Task<IActionResult> Index(int page = 1, string? search = null, string sort = "Id", string sortDir = "asc", int pageSize = 10)
    {
        var (items, totalCount) = await gradingSchemeService.GetGradingSchemesAsync(page, pageSize, search, sort, sortDir);

        ViewBag.TotalCount = totalCount;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
        ViewBag.PageSize = pageSize;
        ViewBag.Search = search;
        ViewBag.Sort = sort;
        ViewBag.SortDir = sortDir;

        return View(items);
    }

    [RequirePermission("gradingschemes.create")]
    public async Task<IActionResult> Create()
    {
        var selectLists = await gradingSchemeService.GetSelectListDataAsync();
        PopulateDropdowns(selectLists);
        var model = new GradingScheme { IsActive = true };
        model.GradeDefinitions = GetDefaultGradeDefinitions();
        return View(model);
    }

    [HttpPost]
    [RequirePermission("gradingschemes.create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(GradingScheme gradingScheme, string? programIds, string? academicYearIds, string? gradeLetters, string? minPercentages, string? maxPercentages, string? gradePoints, string? remarks, string? isPasses, string? displayOrders,
        string? divisionIds = null, string? divisionNames = null, string? divisionNamesNepali = null, string? divisionMinCgpas = null, string? divisionMaxCgpas = null)
    {
        if (ModelState.IsValid)
        {
            gradingScheme.GradeDefinitions = ParseGradeDefinitions(
                gradeLetters, minPercentages, maxPercentages,
                gradePoints, remarks, isPasses, displayOrders);
            gradingScheme.DivisionRules = ParseDivisionRules(
                divisionIds, divisionNames, divisionNamesNepali, divisionMinCgpas, divisionMaxCgpas);

            var bandProblem = DescribeBandProblem(gradingScheme.GradeDefinitions)
                ?? DescribeDivisionProblem(gradingScheme.DivisionRules);
            if (bandProblem == null)
            {
                var parsedPrograms = ParseProgramAssignments(programIds, academicYearIds);

                await gradingSchemeService.CreateGradingSchemeAsync(gradingScheme, parsedPrograms.Keys.ToList(), parsedPrograms);
                TempData["SuccessMessage"] = "Grading scheme created successfully!";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(string.Empty, bandProblem);
        }
        var selectLists = await gradingSchemeService.GetSelectListDataAsync();
        PopulateDropdowns(selectLists, gradingScheme);
        gradingScheme.GradeDefinitions ??= GetDefaultGradeDefinitions();
        return View(gradingScheme);
    }

    [RequirePermission("gradingschemes.edit")]
    public async Task<IActionResult> Edit(int? id)
    {
        if (id == null) return NotFound();

        var gradingScheme = await gradingSchemeService.GetGradingSchemeByIdAsync(id.Value);
        if (gradingScheme == null) return NotFound();

        var selectLists = await gradingSchemeService.GetSelectListDataAsync();
        PopulateDropdowns(selectLists, gradingScheme);
        return View(gradingScheme);
    }

    [HttpPost]
    [RequirePermission("gradingschemes.edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, GradingScheme gradingScheme, string? programIds, string? academicYearIds, string? gradeLetters, string? minPercentages, string? maxPercentages, string? gradePoints, string? remarks, string? isPasses, string? displayOrders,
        string? divisionIds = null, string? divisionNames = null, string? divisionNamesNepali = null, string? divisionMinCgpas = null, string? divisionMaxCgpas = null)
    {
        if (id != gradingScheme.Id) return NotFound();

        if (ModelState.IsValid)
        {
            gradingScheme.GradeDefinitions = ParseGradeDefinitions(
                gradeLetters, minPercentages, maxPercentages,
                gradePoints, remarks, isPasses, displayOrders, gradingScheme.Id);
            gradingScheme.DivisionRules = ParseDivisionRules(
                divisionIds, divisionNames, divisionNamesNepali, divisionMinCgpas, divisionMaxCgpas, gradingScheme.Id);

            var bandProblem = DescribeBandProblem(gradingScheme.GradeDefinitions)
                ?? DescribeDivisionProblem(gradingScheme.DivisionRules);
            if (bandProblem != null)
                ModelState.AddModelError(string.Empty, bandProblem);
        }

        if (ModelState.IsValid)
        {
            try
            {
                var parsedPrograms = ParseProgramAssignments(programIds, academicYearIds);

                await gradingSchemeService.UpdateGradingSchemeAsync(gradingScheme, parsedPrograms.Keys.ToList(), parsedPrograms);
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!await gradingSchemeService.GradingSchemeExistsAsync(gradingScheme.Id))
                    return NotFound();
                throw;
            }
            TempData["SuccessMessage"] = "Grading scheme updated successfully!";
            return RedirectToAction(nameof(Index));
        }
        var selectLists = await gradingSchemeService.GetSelectListDataAsync();
        PopulateDropdowns(selectLists, gradingScheme);
        return View(gradingScheme);
    }

    [RequirePermission("gradingschemes.delete")]
    public async Task<IActionResult> Delete(int? id)
    {
        if (id == null) return NotFound();

        var gradingScheme = await gradingSchemeService.GetGradingSchemeByIdAsync(id.Value);
        if (gradingScheme == null) return NotFound();

        return View(gradingScheme);
    }

    [HttpPost, ActionName("Delete")]
    [RequirePermission("gradingschemes.delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        try
        {
            await gradingSchemeService.DeleteGradingSchemeAsync(id);
            TempData["SuccessMessage"] = "Grading scheme deleted successfully!";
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

    public async Task<IActionResult> Details(int? id)
    {
        if (id == null) return NotFound();

        var gradingScheme = await gradingSchemeService.GetGradingSchemeByIdAsync(id.Value);
        if (gradingScheme == null) return NotFound();

        return View(gradingScheme);
    }

    public async Task<IActionResult> ExportToCsv(string? search = null)
    {
        var items = await gradingSchemeService.GetFilteredItemsAsync(search);

        var sb = new StringBuilder();
        sb.AppendLine("ID,Name,Programs,Description,IsActive");

        foreach (var item in items)
        {
            var programs = string.Join("; ", item.ProgramAssignments?.Select(gsp => gsp.Program?.ProgramName ?? "") ?? []);
            sb.AppendLine($"{item.Id},{item.Name.EscapeCsv()},{programs.EscapeCsv()},{(item.Description ?? "").EscapeCsv()},{(item.IsActive ? "Yes" : "No")}");
        }

        var csvBytes = Encoding.UTF8.GetBytes(sb.ToString());
        return File(csvBytes, "text/csv", "GradingSchemes.csv");
    }

    public async Task<IActionResult> ExportToPdf(string? search = null)
    {
        var items = await gradingSchemeService.GetFilteredItemsAsync(search);
        return View("PrintPdf", items);
    }

    [HttpGet]
    public async Task<IActionResult> ExportToExcel(string? search = null)
    {
        var items = await gradingSchemeService.GetFilteredItemsAsync(search);

        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("GradingSchemes");

        var headers = new[] { "ID", "Name", "Programs", "Description", "IsActive" };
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
            var programs = string.Join("; ", item.ProgramAssignments?.Select(gsp => gsp.Program?.ProgramName ?? "") ?? []);
            worksheet.Cell(row, 1).Value = item.Id;
            worksheet.Cell(row, 2).Value = item.Name ?? "";
            worksheet.Cell(row, 3).Value = programs;
            worksheet.Cell(row, 4).Value = item.Description ?? "";
            worksheet.Cell(row, 5).Value = item.IsActive ? "Yes" : "No";
            row++;
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var content = stream.ToArray();
        return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "GradingSchemes.xlsx");
    }

    [RequirePermission("gradingschemes.delete")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAjax(int id)
    {
        try
        {
            await gradingSchemeService.DeleteGradingSchemeAsync(id);
            return Json(new { success = true, message = "Grading scheme deleted successfully!" });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = ex.Message });
        }
    }

    private void PopulateDropdowns(GradingSchemeSelectListsDto selectLists, GradingScheme? gradingScheme = null)
    {
        ViewData["Programs"] = new SelectList(selectLists.Programs, "Id", "Name");
        ViewData["AcademicYears"] = new SelectList(selectLists.AcademicYears, "Id", "Name");
        ViewData["SelectedProgramIds"] = gradingScheme?.ProgramAssignments?.Select(gsp => gsp.ProgramId).ToList() ?? [];
        ViewData["ProgramAcademicYears"] = gradingScheme?.ProgramAssignments?
            .Where(gsp => gsp.AcademicYearId.HasValue)
            .ToDictionary(gsp => gsp.ProgramId, gsp => gsp.AcademicYearId) ?? new Dictionary<int, int?>();
    }

    private static Dictionary<int, int?> ParseProgramAssignments(string? programIds, string? academicYearIds)
    {
        var result = new Dictionary<int, int?>();
        if (string.IsNullOrEmpty(programIds)) return result;

        var ids = programIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var ayIds = (academicYearIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        for (int i = 0; i < ids.Length; i++)
        {
            if (int.TryParse(ids[i], out var programId))
            {
                int? ayId = null;
                if (i < ayIds.Length && int.TryParse(ayIds[i], out var parsedAy))
                    ayId = parsedAy;
                result[programId] = ayId;
            }
        }

        return result;
    }

    /// <summary>
    /// A grade is the highest band whose minimum a percentage reaches. That only works
    /// when every band has its own minimum and one band starts at 0.
    /// </summary>
    private static string? DescribeBandProblem(ICollection<GradeDefinition>? definitions)
    {
        if (definitions == null || definitions.Count == 0)
            return null;

        var repeated = definitions
            .GroupBy(d => d.MinPercentage)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key:0.##}% ({string.Join(", ", g.Select(d => d.GradeLetter))})")
            .ToList();
        if (repeated.Count > 0)
            return $"Each grade needs its own minimum percentage. These are used more than once: {string.Join("; ", repeated)}.";

        if (definitions.Any(d => d.MinPercentage < 0 || d.MinPercentage > 100))
            return "Minimum percentages must be between 0 and 100.";

        if (definitions.All(d => d.MinPercentage > 0))
            return "One grade must start at 0%, otherwise the lowest marks would have no grade.";

        return null;
    }

    /// <summary>
    /// The division bands (FWUEMIS Division table) must each have a name, lie within the
    /// 0 to 4 CGPA scale, run from a minimum to a higher or equal maximum, and not overlap.
    /// </summary>
    private static string? DescribeDivisionProblem(ICollection<DivisionRule>? rules)
    {
        if (rules == null || rules.Count == 0)
            return null;

        if (rules.Any(r => string.IsNullOrWhiteSpace(r.Name)))
            return "Every division band needs a name (for example Distinction, First, Second, Pass).";

        if (rules.Any(r => r.MinCgpa < 0 || r.MinCgpa > 4 || r.MaxCgpa < 0 || r.MaxCgpa > 4))
            return "Division CGPA values must be between 0 and 4.";

        var wrongWay = rules.FirstOrDefault(r => r.MinCgpa > r.MaxCgpa);
        if (wrongWay != null)
            return $"Division '{wrongWay.Name}' has a minimum CGPA ({wrongWay.MinCgpa:0.00}) above its maximum ({wrongWay.MaxCgpa:0.00}).";

        var ordered = rules.OrderBy(r => r.MinCgpa).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].MinCgpa <= ordered[i - 1].MaxCgpa)
                return $"Division bands must not overlap: '{ordered[i - 1].Name}' ({ordered[i - 1].MinCgpa:0.00} to {ordered[i - 1].MaxCgpa:0.00}) and '{ordered[i].Name}' ({ordered[i].MinCgpa:0.00} to {ordered[i].MaxCgpa:0.00}).";
        }

        return null;
    }

    /// <summary>
    /// Reads the division bands the form posts as comma-separated lists, one entry per row
    /// in the order shown. Blank ids are new rows; an id keeps its row so the service can
    /// update it in place. The display order is the row's position.
    /// </summary>
    private static List<DivisionRule> ParseDivisionRules(string? divisionIds, string? divisionNames, string? divisionNamesNepali, string? divisionMinCgpas, string? divisionMaxCgpas, int gradingSchemeId = 0)
    {
        var rules = new List<DivisionRule>();
        if (string.IsNullOrEmpty(divisionNames)) return rules;

        // Every list keeps its empty entries so each value stays on its own row.
        var ids = (divisionIds ?? "").Split(',', StringSplitOptions.TrimEntries);
        var names = divisionNames.Split(',', StringSplitOptions.TrimEntries);
        var nepali = (divisionNamesNepali ?? "").Split(',', StringSplitOptions.TrimEntries);
        var mins = (divisionMinCgpas ?? "").Split(',', StringSplitOptions.TrimEntries);
        var maxs = (divisionMaxCgpas ?? "").Split(',', StringSplitOptions.TrimEntries);

        for (int i = 0; i < names.Length; i++)
        {
            // A row with nothing in it (an added row left blank) is not a band.
            var hasAnything = names[i].Length > 0
                || (i < nepali.Length && nepali[i].Length > 0)
                || (i < mins.Length && mins[i].Length > 0)
                || (i < maxs.Length && maxs[i].Length > 0);
            if (!hasAnything) continue;

            var rule = new DivisionRule
            {
                GradingSchemeId = gradingSchemeId,
                Name = names[i],
                NameNepali = i < nepali.Length && nepali[i].Length > 0 ? nepali[i] : null,
                DisplayOrder = rules.Count + 1
            };

            if (i < ids.Length && int.TryParse(ids[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var idVal) && idVal > 0)
                rule.Id = idVal;
            if (i < mins.Length && decimal.TryParse(mins[i], NumberStyles.Number, CultureInfo.InvariantCulture, out var minVal)) rule.MinCgpa = minVal;
            if (i < maxs.Length && decimal.TryParse(maxs[i], NumberStyles.Number, CultureInfo.InvariantCulture, out var maxVal)) rule.MaxCgpa = maxVal;

            rules.Add(rule);
        }

        return rules;
    }

    private static List<GradeDefinition> GetDefaultGradeDefinitions()
    {
        return
        [
            new() { GradeLetter = "A", MinPercentage = 90, MaxPercentage = 100, GradePoint = 4.0m, IsPass = true, DisplayOrder = 1 },
            new() { GradeLetter = "B+", MinPercentage = 80, MaxPercentage = 89.99m, GradePoint = 3.6m, IsPass = true, DisplayOrder = 2 },
            new() { GradeLetter = "B", MinPercentage = 70, MaxPercentage = 79.99m, GradePoint = 3.2m, IsPass = true, DisplayOrder = 3 },
            new() { GradeLetter = "C+", MinPercentage = 60, MaxPercentage = 69.99m, GradePoint = 2.8m, IsPass = true, DisplayOrder = 4 },
            new() { GradeLetter = "C", MinPercentage = 50, MaxPercentage = 59.99m, GradePoint = 2.4m, IsPass = true, DisplayOrder = 5 },
            new() { GradeLetter = "D", MinPercentage = 40, MaxPercentage = 49.99m, GradePoint = 2.0m, IsPass = true, DisplayOrder = 6 },
            new() { GradeLetter = "E", MinPercentage = 30, MaxPercentage = 39.99m, GradePoint = 1.6m, IsPass = false, DisplayOrder = 7 },
            new() { GradeLetter = "F", MinPercentage = 0, MaxPercentage = 29.99m, GradePoint = 0.0m, IsPass = false, DisplayOrder = 8 }
        ];
    }

    private static List<GradeDefinition> ParseGradeDefinitions(string? gradeLetters, string? minPercentages, string? maxPercentages, string? gradePoints, string? remarks, string? isPasses, string? displayOrders, int gradingSchemeId = 0)
    {
        var definitions = new List<GradeDefinition>();
        if (string.IsNullOrEmpty(gradeLetters)) return definitions;

        var letters = gradeLetters.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var mins = (minPercentages ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var maxs = (maxPercentages ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var points = (gradePoints ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // Remarks may be blank: keep the empty entries so each stays on its own row.
        var remarkList = (remarks ?? "").Split(',', StringSplitOptions.TrimEntries);
        var passList = (isPasses ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var orderList = (displayOrders ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        for (int i = 0; i < letters.Length; i++)
        {
            var gd = new GradeDefinition
            {
                GradingSchemeId = gradingSchemeId,
                GradeLetter = letters[i],
                DisplayOrder = i + 1
            };

            if (i < mins.Length && decimal.TryParse(mins[i], out var minVal)) gd.MinPercentage = minVal;
            if (i < maxs.Length && decimal.TryParse(maxs[i], out var maxVal)) gd.MaxPercentage = maxVal;
            if (i < points.Length && decimal.TryParse(points[i], out var ptVal)) gd.GradePoint = ptVal;
            if (i < remarkList.Length && remarkList[i].Length > 0) gd.Remark = remarkList[i];
            if (i < passList.Length) gd.IsPass = passList[i] == "true";
            if (i < orderList.Length && int.TryParse(orderList[i], out var ordVal)) gd.DisplayOrder = ordVal;

            definitions.Add(gd);
        }

        return definitions;
    }
}
