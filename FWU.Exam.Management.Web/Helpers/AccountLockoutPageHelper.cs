using FWU.Exam.Management.Infrastructure.Data.Models;
using FWU.Exam.Management.Web.Areas.Identity.Pages.Account;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FWU.Exam.Management.Web.Helpers;

public static class AccountLockoutPageHelper
{
    public static async Task<IActionResult> RedirectToLockoutAsync(
        PageModel page,
        UserManager<AppUser> userManager,
        AppUser user)
    {
        var lockoutEnd = await userManager.GetLockoutEndDateAsync(user);
        if (lockoutEnd is not null)
        {
            var remaining = lockoutEnd.Value - DateTimeOffset.UtcNow;
            if (remaining > TimeSpan.Zero)
            {
                page.TempData[nameof(LockoutModel.LockoutDurationMinutes)] =
                    Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
            }
        }

        return page.RedirectToPage("./Lockout");
    }
}
