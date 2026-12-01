using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data.Models;
using FWU.Exam.Management.Web.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

public class AccountLockoutUserManagerTests
{
    [Fact]
    public async Task AccessFailedAsync_ResetsExpiredFailureWindowAndEscalatesPersistentLockouts()
    {
        using var connection = new SqliteConnection("DataSource=:memory:;Foreign Keys=False");
        await connection.OpenAsync();
        using var provider = BuildProvider(connection);

        string userId;
        using (var scope = provider.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser
            {
                UserName = "lockout-test",
                Email = "lockout-test@example.com",
                LockoutEnabled = true,
                IsActive = true,
                AccessFailedCount = 4,
                FailedLoginWindowStartedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-16)
            };
            Assert.True((await userManager.CreateAsync(user)).Succeeded);
            userId = user.Id;

            Assert.True((await userManager.AccessFailedAsync(user)).Succeeded);
            Assert.Equal(1, user.AccessFailedCount);
            Assert.NotNull(user.FailedLoginWindowStartedAtUtc);
            Assert.False(await userManager.IsLockedOutAsync(user));

            Assert.True((await userManager.ResetAccessFailedCountAsync(user)).Succeeded);
            Assert.Equal(0, user.AccessFailedCount);
            Assert.Null(user.FailedLoginWindowStartedAtUtc);
        }

        using (var scope = provider.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await userManager.FindByIdAsync(userId);
            Assert.NotNull(user);

            await FailAttemptsAsync(userManager, user, 5);
            Assert.Equal(1, user.RecentLockoutCount);
            AssertLockoutDuration(await userManager.GetLockoutEndDateAsync(user), 5);

            Assert.True((await userManager.SetLockoutEndDateAsync(
                user,
                DateTimeOffset.UtcNow.AddSeconds(-1))).Succeeded);
        }

        using (var scope = provider.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await userManager.FindByIdAsync(userId);
            Assert.NotNull(user);

            await FailAttemptsAsync(userManager, user, 5);
            Assert.Equal(2, user.RecentLockoutCount);
            AssertLockoutDuration(await userManager.GetLockoutEndDateAsync(user), 15);

            Assert.True((await userManager.SetLockoutEndDateAsync(
                user,
                DateTimeOffset.UtcNow.AddSeconds(-1))).Succeeded);
        }

        using (var scope = provider.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await userManager.FindByIdAsync(userId);
            Assert.NotNull(user);

            await FailAttemptsAsync(userManager, user, 5);
            Assert.Equal(3, user.RecentLockoutCount);
            AssertLockoutDuration(await userManager.GetLockoutEndDateAsync(user), 30);

            Assert.True((await userManager.SetLockoutEndDateAsync(
                user,
                DateTimeOffset.UtcNow.AddSeconds(-1))).Succeeded);
        }

        using (var scope = provider.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await userManager.FindByIdAsync(userId);
            Assert.NotNull(user);

            await FailAttemptsAsync(userManager, user, 5);
            Assert.Equal(4, user.RecentLockoutCount);
            AssertLockoutDuration(await userManager.GetLockoutEndDateAsync(user), 30);
        }
    }

    private static async Task FailAttemptsAsync(UserManager<AppUser> userManager, AppUser user, int attempts)
    {
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            Assert.True((await userManager.AccessFailedAsync(user)).Succeeded);
        }

        Assert.True(await userManager.IsLockedOutAsync(user));
        Assert.Equal(0, user.AccessFailedCount);
    }

    private static void AssertLockoutDuration(DateTimeOffset? lockoutEnd, int expectedMinutes)
    {
        Assert.NotNull(lockoutEnd);
        var remaining = lockoutEnd.Value - DateTimeOffset.UtcNow;
        Assert.InRange(remaining.TotalMinutes, expectedMinutes - 0.1, expectedMinutes + 0.1);
    }

    private static ServiceProvider BuildProvider(SqliteConnection connection)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connection));
        services.AddIdentityCore<AppUser>(options =>
            {
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddUserManager<AccountLockoutUserManager>();

        using (var context = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options))
        {
            context.Database.EnsureCreated();
        }

        return services.BuildServiceProvider();
    }
}
