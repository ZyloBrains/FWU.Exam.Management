using System.Security.Claims;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Infrastructure.Data.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace FWU.Exam.Management.Web.Identity;

/// <summary>
/// Identity's periodic check that a sign-in cookie still matches the account. The stock
/// check ends the session when the password was changed or the account was deleted, and
/// otherwise rebuilds the roles in the cookie from the database. This adds two things:
/// a disabled account is signed out as well, and a change an administrator has just made
/// is checked on the user's next request instead of at the next interval.
/// </summary>
public sealed class ActiveUserSecurityStampValidator(
    IOptions<SecurityStampValidatorOptions> options,
    SignInManager<AppUser> signInManager,
    ILoggerFactory loggerFactory,
    IUserAccessChangeTracker accessChanges)
    : SecurityStampValidator<AppUser>(options, signInManager, loggerFactory)
{
    // The base class logs under a Microsoft category, which this app only records from Warning up.
    private readonly ILogger logger = loggerFactory.CreateLogger<ActiveUserSecurityStampValidator>();

    public override async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var userId = context.Principal == null ? null : SignInManager.UserManager.GetUserId(context.Principal);
        var issuedUtc = context.Properties.IssuedUtc;

        if (userId == null || issuedUtc == null || !accessChanges.ChangedSince(userId, issuedUtc.Value))
        {
            await base.ValidateAsync(context);
            return;
        }

        // The account changed after this cookie was issued: check now, whatever its age.
        var user = await VerifySecurityStamp(context.Principal);
        if (user != null)
        {
            await SecurityStampVerified(user, context);
            return;
        }

        context.RejectPrincipal();
        await SignInManager.SignOutAsync();
        await SignInManager.Context.SignOutAsync(IdentityConstants.TwoFactorRememberMeScheme);
    }

    protected override async Task<AppUser?> VerifySecurityStamp(ClaimsPrincipal? principal)
    {
        var user = await base.VerifySecurityStamp(principal);
        if (user is { IsActive: true })
            return user;

        logger.LogInformation(
            "Ending the sign-in of user {UserId}: the account was disabled or deleted, or its password or sign-in details changed.",
            principal == null ? null : SignInManager.UserManager.GetUserId(principal));
        return null;
    }
}
