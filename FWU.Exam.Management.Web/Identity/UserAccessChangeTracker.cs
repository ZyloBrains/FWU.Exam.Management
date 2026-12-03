using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace FWU.Exam.Management.Web.Identity;

/// <summary>
/// Remembers, on this server, that a user's access has just changed. The user's cached
/// permissions, scope and tenants are dropped at once, and
/// <see cref="ActiveUserSecurityStampValidator"/> re-checks their sign-in on their next
/// request. Other servers, and this one after a restart, catch up at the regular
/// re-check interval.
/// </summary>
public sealed class UserAccessChangeTracker(
    IMemoryCache cache,
    IPermissionService permissionService,
    IOptions<SecurityStampValidatorOptions> stampOptions) : IUserAccessChangeTracker
{
    public async Task RecordChangeAsync(string userId)
    {
        if (string.IsNullOrEmpty(userId)) return;

        await permissionService.InvalidateCacheAsync(userId);
        cache.Remove(CacheKeys.UserContext(userId));
        cache.Remove(CacheKeys.TenantAuthorization(userId));

        // Once the interval has passed every older cookie is re-checked anyway, so the
        // note only has to outlive it.
        var options = stampOptions.Value;
        var now = (options.TimeProvider ?? TimeProvider.System).GetUtcNow();
        cache.Set(CacheKeys.UserAccessChanged(userId), now, options.ValidationInterval + TimeSpan.FromMinutes(1));
    }

    // A cookie records its issue time in whole seconds, rounded down, so a cookie issued
    // in the same second as the change counts as older than the change.
    public bool ChangedSince(string userId, DateTimeOffset issuedUtc) =>
        cache.TryGetValue(CacheKeys.UserAccessChanged(userId), out DateTimeOffset changedUtc)
        && issuedUtc <= changedUtc;
}
