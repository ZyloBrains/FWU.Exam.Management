using System.Globalization;
using FWU.Exam.Management.Domain.Helpers;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

public class NepalTimeTests
{
    [Theory]
    [InlineData("2026-12-01T18:14:59Z", "2026-12-01")]
    [InlineData("2026-12-01T18:15:00Z", "2026-12-02")]
    [InlineData("2026-12-02T18:15:00Z", "2026-12-03")]
    public void DateInNepal_RollsOverAtNepalMidnight(string utcIso, string expectedDate)
    {
        var utc = DateTimeOffset.Parse(utcIso, CultureInfo.InvariantCulture).UtcDateTime;

        Assert.Equal(DateOnly.Parse(expectedDate), NepalTime.DateInNepal(utc));
    }

    [Fact]
    public void Today_MatchesCurrentNepalCalendarDate()
    {
        var expected = NepalTime.DateInNepal(DateTime.UtcNow);

        Assert.Equal(expected, NepalTime.Today);
    }
}
