using System.Net;
using FWU.Exam.Management.Web.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

public class AccountActionRateLimitKeyTests
{
    private const string Ip1 = "192.168.1.10";
    private const string Ip2 = "192.168.1.11";
    private const string Email = "student@example.com";

    [Fact]
    public void SameAccountAndIp_ProducesSameKey()
    {
        var first = AccountActionRateLimitKey.Build(CreateContext(Ip1, "Input.EmailOrRegNumber", Email));
        var second = AccountActionRateLimitKey.Build(CreateContext(Ip1, "Input.EmailOrRegNumber", Email));

        Assert.Equal(first, second);
    }

    [Fact]
    public void DifferentAccountOrIp_ProducesDifferentKey()
    {
        var baseKey = AccountActionRateLimitKey.Build(CreateContext(Ip1, "Input.EmailOrRegNumber", Email));
        var otherAccount = AccountActionRateLimitKey.Build(CreateContext(Ip1, "Input.EmailOrRegNumber", "other@example.com"));
        var otherIp = AccountActionRateLimitKey.Build(CreateContext(Ip2, "Input.EmailOrRegNumber", Email));

        Assert.NotEqual(baseKey, otherAccount);
        Assert.NotEqual(baseKey, otherIp);
    }

    [Fact]
    public void IdentifierIsTrimmedAndCaseInsensitive()
    {
        var normalized = AccountActionRateLimitKey.Build(CreateContext(Ip1, "Input.EmailOrRegNumber", Email));
        var mixedCase = AccountActionRateLimitKey.Build(CreateContext(Ip1, "Input.EmailOrRegNumber", "  STUDENT@EXAMPLE.COM  "));

        Assert.Equal(normalized, mixedCase);
    }

    [Fact]
    public void ForgotPasswordFormField_IsUsedWhenLoginFieldMissing()
    {
        var key = AccountActionRateLimitKey.Build(CreateContext(Ip1, "Input.Email", Email));

        Assert.Equal($"ip:{Ip1}:account:{Email.ToUpperInvariant()}", key);
    }

    [Fact]
    public void RequestWithoutIdentifier_UsesIpOnly()
    {
        var withoutForm = new DefaultHttpContext();
        withoutForm.Connection.RemoteIpAddress = IPAddress.Parse(Ip1);

        var key = AccountActionRateLimitKey.Build(withoutForm);

        Assert.Equal($"ip:{Ip1}:anonymous", key);
    }

    [Fact]
    public void UnknownIp_UsesStableFallback()
    {
        var key = AccountActionRateLimitKey.Build(CreateContext(null, "Input.EmailOrRegNumber", Email));

        Assert.Equal($"ip:unknown:account:{Email.ToUpperInvariant()}", key);
    }

    private static DefaultHttpContext CreateContext(string? ip, string field, string value)
    {
        var context = new DefaultHttpContext();
        if (ip != null)
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        }

        context.Request.Form = new FormCollection(new Dictionary<string, StringValues>
        {
            [field] = value
        });
        return context;
    }
}
