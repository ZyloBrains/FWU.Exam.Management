using FWU.Exam.Management.Infrastructure.Services.Identity;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

public class AccountLockoutPolicyTests
{
    [Fact]
    public void FailedAttemptWindowExpiresAtFifteenMinutes()
    {
        var startedAt = DateTimeOffset.UtcNow;

        Assert.False(AccountLockoutPolicy.IsFailedAttemptWindowExpired(
            startedAt,
            startedAt.AddMinutes(14).AddSeconds(59)));
        Assert.True(AccountLockoutPolicy.IsFailedAttemptWindowExpired(
            startedAt,
            startedAt.AddMinutes(15)));
    }

    [Fact]
    public void LockoutCountIncreasesOnlyWithinTwentyFourHours()
    {
        var lastLockoutAt = DateTimeOffset.UtcNow;

        Assert.Equal(2, AccountLockoutPolicy.GetNextLockoutCount(
            1,
            lastLockoutAt,
            lastLockoutAt.AddHours(23)));
        Assert.Equal(1, AccountLockoutPolicy.GetNextLockoutCount(
            2,
            lastLockoutAt,
            lastLockoutAt.AddHours(24)));
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(2, 15)]
    [InlineData(3, 30)]
    [InlineData(10, 30)]
    public void LockoutDurationEscalatesAndCaps(int lockoutCount, int expectedMinutes)
    {
        Assert.Equal(
            TimeSpan.FromMinutes(expectedMinutes),
            AccountLockoutPolicy.GetLockoutDuration(lockoutCount));
    }
}
