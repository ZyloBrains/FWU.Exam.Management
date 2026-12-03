namespace FWU.Exam.Management.Domain.Validation;

/// <summary>
/// The SMS and email gateway address is stored in the database and every message is
/// posted to it with the gateway key in a header. It may therefore only ever point at
/// the provider itself: an address anywhere else would hand over the key and every
/// message, password-reset links included.
/// </summary>
public static class MessagingGatewayRules
{
    /// <summary>The provider's hosts. Add a host here if the provider moves.</summary>
    public static readonly IReadOnlyList<string> AllowedHosts = ["message.gumpnow.com"];

    public static string NotAllowedMessage =>
        $"The API URL must be an https address at {string.Join(" or ", AllowedHosts)}.";

    public static bool IsAllowedUrl(string? url) => TryGetAllowedUri(url, out _);

    public static bool TryGetAllowedUri(string? url, out Uri? uri)
    {
        uri = null;

        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed)
            || parsed.Scheme != Uri.UriSchemeHttps
            || !parsed.IsDefaultPort
            || !string.IsNullOrEmpty(parsed.UserInfo)
            || !AllowedHosts.Contains(parsed.Host, StringComparer.OrdinalIgnoreCase))
            return false;

        uri = parsed;
        return true;
    }
}
