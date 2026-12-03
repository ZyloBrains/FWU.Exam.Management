using FWU.Exam.Management.Web.Helpers;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Audit H8: notice content is HTML written by a tenant admin and opened by SuperAdmins.
/// Formatting stays; anything that can run script or collect input goes.
/// </summary>
public class NoticeHtmlTests
{
    private static string Clean(string html) => NoticeHtml.CreateSanitizer().Sanitize(html);

    [Theory]
    [InlineData("<img src=x onerror=alert(1)>", "onerror")]
    [InlineData("<p onclick=\"steal()\">Hello</p>", "onclick")]
    [InlineData("<script>alert(1)</script><p>Hello</p>", "script")]
    [InlineData("<a href=\"javascript:alert(1)\">open</a>", "javascript")]
    [InlineData("<a href=\"JaVaScRiPt:alert(1)\">open</a>", "alert")]
    [InlineData("<a href=\"data:text/html,<script>alert(1)</script>\">open</a>", "data:")]
    [InlineData("<iframe src=\"https://evil.example\"></iframe>", "iframe")]
    [InlineData("<svg onload=alert(1)></svg>", "onload")]
    [InlineData("<object data=\"https://evil.example/x.swf\"></object>", "object")]
    [InlineData("<embed src=\"https://evil.example/x.swf\">", "embed")]
    [InlineData("<meta http-equiv=\"refresh\" content=\"0;url=https://evil.example\">", "meta")]
    [InlineData("<base href=\"https://evil.example/\">", "base")]
    [InlineData("<link rel=\"stylesheet\" href=\"https://evil.example/x.css\">", "link")]
    [InlineData("<style>body{background:url(javascript:alert(1))}</style>", "style")]
    [InlineData("<div style=\"background:url(javascript:alert(1))\">x</div>", "javascript")]
    [InlineData("<form action=\"https://evil.example\"><input name=\"password\"><button>Sign in</button></form>", "form")]
    [InlineData("<form action=\"https://evil.example\"><input name=\"password\"></form>", "input")]
    [InlineData("<textarea name=\"x\"></textarea>", "textarea")]
    [InlineData("<math><mtext><script>alert(1)</script></mtext></math>", "script")]
    public void Sanitize_RemovesAnythingThatCanRunScriptOrCollectInput(string html, string mustNotContain)
    {
        Assert.DoesNotContain(mustNotContain, Clean(html), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Sanitize_KeepsOrdinaryFormatting()
    {
        var cleaned = Clean(
            "<h2>Exam notice</h2><p><strong>Forms</strong> close on <em>Monday</em>.</p>" +
            "<ul><li>Bring your admit card</li></ul>" +
            "<table><tr><td>BBA</td><td>10:00</td></tr></table>" +
            "<a href=\"https://fwu.edu.np/notice\">Details</a> <a href=\"mailto:exam@fwu.edu.np\">Email us</a>");

        Assert.Contains("<h2>Exam notice</h2>", cleaned);
        Assert.Contains("<strong>Forms</strong>", cleaned);
        Assert.Contains("<em>Monday</em>", cleaned);
        Assert.Contains("<li>Bring your admit card</li>", cleaned);
        Assert.Contains("<td>BBA</td>", cleaned);
        Assert.Contains("href=\"https://fwu.edu.np/notice\"", cleaned);
        Assert.Contains("href=\"mailto:exam@fwu.edu.np\"", cleaned);
    }

    [Fact]
    public void Sanitize_KeepsTheTextAroundWhatItRemoves()
    {
        var cleaned = Clean("<p>Results are out.<script>alert(1)</script></p><img src=x onerror=alert(1)>");

        Assert.Contains("Results are out.", cleaned);
        Assert.DoesNotContain("alert", cleaned);
    }

    [Fact]
    public void Sanitize_LeavesPlainTextAlone()
    {
        Assert.Equal("Exam forms close on Monday at 5 pm.", Clean("Exam forms close on Monday at 5 pm."));
    }

    [Fact]
    public void Sanitize_ANoticeThatIsOnlyScriptBecomesEmpty()
    {
        Assert.True(string.IsNullOrWhiteSpace(Clean("<script>alert(1)</script>")));
    }
}
