namespace FWU.Exam.Management.Infrastructure.Services.Identity;

public static class AccountLockoutPolicy
{
    public static readonly TimeSpan FailedAttemptWindow = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan EscalationWindow = TimeSpan.FromHours(24);

    public static bool IsFailedAttemptWindowExpired(DateTimeOffset? windowStartedAtUtc, DateTimeOffset now)
    {
        return windowStartedAtUtc is null || now >= windowStartedAtUtc.Value + FailedAttemptWindow;
    }

    public static int GetNextLockoutCount(int previousLockoutCount, DateTimeOffset? lastLockoutAtUtc, DateTimeOffset now)
    {
        return lastLockoutAtUtc is not null
            && now < lastLockoutAtUtc.Value + EscalationWindow
            ? previousLockoutCount + 1
            : 1;
    }

    public static TimeSpan GetLockoutDuration(int lockoutCount)
    {
        return lockoutCount switch
        {
            <= 1 => TimeSpan.FromMinutes(5),
            2 => TimeSpan.FromMinutes(15),
            _ => TimeSpan.FromMinutes(30)
        };
    }
}
