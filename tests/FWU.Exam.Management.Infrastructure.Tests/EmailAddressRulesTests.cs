using FWU.Exam.Management.Domain.Validation;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Audit C8: a student's profile email is copied to their registration and shown on
/// admin pages, so it must be an address and nothing else.
/// </summary>
public class EmailAddressRulesTests
{
    [Theory]
    [InlineData("student@example.com")]
    [InlineData("first.last+exam@fwu.edu.np")]
    [InlineData("a_b-c@mail.example.org")]
    [InlineData("  padded@example.com  ")]
    public void AcceptsOrdinaryAddresses(string email) => Assert.True(EmailAddressRules.IsValid(email));

    [Theory]
    [InlineData("<img/src/onerror=alert(1)>@a.bc")]     // the payload from the audit
    [InlineData("\"><script>alert(1)</script>@a.bc")]
    [InlineData("a'onmouseover='x@a.bc")]
    [InlineData("`x`@a.bc")]
    [InlineData("Name <student@example.com>")]
    [InlineData("student@example.com, other@example.com")]
    [InlineData("student@@example.com")]
    [InlineData("student@example")]
    [InlineData("student@.example.com")]
    [InlineData("student@example..com")]
    [InlineData("student@example.com.")]
    [InlineData("stu dent@example.com")]
    [InlineData("student@example.com\r\nBcc: someone@example.com")]
    [InlineData("@example.com")]
    [InlineData("student")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void RejectsEverythingElse(string? email) => Assert.False(EmailAddressRules.IsValid(email));

    [Fact]
    public void RejectsAnAddressLongerThanTheLimit()
    {
        var email = new string('a', EmailAddressRules.MaxLength) + "@example.com";

        Assert.False(EmailAddressRules.IsValid(email));
    }
}
