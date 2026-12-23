using Microsoft.AspNetCore.Authorization;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Web.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Web.Controllers;

[RequirePermission("roles.view")]
public class RoleController(RoleManager<IdentityRole> roleManager, IAuditLogWriter auditLogWriter) : Controller
{

    // GET: Role
    public async Task<IActionResult> Index()
    {
        return View(await roleManager.Roles.ToListAsync());
    }

    // GET: Role/Details/id
    public async Task<IActionResult> Details(string id)
    {
        if (id == null)
            return NotFound();

        var role = await roleManager.FindByIdAsync(id);
        if (role == null)
            return NotFound();

        return View(role);
    }

    // GET: Role/Create
    [RequirePermission("roles.create")]
    public IActionResult Create()
    {
        return View();
    }

    // POST: Role/Create
    [RequirePermission("roles.create")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string roleName)
    {
        if (string.IsNullOrWhiteSpace(roleName))
        {
            ModelState.AddModelError(string.Empty, "Role name is required.");
            return View();
        }

        var result = await roleManager.CreateAsync(new IdentityRole(roleName.Trim()));
        if (result.Succeeded)
        {
            await auditLogWriter.LogAsync(ActivityTypes.RoleCreated,
                $"Created role {roleName.Trim()}",
                new { roleName = roleName.Trim() });
            TempData["SuccessMessage"] = "Role created successfully!";
            return RedirectToAction(nameof(Index));
        }

        foreach (var error in result.Errors)
            ModelState.AddModelError(string.Empty, error.Description);

        return View();
    }

    // GET: Role/Edit/id
    [RequirePermission("roles.edit")]
    public async Task<IActionResult> Edit(string id)
    {
        if (id == null)
            return NotFound();

        var role = await roleManager.FindByIdAsync(id);
        if (role == null)
            return NotFound();

        return View(role);
    }

    // POST: Role/Edit/id
    [RequirePermission("roles.edit")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(string id, string roleName)
    {
        var role = await roleManager.FindByIdAsync(id);
        if (role == null)
            return NotFound();

        if (string.IsNullOrWhiteSpace(roleName))
        {
            ModelState.AddModelError(string.Empty, "Role name is required.");
            return View(role);
        }

        // The application checks the four built-in roles by name, so they keep their names.
        if (IsBuiltInRole(role) && !string.Equals(role.Name, roleName.Trim(), StringComparison.Ordinal))
        {
            ModelState.AddModelError(string.Empty, "A built-in role cannot be renamed.");
            return View(role);
        }

        role.Name = roleName.Trim();
        var result = await roleManager.UpdateAsync(role);
        if (result.Succeeded)
        {
            await auditLogWriter.LogAsync(ActivityTypes.RoleUpdated,
                $"Updated role {role.Name}",
                new { roleId = role.Id, roleName = role.Name });
            TempData["SuccessMessage"] = "Role updated successfully!";
            return RedirectToAction(nameof(Index));
        }

        foreach (var error in result.Errors)
            ModelState.AddModelError(string.Empty, error.Description);

        return View(role);
    }

    private static bool IsBuiltInRole(IdentityRole role) =>
        Role.AllRoles.Contains(role.Name, StringComparer.OrdinalIgnoreCase);

    // Returns null when the role was deleted, or the message to show when it was not.
    private async Task<string?> DeleteRoleAsync(string id)
    {
        var role = await roleManager.FindByIdAsync(id);
        if (role == null)
            return "This role was not found.";

        // Every sign-in and permission check depends on the four built-in roles.
        if (IsBuiltInRole(role))
            return "A built-in role cannot be deleted.";

        var result = await roleManager.DeleteAsync(role);
        if (!result.Succeeded)
            return "The role could not be deleted: " + string.Join(" ", result.Errors.Select(e => e.Description));

        await auditLogWriter.LogAsync(ActivityTypes.RoleDeleted,
            $"Deleted role {role.Name}",
            new { roleId = role.Id, roleName = role.Name });
        return null;
    }

    // GET: Role/Delete/id
    [RequirePermission("roles.delete")]
    public async Task<IActionResult> Delete(string id)
    {
        if (id == null)
            return NotFound();

        var role = await roleManager.FindByIdAsync(id);
        if (role == null)
            return NotFound();

        return View(role);
    }

    // POST: Role/Delete/id
    [RequirePermission("roles.delete")]
    [HttpPost, ActionName("Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(string id)
    {
        try
        {
            var failure = await DeleteRoleAsync(id);
            if (failure != null)
                TempData["ErrorMessage"] = failure;
            else
                TempData["SuccessMessage"] = "Role deleted successfully!";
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
        [RequirePermission("roles.delete")]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAjax(string id)
    {
        try
        {
            var failure = await DeleteRoleAsync(id);
            return failure != null
                ? Json(new { success = false, message = failure })
                : Json(new { success = true, message = "Role deleted successfully!" });
        }
        catch (Exception ex)
        {
            return Json(new { success = false, message = ex.Message });
        }
    }

}
