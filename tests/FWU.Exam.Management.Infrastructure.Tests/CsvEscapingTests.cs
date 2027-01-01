using FWU.Exam.Management.Domain.Extensions;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

// Readiness audit (SEC-9): new tests.
/// <summary>
/// The CSV exports are opened in Excel by office staff and carry values typed by
/// applicants and students. A value that starts like a formula must arrive as text.
/// </summary>
public class CsvEscapingTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("Sita Kumari Joshi", "Sita Kumari Joshi")]
    [InlineData("Joshi, Sita", "\"Joshi, Sita\"")]
    [InlineData("He said \"yes\"", "\"He said \"\"yes\"\"\"")]
    [InlineData("line one\nline two", "\"line one\nline two\"")]
    [InlineData("line one\rline two", "\"line one\rline two\"")]
    public void OrdinaryValues_AreQuotedOnlyWhenTheyNeedIt(string? value, string expected)
    {
        Assert.Equal(expected, value.EscapeCsv());
    }

    [Theory]
    [InlineData("=HYPERLINK(\"http://example.invalid\",\"x\")", "\"'=HYPERLINK(\"\"http://example.invalid\"\",\"\"x\"\")\"")]
    [InlineData("=1+1", "\"'=1+1\"")]
    [InlineData("@SUM(A1:A9)", "\"'@SUM(A1:A9)\"")]
    [InlineData("+cmd|' /C calc'!A0", "\"'+cmd|' /C calc'!A0\"")]
    [InlineData("-2+3+cmd|' /C calc'!A0", "\"'-2+3+cmd|' /C calc'!A0\"")]
    [InlineData("\t=1+1", "\"'\t=1+1\"")]
    [InlineData("\r=1+1", "\"'\r=1+1\"")]
    public void ValuesThatStartLikeAFormula_AreWrittenAsText(string value, string expected)
    {
        Assert.Equal(expected, value.EscapeCsv());
    }

    [Theory]
    [InlineData("+977 9812345678")]
    [InlineData("+9779812345678")]
    [InlineData("-5")]
    [InlineData("-12.5")]
    [InlineData("+ (977) 98 1234")]
    public void PhoneNumbersAndSignedNumbers_AreLeftAlone(string value)
    {
        Assert.Equal(value, value.EscapeCsv());
    }
}
