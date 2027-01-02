using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Exceptions;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data;
using FWU.Exam.Management.Infrastructure.Data.Models;
using Microsoft.EntityFrameworkCore;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Identity;
using FWU.Exam.Management.Web.Helpers;
using Microsoft.Data.SqlClient;

using Microsoft.AspNetCore.Authorization;
using FWU.Exam.Management.Web.Authorization;

namespace FWU.Exam.Management.Web.Areas.Students.Controllers;

[Area("Students")]
[Authorize(Roles = Role.BackOfficeRoles)]
[RequirePermission("students.view")]
[MaxPageSize(MaxPageSizeAttribute.ShowAll)]
public class StudentRegistrationsController(IStudentRegistrationService studentRegistrationService, UserManager<AppUser> userManager, AppDbContext context, IFileUploadHelper fileUploadHelper, IUserContext userContext, ITenantContext tenantContext) : Controller
{
    // Readiness audit (SEC-12, PERF-6): limits for the Excel import. Each row is created one
    // at a time (about thirty database calls, an account, an email and an SMS), so a very
    // large sheet cannot finish inside one request; the office splits it instead.
    private const long ImportMaxUploadBytes = 10 * 1024 * 1024;
    public const int ImportMaxRows = 2000;
    private const int ImportMaxErrorsShown = 30;

    /// <summary>
    /// Resolves the AppUser for a student whose UserName (or legacy Email) equals the
    /// registration number. Photo and signature live on the AppUser row and are edited
    /// by the exam office from the student registration page.
    /// </summary>
    // Only Email has its own field on the registration forms; anything else goes to the
    // form's summary, which shows model-level errors only.
    private static string FormKeyFor(StudentAccountConflictException ex) =>
        ex.Field == nameof(StudentRegistration.Email) ? ex.Field : string.Empty;

    private async Task<AppUser?> ResolveStudentAppUserAsync(string? registrationNumber)
    {
        if (string.IsNullOrWhiteSpace(registrationNumber)) return null;

        return await userManager.Users.FirstOrDefaultAsync(u =>
            (u.UserName != null && u.UserName == registrationNumber)
            || (u.Email != null && u.Email == registrationNumber));
    }

    private async Task<List<int>> GetUserCollegeIdsAsync()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return new List<int>();

        if (User.IsInRole(Role.SuperAdmin))
            return new List<int>();

        if (User.IsInRole(Role.FacultyAdmin) && user.FacultyId != null)
        {
            return await context.CollegePrograms
                .Where(cp => cp.Program != null && cp.Program.FacultyId == user.FacultyId)
                .Select(cp => cp.CollegeId)
                .Distinct()
                .ToListAsync();
        }

        if (User.IsInRole(Role.CollegeAdmin) && user.CollegeId != null)
        {
            return new List<int> { user.CollegeId.Value };
        }

        return new List<int>();
    }

    public async Task<IActionResult> Index()
    {
        ViewBag.AcademicYears = new SelectList(await context.AcademicYears.AsNoTracking().OrderBy(a => a.AcademicYearName).ToListAsync(), "AcademicYearName", "AcademicYearName");
        ViewBag.Faculties = new SelectList(await context.Faculties.AsNoTracking().OrderBy(f => f.Name).ToListAsync(), "Id", "Name");
        ViewBag.Colleges = new SelectList(await context.Colleges.AsNoTracking().ApplyScope(userContext).OrderBy(c => c.Name).ToListAsync(), "Id", "Name");
        ViewBag.Levels = new SelectList(await context.Levels.AsNoTracking().OrderBy(l => l.LevelName).ToListAsync(), "Id", "LevelName");
        ViewBag.Programs = new SelectList(await context.Programs.AsNoTracking().ApplyTenantScope(tenantContext).OrderBy(p => p.ProgramName).ToListAsync(), "Id", "ProgramName");
        return View();
    }

    public async Task<IActionResult> Details(int? id)
    {
        if (id == null) return NotFound();

        var studentRegistration = await studentRegistrationService.GetStudentRegistrationByIdAsync(id.Value);
        if (studentRegistration == null) return NotFound();

        ViewBag.Qualifications = await studentRegistrationService.GetQualificationsByRegistrationAsync(id.Value);
        ViewBag.Guardian = await studentRegistrationService.GetGuardianByRegistrationAsync(id.Value);
        return View(studentRegistration);
    }

    [RequirePermission("students.create")]
    public async Task<IActionResult> Create()
    {
        var selectLists = await studentRegistrationService.GetSelectListDataAsync();
        await PopulateSelectListsAsync(selectLists, null);
        return View(new StudentRegistration());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("students.create")]
    public async Task<IActionResult> Create([Bind("LevelId,CollegeId,ProgramId,FirstName,MiddleName,LastName,ContactNumber,Email,DateOfBirthBS,DateOfBirthAD,GenderId,Nationality,Religion,StudentCategoryId,VerifiedBy,VerifiedDate,EthnicityId,AcademicYearId")] StudentRegistration studentRegistration)
    {
        var permanentLocalLevelId = Request.Form["LocalLevelId"].ToString();
        var permanentWardNumber = Request.Form["WardNumber"].ToString();
        var permanentToleStreet = Request.Form["ToleStreet"].ToString();
        var permanentHouseNumber = Request.Form["HouseNumber"].ToString();

        if (ModelState.IsValid)
        {
            if (studentRegistration.ProgramId.HasValue)
            {
                var program = await context.Programs.FindAsync(studentRegistration.ProgramId.Value);
                studentRegistration.FacultyId = program?.FacultyId;
            }

            try
            {
                var registrationId = await studentRegistrationService.CreateStudentRegistrationAsync(studentRegistration, permanentLocalLevelId, permanentWardNumber, permanentToleStreet, permanentHouseNumber);
                await SaveQualificationsFromFormAsync(registrationId);
                await SaveGuardiansFromFormAsync(registrationId);
                TempData["SuccessMessage"] = "Student registration created successfully!";
                return RedirectToAction(nameof(Index));
            }
            catch (StudentAccountConflictException ex)
            {
                // The service rolled the registration back; reset the keys EF assigned
                // so the form can be corrected and posted again.
                studentRegistration.Id = 0;
                studentRegistration.PermanentAddressId = null;
                ModelState.AddModelError(FormKeyFor(ex), ex.Message);
            }
        }

        var selectLists = await studentRegistrationService.GetSelectListDataAsync();
        await PopulateSelectListsAsync(selectLists, studentRegistration);
        return View(studentRegistration);
    }

    [RequirePermission("students.edit")]
    public async Task<IActionResult> Edit(int? id)
    {
        if (id == null) return NotFound();

        var studentRegistration = await studentRegistrationService.GetStudentRegistrationByIdAsync(id.Value);
        if (studentRegistration == null) return NotFound();

        await PopulateEditViewDataAsync(studentRegistration);

        var selectLists = await studentRegistrationService.GetSelectListDataAsync(studentRegistration);
        await PopulateSelectListsAsync(selectLists, studentRegistration);

        return View(studentRegistration);
    }

    // What the Edit form shows besides the registration itself: qualifications, guardian,
    // permanent address and the account's photo and signature. Used when the form is
    // opened and when it is shown again after a failed save, so a second save does not
    // post an empty guardian and address.
    private async Task PopulateEditViewDataAsync(StudentRegistration stored)
    {
        ViewBag.Qualifications = await studentRegistrationService.GetQualificationsByRegistrationAsync(stored.Id);
        ViewBag.Guardian = await studentRegistrationService.GetGuardianByRegistrationAsync(stored.Id);

        if (stored.PermanentAddress?.LocalLevelId != null)
        {
            var localLevel = await context.LocalLevels
                .Include(ll => ll.District)
                .FirstOrDefaultAsync(ll => ll.Id == stored.PermanentAddress.LocalLevelId);
            if (localLevel?.District != null)
            {
                ViewBag.ExistingProvinceId = localLevel.District.ProvinceId;
                ViewBag.ExistingDistrictId = localLevel.District.Id;
                ViewBag.ExistingLocalLevelId = localLevel.Id;
                ViewBag.ExistingWardNumber = stored.PermanentAddress.WardNumber;
                ViewBag.ExistingToleStreet = stored.PermanentAddress.ToleStreet;
                ViewBag.ExistingHouseNumber = stored.PermanentAddress.HouseNumber;
            }
        }

        var appUser = await ResolveStudentAppUserAsync(stored.RegistrationNumber);
        ViewBag.ProfilePath = appUser?.ProfilePath;
        ViewBag.SignaturePath = appUser?.SignaturePath;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("students.edit")]
    public async Task<IActionResult> Edit(int id, [Bind("Id,LevelId,CollegeId,ProgramId,FirstName,MiddleName,LastName,ContactNumber,Email,DateOfBirthBS,DateOfBirthAD,GenderId,Nationality,Religion,IsActive,StudentCategoryId,VerifiedBy,VerifiedDate,EthnicityId,AcademicYearId,StudentAdmissionId")] StudentRegistration studentRegistration, IFormFile? photo = null, IFormFile? signature = null)
    {
        if (id != studentRegistration.Id) return NotFound();

        var permanentLocalLevelId = Request.Form["LocalLevelId"].ToString();
        var permanentWardNumber = Request.Form["WardNumber"].ToString();
        var permanentToleStreet = Request.Form["ToleStreet"].ToString();
        var permanentHouseNumber = Request.Form["HouseNumber"].ToString();

        if (ModelState.IsValid)
        {
            try
            {
                if (studentRegistration.ProgramId.HasValue)
                {
                    var program = await context.Programs.FindAsync(studentRegistration.ProgramId.Value);
                    studentRegistration.FacultyId = program?.FacultyId;
                }

                await studentRegistrationService.UpdateStudentRegistrationAsync(studentRegistration, permanentLocalLevelId, permanentWardNumber, permanentToleStreet, permanentHouseNumber);
                await SaveQualificationsFromFormAsync(id);
                await SaveGuardiansFromFormAsync(id);

                if ((photo != null && photo.Length > 0) || (signature != null && signature.Length > 0))
                {
                    try
                    {
                        var appUser = await ResolveStudentAppUserAsync(studentRegistration.RegistrationNumber);
                        if (appUser != null)
                        {
                            if (photo != null && photo.Length > 0)
                            {
                                var photoPath = await fileUploadHelper.UploadAsync(photo, "uploads/photos", Helpers.FileUploadHelper.MaxPhotoSizeBytes, Helpers.FileUploadHelper.ImageOnlyExtensions);
                                if (photoPath != null)
                                    appUser.ProfilePath = photoPath;
                            }

                            if (signature != null && signature.Length > 0)
                            {
                                var signaturePath = await fileUploadHelper.UploadAsync(signature, "uploads/signatures", Helpers.FileUploadHelper.MaxSignatureSizeBytes, Helpers.FileUploadHelper.ImageOnlyExtensions);
                                if (signaturePath != null)
                                    appUser.SignaturePath = signaturePath;
                            }

                            await userManager.UpdateAsync(appUser);
                        }
                    }
                    catch (InvalidOperationException ex)
                    {
                        TempData["ErrorMessage"] = ex.Message;
                        return RedirectToAction(nameof(Edit), new { id });
                    }
                }

                TempData["SuccessMessage"] = "Student registration updated successfully!";
            }
            catch (KeyNotFoundException)
            {
                // Missing, or outside the caller's college/faculty scope.
                return NotFound();
            }
            catch (StudentAccountConflictException ex)
            {
                ModelState.AddModelError(FormKeyFor(ex), ex.Message);
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!await studentRegistrationService.StudentRegistrationExistsAsync(studentRegistration.Id))
                    return NotFound();
                throw;
            }

            if (ModelState.IsValid)
                return RedirectToAction(nameof(Index));
        }

        var stored = await studentRegistrationService.GetStudentRegistrationByIdAsync(id);
        if (stored == null) return NotFound();
        await PopulateEditViewDataAsync(stored);
        var selectLists = await studentRegistrationService.GetSelectListDataAsync(studentRegistration);
        await PopulateSelectListsAsync(selectLists, studentRegistration);
        return View(studentRegistration);
    }

    [RequirePermission("students.delete")]
    public async Task<IActionResult> Delete(int? id)
    {
        if (id == null) return NotFound();

        var studentRegistration = await studentRegistrationService.GetStudentRegistrationByIdAsync(id.Value);
        if (studentRegistration == null) return NotFound();

        return View(studentRegistration);
    }

    [HttpPost, ActionName("Delete")]
    [ValidateAntiForgeryToken]
    [RequirePermission("students.delete")]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        try
        {
            await studentRegistrationService.DeleteStudentRegistrationAsync(id);
            TempData["SuccessMessage"] = "Student registration deleted successfully!";
            return RedirectToAction(nameof(Index));
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateException)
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

    [HttpGet]
    public async Task<IActionResult> GetPagedData(string searchTerm = "", int page = 1, int pageSize = 10,
        string? academicYear = null, int? facultyId = null, int? collegeId = null,
        int? levelId = null, int? programId = null, string? status = null)
    {
        var collegeIds = await GetUserCollegeIdsAsync();
        var (data, totalCount) = await studentRegistrationService.GetPagedDataAsync(
            searchTerm, page, pageSize,
            collegeIds.Count > 0 ? collegeIds : null,
            academicYear, facultyId, collegeId, levelId, programId, status);

        return Json(new { data, totalCount });
    }

    // Readiness audit (SEC-5): the antiforgery token is now required; Index.cshtml sends it.
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("students.edit")]
    public async Task<IActionResult> UpdateStatus(int id, string status)
    {
        await studentRegistrationService.UpdateStatusAsync(id, status == "Approved");
        return Ok();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("students.create")]
    // Readiness audit (SEC-12): a request above 11 MB (the 10 MB file limit plus room for
    // the other form fields) is refused by the server.
    [RequestSizeLimit(ImportMaxUploadBytes + (1024 * 1024))]
    public async Task<IActionResult> ImportExcel(IFormFile file)
    {
        if (file == null || file.Length == 0)
        {
            TempData["ErrorMessage"] = "No file uploaded";
            return RedirectToAction(nameof(Index));
        }

        // Readiness audit (SEC-12): file size limit, with a message the office can act on.
        if (file.Length > ImportMaxUploadBytes)
        {
            TempData["ErrorMessage"] = "The file is larger than 10 MB. Split it into smaller files and import them one at a time.";
            return RedirectToAction(nameof(Index));
        }

        var fileExtension = Path.GetExtension(file.FileName);
        if (!string.Equals(fileExtension, ".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            TempData["ErrorMessage"] = "Please upload an Excel file in .xlsx format.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            using (var stream = new MemoryStream())
            {
                await file.CopyToAsync(stream);
                stream.Position = 0;

                using (var workbook = new XLWorkbook(stream))
                {
                    var worksheet = workbook.Worksheet(1);
                    var rowCount = worksheet.LastRowUsed()?.RowNumber() ?? 0;

                    if (rowCount < 2)
                    {
                        TempData["ErrorMessage"] = "Excel file is empty";
                        return RedirectToAction(nameof(Index));
                    }

                    // Readiness audit (SEC-12, PERF-6): row limit. Row 1 is the heading, so the
                    // sheet holds rowCount - 1 students.
                    if (rowCount - 1 > ImportMaxRows)
                    {
                        TempData["ErrorMessage"] = $"The file has {rowCount - 1:N0} rows. At most {ImportMaxRows:N0} students can be imported at a time; split the file and import the parts one after another.";
                        return RedirectToAction(nameof(Index));
                    }

                    // Load lookup dictionaries for name-to-ID resolution
                    var academicYearLookup = await context.AcademicYears!
                        .Where(a => a.IsActive)
                        .Select(a => new { a.Id, a.AcademicYearName, a.AcademicYearCode })
                        .ToListAsync();
                    var ayMap = BuildLookup(academicYearLookup, a => a.AcademicYearName, a => a.AcademicYearCode, a => a.Id);

                    var levelLookup = await context.Levels!
                        .Where(l => l.IsActive)
                        .Select(l => new { l.Id, l.LevelName, l.LevelCode })
                        .ToListAsync();
                    var levelMap = BuildLookup(levelLookup, l => l.LevelName, l => l.LevelCode, l => l.Id);

                    var collegeLookup = await context.Colleges!
                        .Where(c => c.IsActive)
                        .Select(c => new { c.Id, c.Name, c.Code })
                        .ToListAsync();
                    var collegeMap = BuildLookup(collegeLookup, c => c.Name, c => c.Code, c => c.Id);

                    var facultyLookup = await context.Faculties!
                        .Select(f => new { f.Id, f.Name, f.OfficeCode })
                        .ToListAsync();
                    var facultyMap = BuildLookup(facultyLookup, f => f.Name, f => f.OfficeCode, f => f.Id);

                    var genderLookup = await context.Genders!
                        .Select(g => new { g.Id, g.GenderName })
                        .ToListAsync();
                    var genderMap = genderLookup
                        .Where(g => !string.IsNullOrEmpty(g.GenderName))
                        .DistinctBy(g => g.GenderName!.Trim().ToLowerInvariant())
                        .ToDictionary(g => g.GenderName!.Trim(), g => g.Id, StringComparer.OrdinalIgnoreCase);

                    var categoryLookup = await context.StudentCategories!
                        .Where(c => c.IsActive)
                        .Select(c => new { c.Id, c.StudentCategoryName })
                        .ToListAsync();
                    var categoryMap = categoryLookup
                        .Where(c => !string.IsNullOrEmpty(c.StudentCategoryName))
                        .DistinctBy(c => c.StudentCategoryName!.Trim().ToLowerInvariant())
                        .ToDictionary(c => c.StudentCategoryName!.Trim(), c => c.Id, StringComparer.OrdinalIgnoreCase);

                    var programLookup = await context.Programs!
                        .Where(p => p.IsActive)
                        .Select(p => new { p.Id, p.ProgramName, p.ProgramCode, p.ShortName, p.FacultyId })
                        .ToListAsync();
                    var programMap = BuildLookup(programLookup, p => p.ProgramName, p => p.ProgramCode, p => p.Id);
                    foreach (var p in programLookup.Where(p => !string.IsNullOrEmpty(p.ShortName)))
                        if (!programMap.ContainsKey(p.ShortName!.Trim()))
                            programMap[p.ShortName.Trim()] = p.Id;
                    var programFacultyMap = programLookup
                        .Where(p => p.FacultyId.HasValue)
                        .ToDictionary(p => p.Id, p => p.FacultyId!.Value, EqualityComparer<int>.Default);

                    var boardLookup = await context.Boards!
                        .Where(b => b.IsActive)
                        .Select(b => new { b.Id, b.BoardName })
                        .ToListAsync();
                    var boardMap = boardLookup
                        .Where(b => !string.IsNullOrEmpty(b.BoardName))
                        .DistinctBy(b => b.BoardName!.Trim().ToLowerInvariant())
                        .ToDictionary(b => b.BoardName!.Trim(), b => b.Id, StringComparer.OrdinalIgnoreCase);

                    var previousLevelLookup = await context.PreviousLevels!
                        .Where(p => p.IsActive)
                        .Select(p => new { p.Id, p.PreviousLevelName })
                        .ToListAsync();
                    var previousLevelMap = previousLevelLookup
                        .Where(p => !string.IsNullOrEmpty(p.PreviousLevelName))
                        .DistinctBy(p => p.PreviousLevelName!.Trim().ToLowerInvariant())
                        .ToDictionary(p => p.PreviousLevelName!.Trim(), p => p.Id, StringComparer.OrdinalIgnoreCase);

                    // Address lookup: "ProvinceName > DistrictName > LocalLevelName" -> LocalLevelId
                    var localLevelLookup = await context.LocalLevels!
                        .Include(ll => ll.District!)
                            .ThenInclude(d => d.Province)
                        .Where(ll => ll.IsActive)
                        .Select(ll => new
                        {
                            ll.Id,
                            Key = ll.District!.Province!.ProvinceName + " > " + ll.District.DistrictName + " > " + ll.LocalLevelName
                        })
                        .ToListAsync();
                    var localLevelMap = localLevelLookup
                        .Where(x => !string.IsNullOrEmpty(x.Key))
                        .DistinctBy(x => x.Key!.Trim().ToLowerInvariant())
                        .ToDictionary(x => x.Key!.Trim(), x => x.Id, StringComparer.OrdinalIgnoreCase);

                    int successCount = 0;
                    var errors = new List<string>();

                    for (int row = 2; row <= rowCount; row++)
                    {
                        try
                        {
                            var rawAy = worksheet.Cell(row, 8).GetString();
                            var rawLevel = worksheet.Cell(row, 9).GetString();
                            var rawCollege = worksheet.Cell(row, 10).GetString();
                            var ayId = ResolveId(rawAy, ayMap);
                            var levelId = ResolveId(rawLevel, levelMap);
                            var collegeId = ResolveId(rawCollege, collegeMap);

                            if (ayId == 0)
                            {
                                errors.Add($"Row {row}: AcademicYear '{rawAy}' not found. Available: {string.Join(", ", ayMap.Keys)}");
                                continue;
                            }
                            if (levelId == 0)
                            {
                                errors.Add($"Row {row}: Level '{rawLevel}' not found. Available: {string.Join(", ", levelMap.Keys)}");
                                continue;
                            }
                            if (collegeId == 0)
                            {
                                errors.Add($"Row {row}: College '{rawCollege}' not found. Available: {string.Join(", ", collegeMap.Keys)}");
                                continue;
                            }

                            var rawEmail = worksheet.Cell(row, 4).GetString();
                            if (string.IsNullOrWhiteSpace(rawEmail))
                            {
                                var firstName = worksheet.Cell(row, 1).GetString();
                                var lastName = worksheet.Cell(row, 2).GetString();
                                var regNum = worksheet.Cell(row, 7).GetString();
                                if (!string.IsNullOrWhiteSpace(firstName))
                                    rawEmail = $"{firstName}.{lastName}@fwu.edu.np".ToLowerInvariant();
                                else if (!string.IsNullOrWhiteSpace(regNum))
                                    rawEmail = $"{regNum}@fwu.edu.np";
                                else
                                    rawEmail = $"student@fwu.edu.np";
                            }

                            // Ensure generated email is unique by appending a suffix if needed
                            var finalEmail = rawEmail;
                            var suffix = 1;
                            while (await context.StudentRegistrations.AnyAsync(s => s.Email == finalEmail))
                            {
                                var atIndex = rawEmail.IndexOf('@');
                                finalEmail = atIndex > 0 ? $"{rawEmail[..atIndex]}{suffix}{rawEmail[atIndex..]}" : $"{rawEmail}{suffix}";
                                suffix++;
                            }

                            var registration = new StudentRegistration
                            {
                                FirstName = worksheet.Cell(row, 1).GetString(),
                                LastName = worksheet.Cell(row, 2).GetString(),
                                MiddleName = worksheet.Cell(row, 3).GetString(),
                                Email = finalEmail,
                                ContactNumber = worksheet.Cell(row, 5).GetString(),
                                DateOfBirthBS = worksheet.Cell(row, 6).GetString(),
                                RegistrationNumber = worksheet.Cell(row, 7).GetString(),
                                AcademicYearId = ayId,
                                LevelId = levelId,
                                CollegeId = collegeId,
                                GenderId = ResolveId(worksheet.Cell(row, 11).GetString(), genderMap),
                                StudentCategoryId = ResolveId(worksheet.Cell(row, 12).GetString(), categoryMap),
                                IsActive = !(worksheet.Cell(row, 13).GetString() is string activeStr) || (bool.TryParse(activeStr, out var isActive) ? isActive : string.Equals(activeStr, "Yes", StringComparison.OrdinalIgnoreCase)),
                                ProgramId = ResolveNullableId(worksheet.Cell(row, 15).GetString(), programMap)
                            };

                            if (registration.ProgramId.HasValue && programFacultyMap.TryGetValue(registration.ProgramId.Value, out var resolvedFacultyId))
                                registration.FacultyId = resolvedFacultyId;

                            if (registration.GenderId == 0)
                            {
                                errors.Add($"Row {row}: Gender not found. Use: Male, Female, or Other");
                                continue;
                            }

                            if (registration.StudentCategoryId == 0)
                            {
                                errors.Add($"Row {row}: StudentCategory not found. Check your category name.");
                                continue;
                            }

                            // Address columns 16-19 (col 16 = "ProvinceName > DistrictName > LocalLevelName")
                            var rawAddress = worksheet.Cell(row, 16).GetString();
                            var resolvedLocalLevelId = ResolveId(rawAddress, localLevelMap);
                            var permanentLocalLevelId = resolvedLocalLevelId > 0 ? resolvedLocalLevelId.ToString() : null;
                            var permanentWardNumber = worksheet.Cell(row, 17).GetString();
                            var permanentToleStreet = worksheet.Cell(row, 18).GetString();
                            var permanentHouseNumber = worksheet.Cell(row, 19).GetString();

                            var registrationId = await studentRegistrationService.CreateStudentRegistrationAsync(
                                registration, permanentLocalLevelId, permanentWardNumber, permanentToleStreet, permanentHouseNumber);

                            // Guardian columns 20-27
                            var fatherFirstName = worksheet.Cell(row, 20).GetString();
                            var fatherLastName = worksheet.Cell(row, 21).GetString();
                            var fatherOccupation = worksheet.Cell(row, 22).GetString();
                            var fatherPhone = worksheet.Cell(row, 23).GetString();
                            var motherFirstName = worksheet.Cell(row, 24).GetString();
                            var motherLastName = worksheet.Cell(row, 25).GetString();
                            var motherOccupation = worksheet.Cell(row, 26).GetString();
                            var motherPhone = worksheet.Cell(row, 27).GetString();

                            if (!string.IsNullOrWhiteSpace(fatherFirstName) || !string.IsNullOrWhiteSpace(motherFirstName))
                            {
                                var guardian = new StudentGuardian
                                {
                                    FatherName = fatherFirstName.GetFullName(fatherLastName),
                                    FatherProfession = fatherOccupation,
                                    FatherContactNumber = fatherPhone,
                                    MotherName = motherFirstName.GetFullName(motherLastName),
                                    MotherProfession = motherOccupation,
                                    MotherContactNumber = motherPhone,
                                    GuardianName = fatherFirstName.GetFullName(fatherLastName),
                                    RelationWithStudent = "Father"
                                };
                                await studentRegistrationService.SaveGuardiansAsync(registrationId, guardian);
                            }

                            // Qualification columns — 3 sets (export starts at col 28)
                            var qualifications = new List<StudentQualification>();
                            AddQualificationFromRow(worksheet, row, 28, qualifications, previousLevelMap, boardMap);
                            AddQualificationFromRow(worksheet, row, 34, qualifications, previousLevelMap, boardMap);
                            AddQualificationFromRow(worksheet, row, 40, qualifications, previousLevelMap, boardMap);

                            if (qualifications.Count > 0)
                                await studentRegistrationService.SaveQualificationsAsync(registrationId, qualifications);

                            successCount++;
                        }
                        catch (DbUpdateException ex) when (ex.InnerException is SqlException sqlEx && sqlEx.Number == 547)
                        {
                            // Drop the failed row's pending changes, or every later row fails with it.
                            context.ChangeTracker.Clear();
                            errors.Add($"Row {row}: Foreign key error — one of the referenced IDs (College, Level, Gender, etc.) does not match existing records.");
                        }
                        catch (DbUpdateException ex) when (ex.InnerException is SqlException sqlEx && sqlEx.Number == 2601)
                        {
                            context.ChangeTracker.Clear();
                            errors.Add($"Row {row}: Duplicate value (Email or RegistrationNumber already exists).");
                        }
                        catch (Exception ex)
                        {
                            context.ChangeTracker.Clear();
                            errors.Add($"Row {row}: {ex.Message}");
                        }
                    }

                    if (successCount > 0)
                    {
                        TempData["SuccessMessage"] = $"Imported {successCount} records successfully";
                    }

                    if (errors.Count > 0)
                    {
                        // Readiness audit (SEC-12): only the first errors are shown. TempData travels
                        // in a cookie; thousands of row errors made the cookie larger than a browser
                        // or the server accepts, which broke the next page.
                        TempData["ErrorMessage"] = string.Join(Environment.NewLine, errors.Take(ImportMaxErrorsShown)) +
                            (errors.Count > ImportMaxErrorsShown ? $"{Environment.NewLine}... and {errors.Count - ImportMaxErrorsShown} more error(s)" : "");
                    }

                    return RedirectToAction(nameof(Index));
                }
            }
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sqlEx && sqlEx.Number == 547)
        {
            TempData["ErrorMessage"] = "A foreign key constraint was violated. Check that all referenced values (College, Level, Gender, etc.) exist in the system.";
            return RedirectToAction(nameof(Index));
        }
        catch (Exception ex)
        {
            TempData["ErrorMessage"] = $"Error processing file: {ex.Message}";
            return RedirectToAction(nameof(Index));
        }
    }

    private static Dictionary<string, int> BuildLookup<T>(IEnumerable<T> items, Func<T, string?> nameSelector, Func<T, string?> codeSelector, Func<T, int> idSelector)
    {
        var lookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            var name = nameSelector(item);
            if (!string.IsNullOrEmpty(name) && !lookup.ContainsKey(name.Trim()))
                lookup[name.Trim()] = idSelector(item);
            var code = codeSelector(item);
            if (!string.IsNullOrEmpty(code) && !lookup.ContainsKey(code.Trim()))
                lookup[code.Trim()] = idSelector(item);
        }
        return lookup;
    }

    private static int ResolveId(string cellValue, Dictionary<string, int> lookup)
    {
        if (!string.IsNullOrWhiteSpace(cellValue) && lookup.TryGetValue(cellValue.Trim(), out var resolvedId))
            return resolvedId;
        if (int.TryParse(cellValue, out var id) && lookup.ContainsValue(id))
            return id;
        return 0;
    }

    private static int? ResolveNullableId(string cellValue, Dictionary<string, int> lookup)
    {
        if (!string.IsNullOrWhiteSpace(cellValue) && lookup.TryGetValue(cellValue.Trim(), out var resolvedId))
            return resolvedId;
        if (int.TryParse(cellValue, out var id) && lookup.ContainsValue(id))
            return id;
        return null;
    }

    private static void AddQualificationFromRow(IXLWorksheet worksheet, int row, int startCol, List<StudentQualification> qualifications, Dictionary<string, int> previousLevelMap, Dictionary<string, int> boardMap)
    {
        var rawLevel = worksheet.Cell(row, startCol).GetString();
        var rawBoard = worksheet.Cell(row, startCol + 1).GetString();

        if (string.IsNullOrWhiteSpace(rawLevel) || string.IsNullOrWhiteSpace(rawBoard))
            return;

        var previousLevelId = ResolveId(rawLevel, previousLevelMap);
        if (previousLevelId == 0) return;
        var boardId = ResolveId(rawBoard, boardMap);
        if (boardId == 0) return;

        var instituteName = worksheet.Cell(row, startCol + 2).GetString();
        var passedYear = worksheet.Cell(row, startCol + 3).GetString();
        var percentageStr = worksheet.Cell(row, startCol + 4).GetString();
        var examRollNumber = worksheet.Cell(row, startCol + 5).GetString();

        qualifications.Add(new StudentQualification
        {
            PreviousLevelId = previousLevelId,
            BoardId = boardId,
            InstituteName = string.IsNullOrWhiteSpace(instituteName) ? "" : instituteName,
            PassedYear = string.IsNullOrWhiteSpace(passedYear) ? null : passedYear,
            Percentage = decimal.TryParse(percentageStr, out var pct) ? pct : null,
            ExamRollNumber = string.IsNullOrWhiteSpace(examRollNumber) ? null : examRollNumber,
            IsHigherDegree = false,
            IsActive = true
        });
    }

    [HttpGet]
    public async Task<IActionResult> ExportToExcel(string searchTerm = "")
    {
        var collegeIds = userContext.FacultyCollegeIds.ToList();
        var data = await studentRegistrationService.GetAllStudentRegistrationsAsync(collegeIds.Count > 0 ? collegeIds : null);

        using (var workbook = new XLWorkbook())
        {
            var worksheet = workbook.Worksheets.Add("Student Registrations");

            worksheet.Cell(1, 1).Value = "FirstName";
            worksheet.Cell(1, 2).Value = "LastName";
            worksheet.Cell(1, 3).Value = "MiddleName";
            worksheet.Cell(1, 4).Value = "Email";
            worksheet.Cell(1, 5).Value = "ContactNumber";
            worksheet.Cell(1, 6).Value = "DateOfBirthBS";
            worksheet.Cell(1, 7).Value = "RegistrationNumber";
            worksheet.Cell(1, 8).Value = "AcademicYearId";
            worksheet.Cell(1, 9).Value = "LevelId";
            worksheet.Cell(1, 10).Value = "CollegeId";
            worksheet.Cell(1, 11).Value = "GenderId";
            worksheet.Cell(1, 12).Value = "StudentCategoryId";
            worksheet.Cell(1, 13).Value = "Active";
            worksheet.Cell(1, 14).Value = "FacultyId";
            worksheet.Cell(1, 15).Value = "ProgramId";
            worksheet.Cell(1, 16).Value = "PermanentAddress";
            worksheet.Cell(1, 17).Value = "PermanentWardNumber";
            worksheet.Cell(1, 18).Value = "PermanentToleStreet";
            worksheet.Cell(1, 19).Value = "PermanentHouseNumber";
            worksheet.Cell(1, 20).Value = "FatherFirstName";
            worksheet.Cell(1, 21).Value = "FatherLastName";
            worksheet.Cell(1, 22).Value = "FatherOccupation";
            worksheet.Cell(1, 23).Value = "FatherPhone";
            worksheet.Cell(1, 24).Value = "MotherFirstName";
            worksheet.Cell(1, 25).Value = "MotherLastName";
            worksheet.Cell(1, 26).Value = "MotherOccupation";
            worksheet.Cell(1, 27).Value = "MotherPhone";
            worksheet.Cell(1, 28).Value = "PreviousLevelId_1";
            worksheet.Cell(1, 29).Value = "BoardId_1";
            worksheet.Cell(1, 30).Value = "InstituteName_1";
            worksheet.Cell(1, 31).Value = "PassedYear_1";
            worksheet.Cell(1, 32).Value = "Percentage_1";
            worksheet.Cell(1, 33).Value = "ExamRollNumber_1";
            worksheet.Cell(1, 34).Value = "PreviousLevelId_2";
            worksheet.Cell(1, 35).Value = "BoardId_2";
            worksheet.Cell(1, 36).Value = "InstituteName_2";
            worksheet.Cell(1, 37).Value = "PassedYear_2";
            worksheet.Cell(1, 38).Value = "Percentage_2";
            worksheet.Cell(1, 39).Value = "ExamRollNumber_2";
            worksheet.Cell(1, 40).Value = "PreviousLevelId_3";
            worksheet.Cell(1, 41).Value = "BoardId_3";
            worksheet.Cell(1, 42).Value = "InstituteName_3";
            worksheet.Cell(1, 43).Value = "PassedYear_3";
            worksheet.Cell(1, 44).Value = "Percentage_3";
            worksheet.Cell(1, 45).Value = "ExamRollNumber_3";

            for (int col = 1; col <= 45; col++)
            {
                var cell = worksheet.Cell(1, col);
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.LightGray;
            }

            int row = 2;
            foreach (var reg in data)
            {
                var guardian = reg.StudentGuardians?.FirstOrDefault();
                var quals = reg.StudentQualifications?.ToList();

                worksheet.Cell(row, 1).Value = reg.FirstName;
                worksheet.Cell(row, 2).Value = reg.LastName;
                worksheet.Cell(row, 3).Value = reg.MiddleName;
                worksheet.Cell(row, 4).Value = reg.Email;
                worksheet.Cell(row, 5).Value = reg.ContactNumber;
                worksheet.Cell(row, 6).Value = reg.DateOfBirthBS;
                worksheet.Cell(row, 7).Value = reg.RegistrationNumber;
                worksheet.Cell(row, 8).Value = reg.AcademicYearId;
                worksheet.Cell(row, 9).Value = reg.LevelId;
                worksheet.Cell(row, 10).Value = reg.CollegeId;
                worksheet.Cell(row, 11).Value = reg.GenderId;
                worksheet.Cell(row, 12).Value = reg.StudentCategoryId;
                worksheet.Cell(row, 13).Value = reg.IsActive ? "Yes" : "No";
                worksheet.Cell(row, 14).Value = reg.FacultyId;
                worksheet.Cell(row, 15).Value = reg.ProgramId;
                var addr = reg.PermanentAddress;
                worksheet.Cell(row, 16).Value = addr?.LocalLevel != null
                    ? $"{addr.LocalLevel.District?.Province?.ProvinceName} > {addr.LocalLevel.District?.DistrictName} > {addr.LocalLevel.LocalLevelName}"
                    : null;
                worksheet.Cell(row, 17).Value = reg.PermanentAddress?.WardNumber;
                worksheet.Cell(row, 18).Value = reg.PermanentAddress?.ToleStreet;
                worksheet.Cell(row, 19).Value = reg.PermanentAddress?.HouseNumber;
                // Guardian cols 20-27 (import reads separate First/Last cols, entity stores combined — export combined versions)
                worksheet.Cell(row, 20).Value = guardian?.FatherName;
                worksheet.Cell(row, 21).Value = (string?)null;
                worksheet.Cell(row, 22).Value = guardian?.FatherProfession;
                worksheet.Cell(row, 23).Value = guardian?.FatherContactNumber;
                worksheet.Cell(row, 24).Value = guardian?.MotherName;
                worksheet.Cell(row, 25).Value = (string?)null;
                worksheet.Cell(row, 26).Value = guardian?.MotherProfession;
                worksheet.Cell(row, 27).Value = guardian?.MotherContactNumber;
                // Qualification 1 cols 28-33
                worksheet.Cell(row, 28).Value = (quals != null && quals.Count > 0) ? quals[0].PreviousLevelId : 0;
                worksheet.Cell(row, 29).Value = (quals != null && quals.Count > 0) ? quals[0].BoardId : 0;
                worksheet.Cell(row, 30).Value = (quals != null && quals.Count > 0) ? quals[0].InstituteName : null;
                worksheet.Cell(row, 31).Value = (quals != null && quals.Count > 0) ? quals[0].PassedYear : null;
                worksheet.Cell(row, 32).Value = (quals != null && quals.Count > 0) ? quals[0].Percentage?.ToString() : null;
                worksheet.Cell(row, 33).Value = (quals != null && quals.Count > 0) ? quals[0].ExamRollNumber : null;
                // Qualification 2 cols 34-39
                worksheet.Cell(row, 34).Value = (quals != null && quals.Count > 1) ? quals[1].PreviousLevelId : 0;
                worksheet.Cell(row, 35).Value = (quals != null && quals.Count > 1) ? quals[1].BoardId : 0;
                worksheet.Cell(row, 36).Value = (quals != null && quals.Count > 1) ? quals[1].InstituteName : null;
                worksheet.Cell(row, 37).Value = (quals != null && quals.Count > 1) ? quals[1].PassedYear : null;
                worksheet.Cell(row, 38).Value = (quals != null && quals.Count > 1) ? quals[1].Percentage?.ToString() : null;
                worksheet.Cell(row, 39).Value = (quals != null && quals.Count > 1) ? quals[1].ExamRollNumber : null;
                // Qualification 3 cols 40-45
                worksheet.Cell(row, 40).Value = (quals != null && quals.Count > 2) ? quals[2].PreviousLevelId : 0;
                worksheet.Cell(row, 41).Value = (quals != null && quals.Count > 2) ? quals[2].BoardId : 0;
                worksheet.Cell(row, 42).Value = (quals != null && quals.Count > 2) ? quals[2].InstituteName : null;
                worksheet.Cell(row, 43).Value = (quals != null && quals.Count > 2) ? quals[2].PassedYear : null;
                worksheet.Cell(row, 44).Value = (quals != null && quals.Count > 2) ? quals[2].Percentage?.ToString() : null;
                worksheet.Cell(row, 45).Value = (quals != null && quals.Count > 2) ? quals[2].ExamRollNumber : null;
                row++;
            }

            worksheet.Columns().AdjustToContents();

            using (var stream = new MemoryStream())
            {
                workbook.SaveAs(stream);
                var fileBytes = stream.ToArray();
                return File(fileBytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    $"StudentRegistrations_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx");
            }
        }
    }

    [HttpGet]
    public async Task<IActionResult> ExportToPdf(string searchTerm = "")
    {
        var collegeIds = userContext.FacultyCollegeIds.ToList();
        var (data, totalCount) = await studentRegistrationService.GetPagedDataAsync(searchTerm, 1, 99999, collegeIds.Count > 0 ? collegeIds : null);
        ViewBag.TotalCount = totalCount;
        ViewBag.SearchTerm = searchTerm;
        return View("PrintPdf", data);
    }

    [HttpGet]
    public async Task<IActionResult> ExportToCsv(string searchTerm = "")
    {
        var collegeIds = userContext.FacultyCollegeIds.ToList();
        var (data, totalCount) = await studentRegistrationService.GetPagedDataAsync(searchTerm, 1, 99999, collegeIds.Count > 0 ? collegeIds : null);

        // Readiness audit (SEC-9): every exported value goes through EscapeCsv.
        static string Csv(object? value) => value?.ToString().EscapeCsv() ?? "";

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Reg No,Student Name,Academic Year,Faculty,Contact,Email,Status");
        foreach (var r in data)
        {
            // Readiness audit (SEC-9): EscapeCsv doubles embedded quotes and neutralises
            // spreadsheet formulas; the hand-built quoting it replaces did neither.
            sb.AppendLine(string.Join(",",
                Csv(r.RegistrationNumber), Csv(r.FullName), Csv(r.AcademicYear), Csv(r.Faculty),
                Csv(r.ContactNumber), Csv(r.Email), Csv(r.Status)));
        }
        var csvBytes = System.Text.Encoding.UTF8.GetBytes(sb.ToString());
        return File(csvBytes, "text/csv", $"StudentRegistrations_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
    }

    [HttpGet]
    public async Task<JsonResult> GetDistrictsByProvince(int provinceId)
    {
        var districts = await studentRegistrationService.GetDistrictsByProvinceAsync(provinceId);
        return Json(districts);
    }

    [HttpGet]
    public async Task<JsonResult> GetLocalLevelsByDistrict(int districtId)
    {
        var localLevels = await studentRegistrationService.GetLocalLevelsByDistrictAsync(districtId);
        return Json(localLevels);
    }

    [HttpGet]
    public JsonResult ConvertBsToAd(string bsDate)
    {
        if (string.IsNullOrWhiteSpace(bsDate) || bsDate.Length != 10)
            return Json(new { adDate = "" });

        var parts = bsDate.Split('-');
        if (parts.Length != 3 ||
            !int.TryParse(parts[0], out var year) ||
            !int.TryParse(parts[1], out var month) ||
            !int.TryParse(parts[2], out var day))
            return Json(new { adDate = "" });

        var adDate = NepaliCalendarHelper.BsToAd(year, month, day);
        if (adDate == null)
            return Json(new { adDate = "" });

        return Json(new { adDate = adDate.Value.ToString("yyyy-MM-dd") });
    }

    [HttpGet]
    public JsonResult ConvertAdToBs(string adDate)
    {
        if (string.IsNullOrWhiteSpace(adDate))
            return Json(new { bsDate = "" });

        if (!DateTime.TryParse(adDate, out var parsed))
            return Json(new { bsDate = "" });

        var (year, month, day) = NepaliCalendarHelper.AdToBs(parsed);
        if (year == 0)
            return Json(new { bsDate = "" });

        return Json(new { bsDate = $"{year:D4}-{month:D2}-{day:D2}" });
    }

    private async Task SaveQualificationsFromFormAsync(int registrationId)
    {
        var previousLevelIds = Request.Form["Qualifications.PreviousLevelId"];
        var boardIds = Request.Form["Qualifications.BoardId"];
        var instituteNames = Request.Form["Qualifications.InstituteName"];
        var passedYears = Request.Form["Qualifications.PassedYear"];
        var percentages = Request.Form["Qualifications.Percentage"];
        var examRollNumbers = Request.Form["Qualifications.ExamRollNumber"];

        if (previousLevelIds.Count == 0) return;

        var qualifications = new List<StudentQualification>();
        var files = Request.Form.Files;

        // The rows are replaced as a whole, so a document already on file has to be carried
        // over. The form posts each row's stored path; only paths this registration already
        // holds are accepted.
        var postedDocumentPaths = Request.Form["Qualifications.ExistingDocumentPath"];
        var storedDocumentPaths = (await studentRegistrationService.GetQualificationsByRegistrationAsync(registrationId))
            .Select(q => q.DocumentPath)
            .Where(path => !string.IsNullOrEmpty(path))
            .ToHashSet();

        for (int i = 0; i < previousLevelIds.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(previousLevelIds[i])) continue;

            if (!int.TryParse(previousLevelIds[i], out var previousLevelId)
                || i >= boardIds.Count || !int.TryParse(boardIds[i], out var boardId))
            {
                TempData["ErrorMessage"] = "A qualification row without a board was not saved. Select the board and save again.";
                continue;
            }

            var q = new StudentQualification
            {
                PreviousLevelId = previousLevelId,
                BoardId = boardId,
                InstituteName = instituteNames[i] ?? "",
                PassedYear = passedYears[i],
                Percentage = decimal.TryParse(percentages[i], out var pct) ? pct : null,
                ExamRollNumber = examRollNumbers[i],
                IsHigherDegree = false,
                IsActive = true
            };

            var file = files.FirstOrDefault(f => f.Name == $"Qualifications.DocumentFile_{i}");
            if (file != null && file.Length > 0)
            {
                try
                {
                    q.DocumentPath = await fileUploadHelper.UploadAsync(file, "documents", Helpers.FileUploadHelper.MaxDocumentSizeBytes, Helpers.FileUploadHelper.DocumentAllowedExtensions);
                }
                catch (InvalidOperationException ex)
                {
                    TempData["ErrorMessage"] = $"Qualification document was not saved: {ex.Message}";
                }
            }

            if (q.DocumentPath == null && i < postedDocumentPaths.Count && storedDocumentPaths.Contains(postedDocumentPaths[i]))
                q.DocumentPath = postedDocumentPaths[i];

            qualifications.Add(q);
        }

        if (qualifications.Count > 0)
        {
            await studentRegistrationService.SaveQualificationsAsync(registrationId, qualifications);
        }
    }

    private async Task SaveGuardiansFromFormAsync(int registrationId)
    {
        var fatherFirstName = Request.Form["FatherFirstName"].ToString();
        var fatherLastName = Request.Form["FatherLastName"].ToString();
        var fatherOccupation = Request.Form["FatherOccupation"].ToString();
        var fatherPhone = Request.Form["FatherPhone"].ToString();
        var motherFirstName = Request.Form["MotherFirstName"].ToString();
        var motherLastName = Request.Form["MotherLastName"].ToString();
        var motherOccupation = Request.Form["MotherOccupation"].ToString();
        var motherPhone = Request.Form["MotherPhone"].ToString();

        if (string.IsNullOrWhiteSpace(fatherFirstName) && string.IsNullOrWhiteSpace(motherFirstName))
        {
            await studentRegistrationService.SaveGuardiansAsync(registrationId, null);
            return;
        }

        var guardian = new StudentGuardian
        {
            FatherName = fatherFirstName.GetFullName(fatherLastName),
            FatherProfession = fatherOccupation,
            FatherContactNumber = fatherPhone,
            MotherName = motherFirstName.GetFullName(motherLastName),
            MotherProfession = motherOccupation,
            MotherContactNumber = motherPhone,
            GuardianName = fatherFirstName.GetFullName(fatherLastName),
            RelationWithStudent = "Father"
        };

        await studentRegistrationService.SaveGuardiansAsync(registrationId, guardian);
    }

    private async Task PopulateSelectListsAsync(StudentRegistrationSelectListsDto selectLists, StudentRegistration? studentRegistration = null)
    {
        var provinces = await studentRegistrationService.GetProvincesAsync();
        ViewBag.Provinces = new SelectList(provinces, "Id", "ProvinceName");

        ViewBag.AcademicYearId = new SelectList(selectLists.AcademicYears, "Id", "Name", studentRegistration?.AcademicYearId);
        ViewBag.LevelId = new SelectList(selectLists.Levels, "Id", "Name", studentRegistration?.LevelId);
        ViewBag.CollegeId = new SelectList(selectLists.Colleges, "Id", "Name", studentRegistration?.CollegeId);
        ViewBag.ProgramId = new SelectList(selectLists.Programs, "Id", "Name", studentRegistration?.ProgramId);
        ViewBag.GenderId = new SelectList(selectLists.Genders, "Id", "Name", studentRegistration?.GenderId);
        ViewBag.StudentCategoryId = new SelectList(selectLists.StudentCategories, "Id", "Name", studentRegistration?.StudentCategoryId);
        ViewBag.EthnicityId = new SelectList(selectLists.Ethnicities, "Id", "Name", studentRegistration?.EthnicityId);
        ViewBag.LocalLevelId = new SelectList(selectLists.LocalLevels, "Id", "Name");
        ViewBag.BoardId = new SelectList(selectLists.Boards, "Id", "Name");
        ViewBag.PreviousLevelId = new SelectList(selectLists.PreviousLevels, "Id", "Name");
    }

    [HttpGet]
    public async Task<JsonResult> GetCollegesByFaculty(int facultyId)
    {
        var colleges = await context.CollegePrograms
            .Where(cp => cp.Program != null && cp.Program.FacultyId == facultyId && cp.College != null && cp.College.Name != null)
            .Select(cp => cp.College!)
            .Distinct()
            .AsNoTracking()
            .Select(c => new SelectOption { Id = c.Id, Name = c.Name })
            .ToListAsync();
        return Json(colleges);
    }

    [HttpGet]
    public async Task<JsonResult> GetFacultiesByLevel(int levelId)
    {
        var faculties = await studentRegistrationService.GetFacultiesByLevelAsync(levelId);
        return Json(faculties);
    }

    [HttpGet]
    public async Task<JsonResult> GetCollegesByLevel(int levelId)
    {
        var colleges = await studentRegistrationService.GetCollegesByLevelAsync(levelId);
        return Json(colleges);
    }

    [HttpGet]
    public async Task<JsonResult> GetProgramsByCollege(int collegeId, int? levelId = null)
    {
        var programs = await studentRegistrationService.GetProgramsByCollegeAsync(collegeId, levelId);
        return Json(programs);
    }

    // Readiness audit (SEC-5): the antiforgery token is now required; Index.cshtml sends it.
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("students.delete")]
    public async Task<IActionResult> DeleteAjax(int id)
    {
        try
        {
            await studentRegistrationService.DeleteStudentRegistrationAsync(id);
            return Json(new { success = true, message = "Student registration deleted successfully!" });
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            return Json(new { success = false, message = "Cannot delete this record because it is referenced by other records. Please remove or reassign dependent records first." });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = ex.Message });
        }
    }

    // Readiness audit (SEC-5): the antiforgery token is now required; Details.cshtml and
    // Edit.cshtml send it.
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("students.edit")]
    public async Task<IActionResult> GenerateRegistrationNumber(int id)
    {
        try
        {
            var regNumber = await studentRegistrationService.GenerateRegistrationNumberAsync(id);
            if (regNumber == null)
                return Json(new { success = false, message = "Student not found." });

            return Json(new { success = true, registrationNumber = regNumber });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = ex.Message });
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission("students.edit")]
    public async Task<IActionResult> SendNotifications(int id)
    {
        var result = await studentRegistrationService.SendRegistrationNotificationsAsync(id);
        if (result == null)
            return NotFound();

        TempData["SuccessMessage"] = result;
        return RedirectToAction(nameof(Details), new { id });
    }
}
