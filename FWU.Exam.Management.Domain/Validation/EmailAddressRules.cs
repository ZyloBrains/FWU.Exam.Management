using System.Net.Mail;

namespace FWU.Exam.Management.Domain.Validation;

/// <summary>
/// The email check for addresses typed by students and applicants. The older pattern
/// (something@something.something) accepted markup such as
/// <c>&lt;img/src/onerror=...&gt;@a.bc</c>, which then travelled to admin pages.
/// </summary>
public static class EmailAddressRules
{
    public const int MaxLength = 254;

    // Legal in rare, quoted forms of an address; never needed by a real mailbox here,
    // and each one is useful for breaking out of HTML or a header.
    private static readonly char[] ForbiddenCharacters =
        ['<', '>', '"', '\'', '`', '(', ')', '[', ']', '\\', ',', ';', ':'];

    public static bool IsValid(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;

        var value = email.Trim();
        if (value.Length > MaxLength) return false;
        if (value.IndexOfAny(ForbiddenCharacters) >= 0) return false;
        if (value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) return false;

        // The parser must agree that the whole text is the address, with no display name.
        if (!MailAddress.TryCreate(value, out var parsed) || !string.Equals(parsed.Address, value, StringComparison.Ordinal))
            return false;

        var at = value.LastIndexOf('@');
        if (at <= 0 || value.IndexOf('@') != at) return false;

        var domain = value[(at + 1)..];
        return domain.Contains('.')
            && !domain.StartsWith('.')
            && !domain.EndsWith('.')
            && !domain.Contains("..", StringComparison.Ordinal);
    }
}
