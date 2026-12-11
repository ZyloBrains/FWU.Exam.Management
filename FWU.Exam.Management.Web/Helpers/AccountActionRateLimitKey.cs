using Microsoft.AspNetCore.Http;

namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// Builds the account-and-client partition key used by authentication rate limits.
/// Including the client IP prevents an attacker from bypassing the limit by
/// cycling through different email addresses or registration numbers.
/// </summary>
public static class AccountActionRateLimitKey
{
    public static string Build(HttpContext context)
    {
        var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var prefix = $"ip:{ip}";

        if (context.Request.HasFormContentType)
        {
            var identifier = context.Request.Form["Input.EmailOrRegNumber"].FirstOrDefault()
                             ?? context.Request.Form["Input.Email"].FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(identifier))
            {
                return $"{prefix}:account:{identifier.Trim().ToUpperInvariant()}";
            }
        }

        return $"{prefix}:anonymous";
    }
}
