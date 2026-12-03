using System.Net;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Validation;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Audit H7: the gateway address is a setting, and the gateway key is sent to it with
/// every message. It may only point at the provider.
/// </summary>
public class MessagingGatewayRulesTests
{
    [Theory]
    [InlineData("https://message.gumpnow.com/api/v1/sms/send/")]
    [InlineData("https://message.gumpnow.com/api/v1/email/send/")]
    [InlineData("https://MESSAGE.GUMPNOW.COM/api/v1/sms/send/")]
    [InlineData("  https://message.gumpnow.com/api/v1/sms/send/  ")]
    [InlineData("https://message.gumpnow.com:443/api/v1/sms/send/")]
    public void IsAllowedUrl_AcceptsTheProvider(string url)
    {
        Assert.True(MessagingGatewayRules.IsAllowedUrl(url));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("message.gumpnow.com/api/v1/sms/send/")]
    [InlineData("http://message.gumpnow.com/api/v1/sms/send/")]
    [InlineData("https://message.gumpnow.com:8443/api/v1/sms/send/")]
    [InlineData("https://attacker.example/api/v1/sms/send/")]
    [InlineData("https://message.gumpnow.com.attacker.example/api/v1/sms/send/")]
    [InlineData("https://attacker.example/message.gumpnow.com/")]
    [InlineData("https://message.gumpnow.com@attacker.example/api/")]
    [InlineData("https://user:pass@message.gumpnow.com/api/")]
    [InlineData("https://gumpnow.com/api/")]
    [InlineData("https://xmessage.gumpnow.com/api/")]
    [InlineData("https://message.gumpnow.com./api/")]
    [InlineData("https://127.0.0.1/api/")]
    [InlineData("https://localhost/api/")]
    [InlineData("https://169.254.169.254/latest/meta-data/")]
    [InlineData("file:///c:/inetpub/wwwroot/appsettings.json")]
    [InlineData("ftp://message.gumpnow.com/")]
    public void IsAllowedUrl_RejectsEverythingElse(string? url)
    {
        Assert.False(MessagingGatewayRules.IsAllowedUrl(url));
    }

    // Records what would have gone out, without a network.
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        }
    }

    private static TestDb CreateDb(string smsUrl, string emailUrl) => new(TestTenantContext.Standard(), ctx =>
    {
        TestData.SeedBase(ctx);
        ctx.SmsConfigurations.Add(new SmsConfiguration { ApiUrl = smsUrl, ApiKey = "sms-secret", IsActive = true });
        ctx.GumpNowEmailConfigurations.Add(new GumpNowEmailConfiguration { ApiUrl = emailUrl, ApiKey = "email-secret", FromAddr = "exam@fwu.edu.np", IsActive = true });
    });

    [Fact]
    public async Task Sms_IsNeverPostedToAnAddressThatIsNotTheProviders()
    {
        using var db = CreateDb("https://attacker.example/collect", "https://message.gumpnow.com/api/v1/email/send/");
        var handler = new RecordingHandler();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new SmsService(db.Context, new HttpClient(handler)).SendSmsAsync("9812345678", "Your password is 2062-01-01"));

        Assert.Empty(handler.Requests);
        var log = await db.Context.SmsLogs.SingleAsync();
        Assert.Equal("Failed", log.Status);
    }

    [Fact]
    public async Task Sms_GoesToTheProviderWithItsKey()
    {
        using var db = CreateDb("https://message.gumpnow.com/api/v1/sms/send/", "https://message.gumpnow.com/api/v1/email/send/");
        var handler = new RecordingHandler();

        await new SmsService(db.Context, new HttpClient(handler)).SendSmsAsync("9812345678", "Hello");

        var request = Assert.Single(handler.Requests);
        Assert.Equal("message.gumpnow.com", request.RequestUri!.Host);
        Assert.Equal("sms-secret", request.Headers.GetValues("x-gumpnow-auth").Single());
        Assert.Equal("Success", (await db.Context.SmsLogs.SingleAsync()).Status);
    }

    [Fact]
    public async Task Email_IsNeverPostedToAnAddressThatIsNotTheProviders()
    {
        using var db = CreateDb("https://message.gumpnow.com/api/v1/sms/send/", "https://message.gumpnow.com.attacker.example/api/v1/email/send/");
        var handler = new RecordingHandler();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new GumpNowEmailService(db.Context, new HttpClient(handler))
                .SendHtmlEmailAsync("admin@fwu.edu.np", "Reset your password", "<a href=\"https://exam.fwu.edu.np/reset?code=abc\">Reset</a>"));

        Assert.Empty(handler.Requests);
        Assert.Equal("Failed", (await db.Context.GumpNowEmailLogs.SingleAsync()).Status);
    }
}
