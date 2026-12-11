using FWU.Exam.Management.Infrastructure.Data.Models;
using FWU.Exam.Management.Infrastructure.Services.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace FWU.Exam.Management.Web.Identity;

public sealed class AccountLockoutUserManager : UserManager<AppUser>
{
    private readonly ILogger<AccountLockoutUserManager> _logger;

    public AccountLockoutUserManager(
        IUserStore<AppUser> store,
        IOptions<IdentityOptions> optionsAccessor,
        IPasswordHasher<AppUser> passwordHasher,
        IEnumerable<IUserValidator<AppUser>> userValidators,
        IEnumerable<IPasswordValidator<AppUser>> passwordValidators,
        ILookupNormalizer keyNormalizer,
        IdentityErrorDescriber errors,
        IServiceProvider services,
        ILogger<UserManager<AppUser>> userManagerLogger,
        ILogger<AccountLockoutUserManager> logger)
        : base(store, optionsAccessor, passwordHasher, userValidators, passwordValidators, keyNormalizer, errors, services, userManagerLogger)
    {
        _logger = logger;
    }

    public override async Task<IdentityResult> AccessFailedAsync(AppUser user)
    {
        var now = DateTimeOffset.UtcNow;
        if (AccountLockoutPolicy.IsFailedAttemptWindowExpired(user.FailedLoginWindowStartedAtUtc, now))
        {
            user.AccessFailedCount = 0;
            user.FailedLoginWindowStartedAtUtc = now;
        }

        var accessFailedResult = await base.AccessFailedAsync(user);
        if (!accessFailedResult.Succeeded || !await IsLockedOutAsync(user))
        {
            return accessFailedResult;
        }

        var lockoutCount = AccountLockoutPolicy.GetNextLockoutCount(
            user.RecentLockoutCount,
            user.LastLockoutAtUtc,
            now);
        var lockoutDuration = AccountLockoutPolicy.GetLockoutDuration(lockoutCount);

        user.RecentLockoutCount = lockoutCount;
        user.LastLockoutAtUtc = now;
        user.FailedLoginWindowStartedAtUtc = null;

        var lockoutResult = await SetLockoutEndDateAsync(user, now.Add(lockoutDuration));
        if (!lockoutResult.Succeeded)
        {
            _logger.LogError(
                "Could not apply the escalated lockout for user {UserId}: {Errors}",
                user.Id,
                string.Join("; ", lockoutResult.Errors.Select(error => error.Code)));
            return lockoutResult;
        }

        return accessFailedResult;
    }

    public override async Task<IdentityResult> ResetAccessFailedCountAsync(AppUser user)
    {
        var hadFailureWindow = user.FailedLoginWindowStartedAtUtc.HasValue;
        user.FailedLoginWindowStartedAtUtc = null;

        if (await GetAccessFailedCountAsync(user) == 0)
        {
            return hadFailureWindow ? await UpdateAsync(user) : IdentityResult.Success;
        }

        return await base.ResetAccessFailedCountAsync(user);
    }
}
