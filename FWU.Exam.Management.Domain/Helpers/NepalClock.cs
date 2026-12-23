namespace FWU.Exam.Management.Domain.Helpers;

/// <summary>
/// The calendar date in Nepal (UTC+05:45, no daylight saving). Exam deadlines are Nepal
/// dates, but the production server runs on UTC, where the date changes 5 h 45 min later.
/// </summary>
public static class NepalClock
{
    private static readonly TimeSpan Offset = new(5, 45, 0);

    public static DateOnly Today => DateAt(DateTime.UtcNow);

    public static DateOnly DateAt(DateTime utc) => DateOnly.FromDateTime(utc + Offset);
}
