// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
#nullable disable

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace FWU.Exam.Management.Web.Areas.Identity.Pages.Account;

/// <summary>
///     This API supports the ASP.NET Core Identity default UI infrastructure and is not intended to be used
///     directly from your code. This API may change or be removed in future releases.
/// </summary>
[AllowAnonymous]
public class LockoutModel : PageModel
{
    public LockoutModel(IOptions<IdentityOptions> identityOptions)
    {
        DefaultLockoutDurationMinutes = (int)identityOptions.Value.Lockout.DefaultLockoutTimeSpan.TotalMinutes;
    }

    [TempData]
    public int? LockoutDurationMinutes { get; set; }

    public int DefaultLockoutDurationMinutes { get; }

    public int EffectiveLockoutDurationMinutes =>
        LockoutDurationMinutes is > 0 ? LockoutDurationMinutes.Value : DefaultLockoutDurationMinutes;

    /// <summary>
    ///     This API supports the ASP.NET Core Identity default UI infrastructure and is not intended to be used
    ///     directly from your code. This API may change or be removed in future releases.
    /// </summary>
    public void OnGet()
    {
    }
}
