using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Helpers;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data;
using FWU.Exam.Management.Infrastructure.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authorization;
using System.Text;

namespace FWU.Exam.Management.Web.Areas.Students.Controllers;

[Area("Students")]
[Authorize(Roles = Role.BackOfficeRoles)]
public class SemesterEnrollmentsController(ISemesterEnrollmentService enrollmentService, UserManager<AppUser> userManager, IUserContext userContext, AppDbContext context) : Controller
{
    private static SelectList SemesterInstanceSelectList(IEnumerable<SemesterInstance> instances, string? programShortName, int? selectedId = null)
    {
        return new SelectList(
            instances.Select(si => new SelectListItem
            {
                Value = si.Id.ToString(),
                Text = SemesterDisplayHelper.FormatForProgram(si.Semester, programShortName, si.AcademicYear?.AcademicYearName)
            }),
            "Value", "Text", selectedId?.ToString());
    }
    private async Task<List<int>> GetUserCollegeIdsAsync()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return [];

        if (User.IsInRole(Role.SuperAdmin))
            return [];

        if (User.IsInRole(Role.FacultyAdmin) && user.FacultyId != null)
        {
            return await context.CollegePrograms
                .Where(cp => cp.Program != null && cp.Program.FacultyId == user.FacultyId)
                .Select(cp => cp.CollegeId)
                .Distinct()
                .ToListAsync();
        }

        if (User.IsInRole(Role.CollegeAdmin) && user.CollegeId != null)
            return [user.CollegeId.Value];

        return [];
    }

    public async Task<IActionResult> Index(int page = 1, string search = "", string sort = "EnrolledDate", string sortDir = "desc", int pageSize = 10, int? admissionId = null, int? collegeId = null, int? programId = null, int? semesterId = null, int? academicYearId = null, int? enrollmentStatus = null)
    {
        // enrollmentStatus is omitted by default => Active only. Transfer closes prior
        // enrollments instead of deleting them, so the list would otherwise double up.
        // Pass 0 for "All" or a specific StudentEnrollmentStatus value to widen it.
        var (items, totalCount) = await enrollmentService.GetEnrollmentsAsync(page, pageSize, search, sort, sortDir, admissionId, collegeId, programId, semesterId, academicYearId, enrollmentStatus);

        ViewBag.TotalCount = totalCount;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
        ViewBag.PageSize = pageSize;
        ViewBag.Search = search;
        ViewBag.Sort = sort;
        ViewBag.SortDir = sortDir;
        ViewBag.AdmissionId = admissionId;
        ViewBag.CollegeId = collegeId;
        ViewBag.ProgramId = programId;
        ViewBag.SemesterId = semesterId;
        ViewBag.AcademicYearId = academicYearId;
        ViewBag.EnrollmentStatus = enrollmentStatus;

        await PopulateFilterDropdownsAsync(collegeId, programId, semesterId, academicYearId);

        return View(items);
    }

    [HttpGet]
    public async Task<IActionResult> GetProgramOptions(int? collegeId)
    {
        var programQuery = context.Programs.AsNoTracking().AsQueryable();

        if (userContext.IsFacultyAdmin && userContext.FacultyId.HasValue)
            programQuery = programQuery.Where(p => p.FacultyId == userContext.FacultyId.Value);
        else if (userContext.IsCollegeAdmin && userContext.CollegeId.HasValue)
            programQuery = programQuery.Where(p => context.CollegePrograms.Any(cp => cp.ProgramId == p.Id && cp.CollegeId == userContext.CollegeId.Value));
        else if (collegeId.HasValue)
            programQuery = programQuery.Where(p => context.CollegePrograms.Any(cp => cp.ProgramId == p.Id && cp.CollegeId == collegeId.Value));

        var items = await programQuery
            .OrderBy(p => p.ProgramName)
            .Select(p => new { id = p.Id, name = p.ProgramName })
            .ToListAsync();
        return Json(items);
    }

    [HttpGet]
    public async Task<IActionResult> GetSemesterOptions(int? academicYearId, int? programId)
    {
        if (!academicYearId.HasValue || !programId.HasValue)
            return Json(Array.Empty<object>());

        var items = await context.SemesterInstances
            .AsNoTracking()
            .Include(si => si.Semester)
            .Include(si => si.AcademicYear)
            .Where(si => si.AcademicYearId == academicYearId.Value
                      && si.ProgramId == programId.Value)
            .OrderBy(si => si.Semester!.Number)
            .Select(si => new { id = si.Id, name = SemesterDisplayHelper.Format(si.Semester, si.AcademicYear!.AcademicYearName) })
            .ToListAsync();
        return Json(items);
    }

    public async Task<IActionResult> Details(int? id)
    {
        if (id == null) return NotFound();
        var enrollment = await enrollmentService.GetEnrollmentByIdAsync(id.Value);
        if (enrollment == null) return NotFound();
        return View(enrollment);
    }

    public async Task<IActionResult> BatchCreate(string search = "", int page = 1, int pageSize = 25, int? academicYearId = null, int? collegeId = null, int? programId = null, int? semesterId = null)
    {
        ViewBag.Search = search;
        ViewBag.AcademicYearId = academicYearId;
        ViewBag.CollegeId = collegeId;
        ViewBag.ProgramId = programId;
        ViewBag.SemesterId = semesterId;

        await PopulateFilterDropdownsAsync(collegeId, programId, semesterId, academicYearId);

        var allSemestersQuery = context.SemesterInstances.AsNoTracking()
            .Include(si => si.Semester)
            .Include(si => si.AcademicYear)
            .AsQueryable();
        if (academicYearId.HasValue)
            allSemestersQuery = allSemestersQuery.Where(si => si.AcademicYearId == academicYearId.Value);
        if (programId.HasValue)
            allSemestersQuery = allSemestersQuery.Where(si => si.ProgramId == programId.Value);
        var allSemesters = await allSemestersQuery.OrderBy(si => si.Semester!.Number).ToListAsync();

        ViewData["SemesterFilter"] = new SelectList(
            allSemesters.Select(si => new { si.Id, Name = SemesterDisplayHelper.Format(si.Semester, si.AcademicYear!.AcademicYearName) }), "Id", "Name", semesterId);
        ViewBag.EnrollSemesterList = new SelectList(
            allSemesters.Select(si => new { si.Id, Name = SemesterDisplayHelper.Format(si.Semester, si.AcademicYear!.AcademicYearName) }), "Id", "Name", semesterId);

        var hasFilters = !string.IsNullOrWhiteSpace(search) || academicYearId.HasValue || collegeId.HasValue || programId.HasValue || semesterId.HasValue;
        ViewBag.HasFilters = hasFilters;

        List<SemesterEnrollmentCandidateDto> candidates = [];
        var totalCount = 0;
        var totalPages = 1;
        if (hasFilters)
        {
            (candidates, totalCount) = await enrollmentService.GetEnrollmentCandidatesAsync(search, academicYearId, collegeId, programId, semesterId, page, pageSize);
            totalPages = pageSize > 0 ? Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize)) : 1;
            if (page > totalPages && totalPages > 0)
            {
                page = totalPages;
                (candidates, totalCount) = await enrollmentService.GetEnrollmentCandidatesAsync(search, academicYearId, collegeId, programId, semesterId, page, pageSize);
            }
        }
        ViewBag.TotalCount = totalCount;
        ViewBag.CurrentPage = page;
        ViewBag.PageSize = pageSize;
        ViewBag.TotalPages = totalPages;
        return View(candidates);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BatchCreate(List<int> admissionIds, int semesterId, EnrollmentType? enrollmentType = null, string enrollAction = "selected", string search = "", int? academicYearId = null, int? collegeId = null, int? programId = null)
    {
        if (semesterId <= 0)
        {
            TempData["ErrorMessage"] = "Please select a semester to enroll students.";
            return RedirectToAction(nameof(BatchCreate), new { search, academicYearId, collegeId, programId });
        }

        if (enrollAction == "all")
        {
            var (created, skipped) = await enrollmentService.BulkCreateAllEnrollmentsAsync(search, academicYearId, collegeId, programId, semesterId, enrollmentType);
            TempData["SuccessMessage"] = created > 0
                ? $"{created} matching student(s) enrolled in the selected semester." + (skipped > 0 ? $" {skipped} already enrolled and skipped." : "")
                : (skipped > 0 ? $"All {skipped} matching student(s) were already enrolled in this semester." : "No matching students found to enroll.");
            return RedirectToAction(nameof(BatchCreate), new { search, academicYearId, collegeId, programId, semesterId });
        }

        if (admissionIds == null || admissionIds.Count == 0)
        {
            TempData["ErrorMessage"] = "Please select at least one student to enroll.";
            return RedirectToAction(nameof(BatchCreate), new { search, academicYearId, collegeId, programId, semesterId });
        }

        var (createdSelected, skippedSelected) = await enrollmentService.BulkCreateEnrollmentsAsync(admissionIds, semesterId, enrollmentType);
        TempData["SuccessMessage"] = createdSelected > 0
            ? $"{createdSelected} student(s) enrolled in the selected semester." + (skippedSelected > 0 ? $" {skippedSelected} already enrolled and skipped." : "")
            : (skippedSelected > 0 ? $"All {skippedSelected} selected student(s) were already enrolled in this semester." : "No students were enrolled.");

        return RedirectToAction(nameof(BatchCreate), new { search, academicYearId, collegeId, programId, semesterId });
    }

    public async Task<IActionResult> Edit(int? id)
    {
        if (id == null) return NotFound();
        var enrollment = await enrollmentService.GetEnrollmentByIdAsync(id.Value);
        if (enrollment == null) return NotFound();

        var admission = await context.StudentAdmissions.AsNoTracking().FirstOrDefaultAsync(a => a.Id == enrollment.StudentAdmissionId);
        var semesterInstances = admission != null
            ? await enrollmentService.GetSemesterInstancesByProgramAsync(admission.ProgramsId, admission.AcademicYearId)
            : await context.SemesterInstances.AsNoTracking()
                .Include(si => si.Semester).Include(si => si.AcademicYear).ToListAsync();
        ViewBag.SemesterId = SemesterInstanceSelectList(semesterInstances, admission?.Program?.ShortName, enrollment.SemesterInstanceId);
        ViewBag.EnrollmentStatusList = new SelectList(Enum.GetValues<StudentEnrollmentStatus>(), enrollment.EnrollmentStatus);
        ViewBag.EnrollmentTypeList = new SelectList(Enum.GetValues<EnrollmentType>(), enrollment.EnrollmentType);
        ViewBag.PaymentStatusList = new SelectList(Enum.GetValues<PaymentStatus>(), enrollment.PaymentStatus);
        ViewBag.ResultStatusList = new SelectList(Enum.GetValues<ResultStatus>(), enrollment.ResultStatus);

        return View(enrollment);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, SemesterEnrollment enrollment)
    {
        if (id != enrollment.Id) return NotFound();

        if (ModelState.IsValid)
        {
            try
            {
                // Transfers close prior enrollments by setting Inactive + DropDate/DropReason.
                // Reopening one by flipping it back to Active would resurrect a semester the
                // student has already been transferred out of, undoing the transfer.
                if (enrollment.EnrollmentStatus == StudentEnrollmentStatus.Active
                    && !await enrollmentService.EnrollmentExistsAsync(enrollment.Id))
                {
                    return NotFound();
                }

                if (enrollment.EnrollmentStatus == StudentEnrollmentStatus.Active
                    && !await CanReactivateEnrollmentAsync(enrollment.Id))
                {
                    TempData["ErrorMessage"] = "This enrollment was closed by a student transfer and cannot be reactivated. Transfer the student instead.";
                    return RedirectToAction(nameof(Index), new { enrollmentStatus = 0 });
                }

                if (!await enrollmentService.UpdateEnrollmentAsync(enrollment))
                    return NotFound();
                TempData["SuccessMessage"] = "Semester enrollment updated successfully!";
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!await enrollmentService.EnrollmentExistsAsync(enrollment.Id))
                    return NotFound();
                throw;
            }
            return RedirectToAction(nameof(Index));
        }

        return View(enrollment);
    }

    /// <summary>
    /// False when the row was closed by a transfer, i.e. it carries a DropDate/DropReason and
    /// the student has since been enrolled elsewhere.
    /// </summary>
    private async Task<bool> CanReactivateEnrollmentAsync(int id)
    {
        var enrollment = await context.SemesterEnrollments
            .AsNoTracking()
            .FirstOrDefaultAsync(se => se.Id == id);

        if (enrollment == null) return false;
        if (enrollment.DropDate == null) return true;

        // A closed row is transfer history when the student now holds a different, active
        // enrollment. A plain dropped semester (no other active enrollment) may be reopened.
        var hasOtherActive = await context.SemesterEnrollments
            .AsNoTracking()
            .AnyAsync(se => se.StudentAdmissionId == enrollment.StudentAdmissionId
                        && se.Id != enrollment.Id
                        && se.EnrollmentStatus == StudentEnrollmentStatus.Active);

        return !hasOtherActive;
    }

    public async Task<IActionResult> Delete(int? id)
    {
        if (id == null) return NotFound();
        var enrollment = await enrollmentService.GetEnrollmentByIdAsync(id.Value);
        if (enrollment == null) return NotFound();
        return View(enrollment);
    }

    [HttpPost, ActionName("Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        try
        {
            await enrollmentService.DeleteEnrollmentAsync(id);
            TempData["SuccessMessage"] = "Semester enrollment deleted successfully!";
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

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RunPromotion()
    {
        var count = await enrollmentService.PromoteCompletedSemestersAsync();
        TempData["SuccessMessage"] = count > 0
            ? $"{count} student(s) promoted to the next semester."
            : "No students were eligible for promotion right now.";
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> ExportToCsv(int page = 1, int pageSize = 10, string search = "", string sort = "EnrolledDate", string sortDir = "desc", int? admissionId = null, int? collegeId = null, int? programId = null, int? semesterId = null, int? academicYearId = null, int? enrollmentStatus = null)
    {
        var items = await enrollmentService.GetFilteredItemsAsync(page, pageSize, search, sort, sortDir, admissionId, collegeId, programId, semesterId, academicYearId, enrollmentStatus);

        var sb = new StringBuilder();
        sb.AppendLine("S.N.,Student Name,Roll Number,Program,College,Semester,Academic Year,Status,Type,Payment,Total Fee,Total Credits,Result");
        int sn = 1;
        foreach (var e in items)
        {
            sb.AppendLine($"{sn++},{e.StudentName.EscapeCsv()},{e.CollegeRollNumber.EscapeCsv()},{e.ProgramName.EscapeCsv()},{e.CollegeName.EscapeCsv()},{e.SemesterName.EscapeCsv()},{e.AcademicYearName.EscapeCsv()},{e.EnrollmentStatus},{e.EnrollmentType},{e.PaymentStatus},{e.TotalFee},{e.TotalCredits},{e.ResultStatus}");
        }

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"SemesterEnrollments_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
    }

    public async Task<IActionResult> ExportToPdf(int page = 1, int pageSize = 10, string search = "", string sort = "EnrolledDate", string sortDir = "desc", int? admissionId = null, int? collegeId = null, int? programId = null, int? semesterId = null, int? academicYearId = null, int? enrollmentStatus = null)
    {
        var (items, totalCount) = await enrollmentService.GetEnrollmentsAsync(page, pageSize, search, sort, sortDir, admissionId, collegeId, programId, semesterId, academicYearId, enrollmentStatus);

        ViewBag.CurrentPage = page;
        ViewBag.PageSize = pageSize;
        ViewBag.TotalCount = totalCount;
        ViewBag.Search = search;
        ViewBag.Sort = sort;
        ViewBag.SortDir = sortDir;

        return View("PrintPdf", items);
    }

    [HttpGet]
    public async Task<IActionResult> ExportToExcel(int page = 1, int pageSize = 10, string search = "", string sort = "EnrolledDate", string sortDir = "desc", int? admissionId = null, int? collegeId = null, int? programId = null, int? semesterId = null, int? academicYearId = null, int? enrollmentStatus = null)
    {
        var items = await enrollmentService.GetFilteredItemsAsync(page, pageSize, search, sort, sortDir, admissionId, collegeId, programId, semesterId, academicYearId, enrollmentStatus);

        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("SemesterEnrollments");

        var headers = new[] { "S.N.", "Student Name", "Roll Number", "Program", "College", "Semester", "Academic Year", "Status", "Type", "Payment", "Total Fee", "Total Credits", "Result" };
        for (int i = 0; i < headers.Length; i++)
        {
            var cell = worksheet.Cell(1, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.Gray;
        }

        int row = 2;
        int sn = 1;
        foreach (var e in items)
        {
            worksheet.Cell(row, 1).Value = sn++;
            worksheet.Cell(row, 2).Value = e.StudentName ?? "";
            worksheet.Cell(row, 3).Value = e.CollegeRollNumber ?? "";
            worksheet.Cell(row, 4).Value = e.ProgramName ?? "";
            worksheet.Cell(row, 5).Value = e.CollegeName ?? "";
            worksheet.Cell(row, 6).Value = e.SemesterName ?? "";
            worksheet.Cell(row, 7).Value = e.AcademicYearName ?? "";
            worksheet.Cell(row, 8).Value = e.EnrollmentStatus.ToString();
            worksheet.Cell(row, 9).Value = e.EnrollmentType.ToString();
            worksheet.Cell(row, 10).Value = e.PaymentStatus.ToString();
            worksheet.Cell(row, 11).Value = e.TotalFee;
            worksheet.Cell(row, 12).Value = e.TotalCredits;
            worksheet.Cell(row, 13).Value = e.ResultStatus.ToString();
            row++;
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var content = stream.ToArray();

        var fileName = $"SemesterEnrollments_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";
        return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
    }

    private async Task PopulateFilterDropdownsAsync(int? collegeId, int? programId, int? semesterId, int? academicYearId = null)
    {
        var collegeQuery = context.Colleges.AsNoTracking().AsQueryable();
        var programQuery = context.Programs.AsNoTracking().AsQueryable();

        if (userContext.IsFacultyAdmin && userContext.FacultyId.HasValue)
        {
            var fid = userContext.FacultyId.Value;
            collegeQuery = collegeQuery.Where(c => c.CollegePrograms.Any(cp => cp.Program != null && cp.Program.FacultyId == fid));
            programQuery = programQuery.Where(p => p.FacultyId == fid);
        }
        else if (userContext.IsCollegeAdmin && userContext.CollegeId.HasValue)
        {
            var cid = userContext.CollegeId.Value;
            collegeQuery = collegeQuery.Where(c => c.Id == cid);
            programQuery = programQuery.Where(p => context.CollegePrograms.Any(cp => cp.ProgramId == p.Id && cp.CollegeId == cid));
        }
        else if (collegeId.HasValue)
        {
            programQuery = programQuery.Where(p => context.CollegePrograms.Any(cp => cp.ProgramId == p.Id && cp.CollegeId == collegeId.Value));
        }

        ViewData["CollegeFilter"] = new SelectList(
            await collegeQuery.OrderBy(c => c.Name).Select(c => new { c.Id, c.Name }).ToListAsync(), "Id", "Name", collegeId);
        ViewData["ShowCollegeFilter"] = userContext.IsSuperAdmin || userContext.IsFacultyAdmin;
        ViewData["ProgramFilter"] = new SelectList(
            await programQuery.OrderBy(p => p.ProgramName).Select(p => new { p.Id, p.ProgramName }).ToListAsync(), "Id", "ProgramName", programId);
        var semesterQuery = context.SemesterInstances.AsNoTracking()
            .Include(si => si.Semester)
            .Include(si => si.AcademicYear)
            .AsQueryable();
        if (academicYearId.HasValue)
            semesterQuery = semesterQuery.Where(si => si.AcademicYearId == academicYearId.Value);
        if (programId.HasValue)
            semesterQuery = semesterQuery.Where(si => si.ProgramId == programId.Value);

        ViewData["SemesterFilter"] = new SelectList(
            await semesterQuery.OrderBy(si => si.Semester!.Number)
                .Select(si => new { si.Id, Name = SemesterDisplayHelper.Format(si.Semester, si.AcademicYear!.AcademicYearName) })
                .ToListAsync(), "Id", "Name", semesterId);
        ViewData["AcademicYearFilter"] = await GetAcademicYearsAsync(academicYearId);
    }

    private async Task<SelectList> GetAcademicYearsAsync(int? selectedId = null)
    {
        return new SelectList(
            await context.AcademicYears.AsNoTracking()
                .Where(ay => ay.IsActive)
                .OrderByDescending(ay => ay.AcademicYearCode)
                .Select(ay => new { ay.Id, ay.AcademicYearCode })
                .ToListAsync(),
            "Id", "AcademicYearCode", selectedId);
    }

        [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAjax(int id)
    {
        try { await enrollmentService.DeleteEnrollmentAsync(id); return Json(new { success = true, message = "Semester enrollment deleted successfully!" }); } catch (Exception ex) { return Json(new { success = false, message = ex.Message }); }
    }

}