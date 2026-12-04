 using System.Text;
 using ClosedXML.Excel;
 using FWU.Exam.Management.Application.DTOs;
 using FWU.Exam.Management.Application.Helpers;
 using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data;
using FWU.Exam.Management.Infrastructure.Data.Models;
using Microsoft.AspNetCore.Authorization;
using FWU.Exam.Management.Web.Authorization;
using FWU.Exam.Management.Web.Helpers;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Web.Areas.Exams.Controllers;

[Area("Exams")]
[RequirePermission("examregistration.view")]
public class ExamRegistrationsController(
    IExamRegistrationService examRegistrationService,
    AppDbContext context,
    IUserContext userContext,
    IAuthorizationService authorizationService) : Controller
{
    // Status and SGPA decide who sits an exam and what a result says, so only the exam
    // office (examregistration.approve) may set them from the create/edit forms.
    private async Task<bool> CanSetStatusAsync() => await HasPermissionAsync("examregistration.approve");

    // The same check [RequirePermission] makes, so a button shows exactly when its action is allowed.
    private async Task<bool> HasPermissionAsync(string permission) =>
        (await authorizationService.AuthorizeAsync(
            User, $"{RequirePermissionAttribute.PolicyPrefix}{permission}")).Succeeded;

    public async Task<IActionResult> Index(int page = 1, string? search = null, string sort = "Id", string sortDir = "asc", int pageSize = 10, int? examScheduleId = null, int? collegeId = null)
    {
        var (items, totalCount) = await examRegistrationService.GetExamRegistrationsAsync(page, pageSize, search, sort, sortDir, examScheduleId, collegeId);

        ViewBag.TotalCount = totalCount;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
        ViewBag.PageSize = pageSize;
        ViewBag.Search = search;
        ViewBag.Sort = sort;
        ViewBag.SortDir = sortDir;
        ViewBag.ExamScheduleId = examScheduleId;
        ViewBag.CollegeId = collegeId;

        ViewData["ExamSchedulesFilter"] = new SelectList(context.ExamSchedules.AsNoTracking().ApplyScope(userContext).Select(es => new { es.Id, es.ExamScheduleName }), "Id", "ExamScheduleName", examScheduleId);
        ViewData["CollegesFilter"] = new SelectList(await examRegistrationService.GetFilterCollegesAsync(), "Id", "Name", collegeId);

        return View(items);
    }

    [RequirePermission("examregistration.create")]
    public async Task<IActionResult> Create()
    {
        var selectLists = await examRegistrationService.GetSelectListDataAsync();
        PopulateDropdowns(selectLists);
        ViewBag.CanSetStatus = await CanSetStatusAsync();
        return View();
    }

    [HttpPost]
    [RequirePermission("examregistration.create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([Bind("ExamScheduleId,CollegeId,AcademicYearId,ExamCenterId,ProgramsId,ExamRollNumber,FeeEnclosed,AttendancePercentage,RegistrationDate,Status,Remarks,IsActive")] ExamRegistration examRegistration)
    {
        var canSetStatus = await CanSetStatusAsync();
        if (ModelState.IsValid)
        {
            if (await examRegistrationService.CreateExamRegistrationAsync(examRegistration, canSetStatus))
            {
                TempData["SuccessMessage"] = "Exam registration created successfully!";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError(nameof(ExamRegistration.CollegeId), "You can only create registrations for a college you manage.");
        }
        var selectLists = await examRegistrationService.GetSelectListDataAsync(examRegistration);
        PopulateDropdowns(selectLists, examRegistration);
        ViewBag.CanSetStatus = canSetStatus;
        return View(examRegistration);
    }

    [RequirePermission("examregistration.edit")]
    public async Task<IActionResult> Edit(int? id)
    {
        if (id == null) return NotFound();

        var examRegistration = await examRegistrationService.GetExamRegistrationByIdAsync(id.Value);
        if (examRegistration == null) return NotFound();

        var selectLists = await examRegistrationService.GetSelectListDataAsync(examRegistration);
        PopulateDropdowns(selectLists, examRegistration);
        ViewBag.CanSetStatus = await CanSetStatusAsync();
        return View(examRegistration);
    }

    [HttpPost]
    [RequirePermission("examregistration.edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, [Bind("Id,ExamScheduleId,CollegeId,AcademicYearId,ExamCenterId,ProgramsId,ExamRollNumber,FeeEnclosed,AttendancePercentage,RegistrationDate,Status,Remarks,IsActive,Sgpa")] ExamRegistration examRegistration)
    {
        if (id != examRegistration.Id) return NotFound();

        var canSetStatus = await CanSetStatusAsync();
        if (ModelState.IsValid)
        {
            try
            {
                if (!await examRegistrationService.UpdateExamRegistrationAsync(examRegistration, canSetStatus))
                    return NotFound();
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!await examRegistrationService.ExamRegistrationExistsAsync(examRegistration.Id))
                    return NotFound();
                throw;
            }
            TempData["SuccessMessage"] = "Exam registration updated successfully!";
            return RedirectToAction(nameof(Index));
        }
        var selectLists = await examRegistrationService.GetSelectListDataAsync(examRegistration);
        PopulateDropdowns(selectLists, examRegistration);
        ViewBag.CanSetStatus = canSetStatus;
        return View(examRegistration);
    }

    [RequirePermission("examregistration.delete")]
    public async Task<IActionResult> Delete(int? id)
    {
        if (id == null) return NotFound();

        var examRegistration = await examRegistrationService.GetExamRegistrationByIdAsync(id.Value);
        if (examRegistration == null) return NotFound();

        return View(examRegistration);
    }

    [HttpPost, ActionName("Delete")]
    [RequirePermission("examregistration.delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        try
        {
            await examRegistrationService.DeleteExamRegistrationAsync(id);
            TempData["SuccessMessage"] = "Exam registration deleted successfully!";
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

    [RequirePermission("examregistration.verify")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Verify(int id, int? academicYearId, int? levelId, int? examScheduleId, string? search, int page = 1)
    {
        var approved = await examRegistrationService.VerifyExamRegistrationAsync(id);
        var message = approved
            ? "Student exam form approved."
            : "This exam form could not be approved. It may already be processed or is not one of your college's forms.";

        // The Student Exam Forms page approves from its review drawer and stays put.
        if (Request.Headers.XRequestedWith == "XMLHttpRequest")
            return Json(new { success = approved, message });

        TempData[approved ? "SuccessMessage" : "ErrorMessage"] = message;
        return RedirectToAction(nameof(StudentForms), new { academicYearId, levelId, examScheduleId, search, page });
    }

    [RequirePermission("examregistration.verify")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(int id, string? reason)
    {
        var (success, message) = await examRegistrationService.RejectExamRegistrationAsync(id, reason);
        return Json(new { success, message });
    }

    private static readonly int[] StudentFormsPageSizes = [25, 50, 100];

    [RequirePermission("examregistration.view")]
    public async Task<IActionResult> StudentForms(int? academicYearId, int? levelId, int? examScheduleId, string? search, RegistrationStatus? status, int page = 1, int pageSize = 25)
    {
        if (!StudentFormsPageSizes.Contains(pageSize)) pageSize = StudentFormsPageSizes[0];
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();

        var model = new StudentFormsPageViewModel
        {
            AcademicYearId = academicYearId,
            LevelId = levelId,
            ExamScheduleId = examScheduleId,
            Search = search,
            Status = status,
            Page = Math.Max(1, page),
            PageSize = pageSize,
            CanVerify = await HasPermissionAsync("examregistration.verify"),
            CanGenerateAdmitCards = await HasPermissionAsync("admitcards.generate"),
            ShowCollege = !(userContext.IsCollegeAdmin && userContext.CollegeId.HasValue)
        };

        // Nothing chosen yet: show where forms are waiting instead of every form at once.
        var hasCriteria = academicYearId.HasValue || levelId.HasValue || examScheduleId.HasValue || search != null;
        if (hasCriteria)
        {
            model.Result = await examRegistrationService.GetStudentExamFormsAsync(
                academicYearId, levelId, examScheduleId, search, model.Page, pageSize, status);
            model.Page = model.Result.Page;
        }
        else
        {
            model.WaitingForApproval = await examRegistrationService.GetPendingFormsByScheduleAsync();
        }

        model.AcademicYearOptions = await examRegistrationService.GetFilterAcademicYearsAsync();
        if (academicYearId.HasValue)
            model.LevelOptions = await examRegistrationService.GetFilterLevelsAsync(academicYearId.Value);
        if (academicYearId.HasValue && levelId.HasValue)
            model.ExamScheduleOptions = await examRegistrationService.GetFilterExamSchedulesAsync(academicYearId.Value, levelId.Value);

        return View(model);
    }

    [HttpGet]
    [RequirePermission("examregistration.view")]
    public async Task<IActionResult> StudentFormReview(int id)
    {
        var form = await examRegistrationService.GetStudentExamFormDetailAsync(id);
        if (form == null) return NotFound();

        ViewBag.CanVerify = await HasPermissionAsync("examregistration.verify");
        ViewBag.CanEditSubjects = await HasPermissionAsync("examregistration.edit");
        return PartialView("_StudentFormReview", form);
    }

    [HttpGet]
    [RequirePermission("examregistration.edit")]
    public async Task<IActionResult> StudentFormEditableSubjects(int id)
    {
        var model = await examRegistrationService.GetEditableSubjectsAsync(id);
        if (model == null) return NotFound();

        return PartialView("_StudentFormSubjectsEdit", model);
    }

    [HttpPost]
    [RequirePermission("examregistration.edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateStudentFormSubjects(
        int id,
        List<int> subjectOfferingIds,
        List<int>? legTheory,
        List<int>? legPractical)
    {
        Dictionary<int, ReExamLegs>? subjectLegs = null;
        if ((legTheory?.Count ?? 0) > 0 || (legPractical?.Count ?? 0) > 0)
        {
            subjectLegs = [];
            foreach (var offeringId in legTheory ?? [])
            {
                subjectLegs[offeringId] = ReExamLegs.Theory;
            }
            foreach (var offeringId in legPractical ?? [])
            {
                subjectLegs[offeringId] = subjectLegs.TryGetValue(offeringId, out var legs)
                    ? legs | ReExamLegs.Practical
                    : ReExamLegs.Practical;
            }
        }

        var (success, message) = await examRegistrationService.UpdateRegistrationSubjectsAsync(id, subjectOfferingIds, subjectLegs);
        return Json(new { success, message });
    }

    [HttpGet]
    [RequirePermission("examregistration.view")]
    public async Task<IActionResult> GetFilterAcademicYears()
    {
        return Json(await examRegistrationService.GetFilterAcademicYearsAsync());
    }

    [HttpGet]
    [RequirePermission("examregistration.view")]
    public async Task<IActionResult> GetFilterLevels(int academicYearId)
    {
        return Json(await examRegistrationService.GetFilterLevelsAsync(academicYearId));
    }

    [HttpGet]
    [RequirePermission("examregistration.view")]
    public async Task<IActionResult> GetFilterExamSchedules(int academicYearId, int levelId)
    {
        return Json(await examRegistrationService.GetFilterExamSchedulesAsync(academicYearId, levelId));
    }

    public async Task<IActionResult> Details(int? id)
    {
        if (id == null) return NotFound();

        var examRegistration = await examRegistrationService.GetExamRegistrationByIdAsync(id.Value);
        if (examRegistration == null) return NotFound();

        return View(examRegistration);
    }

    public async Task<IActionResult> ExportToCsv(string? search = null, int? collegeId = null)
    {
        var items = await examRegistrationService.GetFilteredItemsAsync(search, collegeId);

        var sb = new StringBuilder();
        sb.AppendLine("ID,Student Name,Registration Number,Exam Schedule,College,Status,Registration Date,Fee");

        foreach (var item in items)
        {
            sb.AppendLine($"{item.Id},{(item.ApplicationVoucher?.StudentName ?? "").EscapeCsv()},{(item.ApplicationVoucher?.StudentRegistration?.RegistrationNumber ?? "").EscapeCsv()},{(item.ExamSchedule?.ExamScheduleName ?? "").EscapeCsv()},{(item.College?.Name ?? "").EscapeCsv()},{RegistrationStatusOptions.Label(item.Status).EscapeCsv()},{item.RegistrationDate?.ToString("yyyy-MM-dd")},{item.FeeEnclosed}");
        }

        var csvBytes = Encoding.UTF8.GetBytes(sb.ToString());
        return File(csvBytes, "text/csv", "ExamRegistrations.csv");
    }

    public async Task<IActionResult> ExportToPdf(string? search = null, int? collegeId = null)
    {
        var items = await examRegistrationService.GetFilteredItemsAsync(search, collegeId);
        return View("PrintPdf", items);
    }

    [HttpGet]
    public async Task<IActionResult> ExportToExcel(string? search = null, int? collegeId = null)
    {
        var items = await examRegistrationService.GetFilteredItemsAsync(search, collegeId);

        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("ExamRegistrations");

        var headers = new[] { "ID", "Student Name", "Registration Number", "Exam Schedule", "College", "Status", "Registration Date", "Fee" };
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
            worksheet.Cell(row, 2).Value = item.ApplicationVoucher?.StudentName ?? "";
            worksheet.Cell(row, 3).Value = item.ApplicationVoucher?.StudentRegistration?.RegistrationNumber ?? "";
            worksheet.Cell(row, 4).Value = item.ExamSchedule?.ExamScheduleName ?? "";
            worksheet.Cell(row, 5).Value = item.College?.Name ?? "";
            worksheet.Cell(row, 6).Value = RegistrationStatusOptions.Label(item.Status);
            worksheet.Cell(row, 7).Value = item.RegistrationDate?.ToString("yyyy-MM-dd") ?? "";
            worksheet.Cell(row, 8).Value = item.FeeEnclosed;
            row++;
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var content = stream.ToArray();
        return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "ExamRegistrations.xlsx");
    }

    [RequirePermission("examregistration.delete")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAjax(int id)
    {
        try
        {
            await examRegistrationService.DeleteExamRegistrationAsync(id);
            return Json(new { success = true, message = "Exam registration deleted successfully!" });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = ex.Message });
        }
    }

    private void PopulateDropdowns(ExamRegistrationSelectListsDto selectLists, ExamRegistration? examRegistration = null)
    {
        ViewData["ExamScheduleId"] = new SelectList(selectLists.ExamSchedules, "Id", "Name", examRegistration?.ExamScheduleId);
        ViewData["CollegeId"] = new SelectList(selectLists.Colleges, "Id", "Name", examRegistration?.CollegeId);
        ViewData["AcademicYearId"] = new SelectList(selectLists.AcademicYears, "Id", "Name", examRegistration?.AcademicYearId);
        ViewData["ProgramsId"] = new SelectList(selectLists.Programs, "Id", "Name", examRegistration?.ProgramsId);
        ViewData["ExamCenterId"] = new SelectList(selectLists.ExamCenters, "Id", "Name", examRegistration?.ExamCenterId);
    }

}
