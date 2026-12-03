using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data.Models;
using FWU.Exam.Management.Infrastructure.Services;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Web.ViewModels;
using FWU.Exam.Management.Web.Helpers;
using Microsoft.AspNetCore.Authorization;
using FWU.Exam.Management.Web.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Web.Controllers;

[RequirePermission("tenants.view")]
public class TenantsController(AppDbContext context, UserManager<AppUser> userManager, IEmailService emailService, IFileUploadHelper fileUploadHelper, IUserAccessChangeTracker accessChanges, ILogger<TenantsController> logger) : Controller
{
    private readonly AppDbContext _context = context;
    private readonly UserManager<AppUser> _userManager = userManager;
    private readonly IFileUploadHelper _fileUploadHelper = fileUploadHelper;

    public async Task<IActionResult> Index(int page = 1, string? search = null, string sort = "Name", string sortDir = "asc", int pageSize = 10)
    {
        var query = _context.Tenants.AsQueryable();

        if (!string.IsNullOrEmpty(search))
        {
            query = query.Where(t => t.Name.Contains(search) || t.OfficeCode.Contains(search) || t.Email.Contains(search));
        }

        query = sortDir == "asc"
            ? query.OrderBy(t => EF.Property<object>(t, sort))
            : query.OrderByDescending(t => EF.Property<object>(t, sort));

        var totalCount = await query.CountAsync();
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).AsNoTracking().ToListAsync();

        ViewBag.TotalCount = totalCount;
        ViewBag.CurrentPage = page;
        ViewBag.TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
        ViewBag.PageSize = pageSize;
        ViewBag.Search = search;
        ViewBag.Sort = sort;
        ViewBag.SortDir = sortDir;

        return View(items);
    }

    [RequirePermission("tenants.create")]
    public async Task<IActionResult> Create()
    {
        return await CreateFormAsync(new TenantCreateViewModel());
    }

    [RequirePermission("tenants.create")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(TenantCreateViewModel viewModel, IFormFile? bannerImage, IFormFile? logoImage)
    {
        if (!ModelState.IsValid)
            return await CreateFormAsync(viewModel);

        var tenant = viewModel.Tenant;

        // The database refuses a second tenant with the same office code. Say so on the form.
        if (await OfficeCodeInUseAsync(tenant.OfficeCode))
        {
            ModelState.AddModelError("Tenant.OfficeCode", OfficeCodeInUseMessage(tenant.OfficeCode));
            return await CreateFormAsync(viewModel);
        }

        // A Standard office runs a faculty; a Central office (OCE) sees every faculty and takes none.
        var facultyId = tenant.TenantType == TenantType.Standard ? viewModel.FacultyId : null;
        if (tenant.TenantType == TenantType.Standard)
        {
            var facultyProblem = await FacultyProblemAsync(facultyId);
            if (facultyProblem != null)
            {
                ModelState.AddModelError(nameof(viewModel.FacultyId), facultyProblem);
                return await CreateFormAsync(viewModel);
            }
        }

        try
        {
            var bannerPath = await _fileUploadHelper.UploadAsync(bannerImage, "uploads/banners", Helpers.FileUploadHelper.MaxDocumentSizeBytes);
            if (bannerPath != null)
                tenant.BannerImagePath = bannerPath;

            var logoPath = await _fileUploadHelper.UploadAsync(logoImage, "uploads/logos", Helpers.FileUploadHelper.MaxDocumentSizeBytes);
            if (logoPath != null)
                tenant.LogoPath = logoPath;
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return await CreateFormAsync(viewModel);
        }

        var adminUser = new AppUser
        {
            UserName = viewModel.AdminEmail,
            Email = viewModel.AdminEmail,
            EmailConfirmed = true,
            FullName = viewModel.AdminFullName,
            IsActive = true
        };

        IdentityResult result;
        try
        {
            result = await CreateTenantWithAdminAsync(tenant, adminUser, viewModel.AdminPassword, facultyId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Creating tenant {OfficeCode} failed; the tenant and its admin user were rolled back.", tenant.OfficeCode);

            // A second submit of the same form lands here when the first one saved the tenant meanwhile.
            var message = ex is DbUpdateException && await OfficeCodeInUseAsync(tenant.OfficeCode)
                ? OfficeCodeInUseMessage(tenant.OfficeCode)
                : "The tenant could not be created, and nothing was saved. Please try again.";
            result = IdentityResult.Failed(new IdentityError { Description = message });
        }

        if (!result.Succeeded)
        {
            // Rolled back: drop what the failed attempt left in the context, so nothing saves it later.
            _context.ChangeTracker.Clear();
            foreach (var error in result.Errors)
                ModelState.AddModelError(string.Empty, error.Description);
            return await CreateFormAsync(viewModel);
        }

        var facultyName = facultyId is int linkedId
            ? await _context.Faculties.IgnoreQueryFilters().Where(f => f.Id == linkedId).Select(f => f.Name).FirstOrDefaultAsync()
            : null;
        TempData["SuccessMessage"] = facultyName == null
            ? $"Tenant '{tenant.Name}' created successfully with admin user '{viewModel.AdminEmail}'."
            : $"Tenant '{tenant.Name}' created successfully. It runs the faculty '{facultyName}', and its admin user '{viewModel.AdminEmail}' can sign in to it now.";

        try
        {
            var emailBody = EmailTemplateHelper.TenantAccountCreated(viewModel.AdminFullName, tenant.Name, tenant.OfficeCode, viewModel.AdminEmail);
            await emailService.SendEmailAsync(viewModel.AdminEmail, "Tenant Account Created - Login Instructions", emailBody);
        }
        catch (Exception ex)
        {
            // The tenant is created either way; tell the user the admin did not get the login email.
            logger.LogWarning(ex, "Tenant {OfficeCode} was created, but its login email to the admin could not be sent.", tenant.OfficeCode);
            TempData["ErrorMessage"] = $"The login email to '{viewModel.AdminEmail}' could not be sent. Give the admin their login details yourself.";
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Saves the tenant, the faculty it runs and its admin user, with the admin role, as one
    /// unit: either all of it is saved or none of it is. Returns the failed result of a user
    /// the identity rules refuse (a taken email, a weak password), and throws on any other failure.
    /// </summary>
    private async Task<IdentityResult> CreateTenantWithAdminAsync(Tenant tenant, AppUser adminUser, string password, int? facultyId)
    {
        // The user manager saves through this same context, so its writes join this transaction.
        await using var transaction = await _context.Database.BeginTransactionAsync();

        _context.Tenants.Add(tenant);
        await _context.SaveChangesAsync();

        // The office runs this faculty: the faculty, its college links and the admin all point at
        // the new office. This replaces editing the faculty and then the user by hand.
        if (facultyId is int id)
        {
            var faculty = await _context.Faculties.IgnoreQueryFilters().FirstAsync(f => f.Id == id);
            faculty.TenantId = tenant.Id;
            // The faculty form requires these; a seeded faculty has none, so use the office's.
            if (string.IsNullOrWhiteSpace(faculty.Email)) faculty.Email = tenant.Email;
            if (string.IsNullOrWhiteSpace(faculty.ContactNumber)) faculty.ContactNumber = tenant.ContactNumber;
            if (string.IsNullOrWhiteSpace(faculty.Address)) faculty.Address = tenant.Address;
            await _context.SaveChangesAsync();

            var moved = await FacultyOwnership.MoveCollegeLinksAsync(_context, id, tenant.Id);
            if (moved > 0)
                logger.LogInformation("Tenant {OfficeCode} took over faculty {FacultyId} and its {Links} college link(s).", tenant.OfficeCode, id, moved);

            adminUser.FacultyId = id;
        }

        var result = await _userManager.CreateAsync(adminUser, password);
        if (result.Succeeded)
            result = await _userManager.AddToRoleAsync(adminUser, Role.FacultyAdmin);

        // Leaving without a commit rolls the tenant back together with the user.
        if (result.Succeeded)
            await transaction.CommitAsync();

        return result;
    }

    /// <summary>
    /// The create form, with the faculties a new office can take: those no Standard office runs
    /// yet (unassigned, or still with a Central office such as OCE).
    /// </summary>
    private async Task<IActionResult> CreateFormAsync(TenantCreateViewModel viewModel)
    {
        var faculties = await _context.Faculties
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(f => f.TenantId == null || f.Tenant!.TenantType != TenantType.Standard)
            .OrderBy(f => f.Name)
            .Select(f => new { f.Id, Text = f.Name + " (" + f.OfficeCode + ")" })
            .ToListAsync();
        ViewBag.Faculties = new SelectList(faculties, "Id", "Text", viewModel.FacultyId);
        return View(nameof(Create), viewModel);
    }

    /// <summary>Why a new Standard office may not take this faculty, or null when it may.</summary>
    private async Task<string?> FacultyProblemAsync(int? facultyId)
    {
        if (facultyId is not int id)
            return "Choose the faculty this office runs.";

        var faculty = await _context.Faculties
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(f => f.Tenant)
            .FirstOrDefaultAsync(f => f.Id == id);
        if (faculty == null)
            return "The selected faculty was not found.";

        // Taking a faculty from another office is a move, not a set-up: keep it a deliberate edit.
        if (faculty.Tenant is { TenantType: TenantType.Standard } owner)
            return $"{faculty.Name} already belongs to {owner.Name} ({owner.OfficeCode}). To move it, edit the faculty instead.";

        return null;
    }

    private Task<bool> OfficeCodeInUseAsync(string officeCode) =>
        _context.Tenants.AnyAsync(t => t.OfficeCode == officeCode);

    private static string OfficeCodeInUseMessage(string officeCode) =>
        $"Office code '{officeCode}' is already used by another tenant.";

    [RequirePermission("tenants.edit")]
    public async Task<IActionResult> Edit(int? id)
    {
        if (id == null) return NotFound();

        var tenant = await _context.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
        if (tenant == null) return NotFound();

        return View(tenant);
    }

    [RequirePermission("tenants.edit")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, Tenant tenant, IFormFile? bannerImage, IFormFile? logoImage)
    {
        if (id != tenant.Id) return NotFound();

        if (ModelState.IsValid)
        {
            try
            {
                if (bannerImage != null && bannerImage.Length > 0)
                {
                    var bannerPath = await _fileUploadHelper.UploadAsync(bannerImage, "uploads/banners", Helpers.FileUploadHelper.MaxDocumentSizeBytes);
                    if (bannerPath != null)
                        tenant.BannerImagePath = bannerPath;
                }

                if (logoImage != null && logoImage.Length > 0)
                {
                    var logoPath = await _fileUploadHelper.UploadAsync(logoImage, "uploads/logos", Helpers.FileUploadHelper.MaxDocumentSizeBytes);
                    if (logoPath != null)
                        tenant.LogoPath = logoPath;
                }

                _context.Update(tenant);
                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = "Tenant updated successfully!";
                return RedirectToAction(nameof(Index));
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!await _context.Tenants.AnyAsync(t => t.Id == id))
                    return NotFound();
                throw;
            }
            catch (InvalidOperationException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                return View(tenant);
            }
        }
        return View(tenant);
    }

    [RequirePermission("tenants.delete")]
    public async Task<IActionResult> Delete(int? id)
    {
        if (id == null) return NotFound();

        var tenant = await _context.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
        if (tenant == null) return NotFound();

        var dependencyCounts = await GetDependencyCountsAsync(id.Value);
        ViewBag.DependencyCounts = dependencyCounts;
        ViewBag.HasDependencies = dependencyCounts.Values.Sum() > 0;

        return View(tenant);
    }

    [RequirePermission("tenants.delete")]
    [HttpPost, ActionName("Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        var tenant = await _context.Tenants.FindAsync(id);
        if (tenant == null) return NotFound();

        try
        {
            var collegeFaculties = await _context.CollegeFaculties.Where(cf => cf.TenantId == id).ToListAsync();
            _context.CollegeFaculties.RemoveRange(collegeFaculties);

            var faculties = await _context.Faculties.Where(f => f.TenantId == id).ToListAsync();
            _context.Faculties.RemoveRange(faculties);

            _context.Tenants.Remove(tenant);
            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = "Tenant deleted successfully!";
        }
        catch (DbUpdateException)
        {
            TempData["ErrorMessage"] = "Cannot delete this tenant because it has associated data. Remove or reassign the dependent records first.";
        }

        return RedirectToAction(nameof(Index));
    }

    private async Task<Dictionary<string, int>> GetDependencyCountsAsync(int tenantId)
    {
        return new Dictionary<string, int>
        {
            ["Faculties"] = await _context.Faculties.CountAsync(f => f.TenantId == tenantId),
            ["Colleges"] = await _context.CollegeFaculties
                .Where(cf => cf.TenantId == tenantId)
                .Select(cf => cf.CollegeId)
                .Distinct()
                .CountAsync(),
            ["College Programs"] = await _context.Set<CollegeProgram>().CountAsync(cp => cp.TenantId == tenantId),
            ["Academic Years"] = await _context.AcademicYears.CountAsync(),
            ["Students"] = await _context.StudentRegistrations.CountAsync(s => s.TenantId == tenantId),
            ["Exam Schedules"] = await _context.ExamSchedules.CountAsync(e => e.TenantId == tenantId),
        };
    }
    [RequirePermission("tenants.edit")]
    public async Task<IActionResult> ControllerSignature(int? id)
    {
        if (id == null) return NotFound();

        var tenant = await _context.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
        if (tenant == null) return NotFound();

        return View(tenant);
    }

    [RequirePermission("tenants.edit")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ControllerSignature(int id, IFormFile? signature)
    {
        var tenant = await _context.Tenants.FindAsync(id);
        if (tenant == null) return NotFound();

        if (signature != null && signature.Length > 0)
        {
            try
            {
                var signaturePath = await _fileUploadHelper.UploadAsync(signature, "uploads/controller-signatures", Helpers.FileUploadHelper.MaxDocumentSizeBytes, Helpers.FileUploadHelper.ImageOnlyExtensions);
                if (signaturePath != null)
                    tenant.ControllerSignaturePath = signaturePath;

                await _context.SaveChangesAsync();
                TempData["SuccessMessage"] = "Controller signature updated successfully.";
            }
            catch (InvalidOperationException ex)
            {
                TempData["ErrorMessage"] = ex.Message;
            }
        }
        else
        {
            TempData["ErrorMessage"] = "Please select a file to upload.";
        }

        return RedirectToAction(nameof(ControllerSignature), new { id });
    }

        [RequirePermission("tenants.delete")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAjax(int id)
    {
        try
        {
            var tenant = await _context.Tenants.FindAsync(id);
            if (tenant == null)
                return Json(new { success = false, message = "Tenant not found." });

            var collegeFaculties = await _context.CollegeFaculties.Where(cf => cf.TenantId == id).ToListAsync();
            _context.CollegeFaculties.RemoveRange(collegeFaculties);

            var faculties = await _context.Faculties.Where(f => f.TenantId == id).ToListAsync();
            _context.Faculties.RemoveRange(faculties);
            _context.Tenants.Remove(tenant);
            await _context.SaveChangesAsync();
            return Json(new { success = true, message = "Tenant deleted successfully!" });
        }
        catch (DbUpdateException)
        {
            return Json(new { success = false, message = "Cannot delete this tenant because it has associated data. Remove or reassign the dependent records first." });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = ex.Message });
        }
    }

    [RequirePermission("tenants.edit")]
    public async Task<IActionResult> ResetPassword(int? id)
    {
        if (id == null) return NotFound();

        var tenant = await _context.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
        if (tenant == null) return NotFound();

        var adminUser = await _userManager.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Email == tenant.Email);

        if (adminUser == null)
        {
            TempData["ErrorMessage"] = "No admin user found for this tenant.";
            return RedirectToAction(nameof(Index));
        }

        var model = new TenantResetPasswordViewModel
        {
            TenantId = tenant.Id,
            TenantName = tenant.Name,
            OfficeCode = tenant.OfficeCode,
            AdminEmail = tenant.Email
        };

        return View(model);
    }

    [RequirePermission("tenants.edit")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(TenantResetPasswordViewModel viewModel)
    {
        if (!ModelState.IsValid)
            return View(viewModel);

        var tenant = await _context.Tenants.FindAsync(viewModel.TenantId);
        if (tenant == null) return NotFound();

        var adminUser = await _userManager.Users
            .FirstOrDefaultAsync(u => u.Email == tenant.Email);

        if (adminUser == null)
        {
            TempData["ErrorMessage"] = "No admin user found for this tenant.";
            return RedirectToAction(nameof(Index));
        }

        var token = await _userManager.GeneratePasswordResetTokenAsync(adminUser);
        var result = await _userManager.ResetPasswordAsync(adminUser, token, viewModel.NewPassword);

        if (result.Succeeded)
        {
            // The reset changed the security stamp: end the user's sign-ins now.
            await accessChanges.RecordChangeAsync(adminUser.Id);
            TempData["SuccessMessage"] = $"Password reset successfully for '{tenant.Name}' admin user.";
            return RedirectToAction(nameof(Index));
        }

        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(string.Empty, error.Description);
        }

        return View(viewModel);
    }

}
