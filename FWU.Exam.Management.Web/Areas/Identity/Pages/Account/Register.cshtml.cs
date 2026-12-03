using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FWU.Exam.Management.Web.Areas.Identity.Pages.Account;

/// <summary>
/// Overrides the Identity default UI registration page, which AddDefaultIdentity would
/// otherwise serve at /Identity/Account/Register. Accounts are created by the exam
/// office only, so every request gets a 404.
/// </summary>
[AllowAnonymous]
public class RegisterModel : PageModel
{
    public IActionResult OnGet() => NotFound();

    public IActionResult OnPost() => NotFound();
}
