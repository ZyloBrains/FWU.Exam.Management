namespace FWU.Exam.Management.Domain.Helpers;

/// <summary>
/// Nepal (Asia/Kathmandu, UTC+05:45) clock helpers.
///
/// Exam-schedule date checks must use these helpers instead of <see cref="DateTime.Today"/>.
/// <see cref="DateTime.Today"/> reflects the timezone of the machine running the app, which is
/// UTC on production servers. That makes a schedule appear active until 05:45 the next morning
/// in Nepal.
/// </summary>
public static class NepalTime
{
    /// <summary>The Nepal timezone, resolved from the OS or falling back to a fixed +05:45 zone.</summary>
    public static TimeZoneInfo Zone { get; } = ResolveZone();

    /// <summary>Current Nepal wall-clock time.</summary>
    public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone);

    /// <summary>Current calendar date in Nepal.</summary>
    public static DateOnly Today => DateOnly.FromDateTime(Now);

    /// <summary>Start of the current Nepal calendar day, suitable for date comparisons in EF queries.</summary>
    public static DateTime TodayStart => Today.ToDateTime(TimeOnly.MinValue);

    /// <summary>
    /// Converts a UTC instant to its Nepal calendar date. Unspecified values are treated as UTC
    /// because persisted timestamps in this application are stored in UTC.
    /// </summary>
    public static DateOnly DateInNepal(DateTime utc)
    {
        var utcValue = utc.Kind switch
        {
            DateTimeKind.Utc => utc,
            DateTimeKind.Local => utc.ToUniversalTime(),
            _ => DateTime.SpecifyKind(utc, DateTimeKind.Utc)
        };

        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcValue, Zone));
    }

    private static TimeZoneInfo ResolveZone()
    {
        // "Asia/Kathmandu" is the IANA id used on Linux/containers; Windows uses
        // "Nepal Standard Time". Try both so the same code works on any host.
        foreach (var id in new[] { "Asia/Kathmandu", "Nepal Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        // Nepal has never observed DST, so a fixed +05:45 zone is a safe fallback.
        return TimeZoneInfo.CreateCustomTimeZone(
            "Nepal Standard Time",
            TimeSpan.FromMinutes(345),
            "Nepal Time",
            "Nepal Time");
    }
}
