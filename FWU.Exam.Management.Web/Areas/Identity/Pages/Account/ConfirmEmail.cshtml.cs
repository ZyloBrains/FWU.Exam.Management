// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
#nullable disable

using System.Text;
using FWU.Exam.Management.Infrastructure.Data.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;

namespace FWU.Exam.Management.Web.Areas.Identity.Pages.Account;

/// <summary>
/// Confirms an email address from the emailed link. This page never signs anyone in:
/// a confirmation link proves control of a mailbox, not knowledge of the password,
/// so the visitor must still go through the login page (password, lockout, 2FA).
/// </summary>
[AllowAnonymous]
public class ConfirmEmailModel(UserManager<AppUser> userManager) : PageModel
{
    private const string GenericError = "Error confirming your email. The link is invalid or has expired.";

    [TempData]
    public string StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(string userId, string code)
    {
        if (userId == null || code == null)
        {
            return RedirectToPage("/Index");
        }

        // Same answer for an unknown user, a bad code and an expired code, so the
        // page cannot be used to test which user ids exist.
        var user = await userManager.FindByIdAsync(userId);
        if (user == null)
        {
            StatusMessage = GenericError;
            return Page();
        }

        string decodedCode;
        try
        {
            decodedCode = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
        }
        catch (FormatException)
        {
            StatusMessage = GenericError;
            return Page();
        }

        // Always validate the token, even for an already-confirmed account. Confirming
        // twice is harmless; skipping the check is what let anyone in.
        var result = await userManager.ConfirmEmailAsync(user, decodedCode);

        StatusMessage = result.Succeeded
            ? "Email confirmed. Please sign in."
            : GenericError;

        return Page();
    }
}
