using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Web.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Web.Areas.Core.Controllers;

/// <summary>
/// Office Settings (FWUEMIS GlobalSetting): the switches that change how results are published
/// and how certificates print. A faculty admin edits their own office; a super admin any office.
/// </summary>
[Area("Core")]
[RequirePermission("tenantsettings.manage")]
public class TenantSettingsController(
    ITenantSettingsService tenantSettingsService,
    ITenantContext tenantContext,
    IUserContext userContext,
    AppDbContext context) : Controller
{
    public async Task<IActionResult> Index(int? tenantId)
    {
        var selected = userContext.IsSuperAdmin ? (tenantId ?? tenantContext.TenantId) : tenantContext.TenantId;

        if (userContext.IsSuperAdmin)
        {
            var tenants = await context.Tenants
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(t => t.IsActive)
                .OrderBy(t => t.Name)
                .Select(t => new { t.Id, t.Name })
                .ToListAsync();
            ViewBag.Tenants = new SelectList(tenants, "Id", "Name", selected);
        }

        var settings = await tenantSettingsService.GetAsync(selected);
        return View(settings);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(TenantSettingsDto settings)
    {
        try
        {
            var saved = await tenantSettingsService.SaveAsync(settings, userContext.UserId ?? "system");
            TempData["SuccessMessage"] = $"Office settings saved for {saved.TenantName ?? "this office"}.";
            return RedirectToAction(nameof(Index), new { tenantId = userContext.IsSuperAdmin ? saved.TenantId : (int?)null });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }
}
