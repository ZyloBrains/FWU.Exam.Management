using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FWU.Exam.Management.Web.Areas.Identity.Pages.Account;

/// <summary>
/// Overrides the Identity default UI page at /Identity/Account/RegisterConfirmation.
/// The default page displays a valid confirmation link for any email passed in the
/// query string whenever the registered IEmailSender is the built-in no-op sender.
/// </summary>
[AllowAnonymous]
public class RegisterConfirmationModel : PageModel
{
    public IActionResult OnGet() => NotFound();

    public IActionResult OnPost() => NotFound();
}
