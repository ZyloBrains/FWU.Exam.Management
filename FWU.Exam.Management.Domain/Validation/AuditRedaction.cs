namespace FWU.Exam.Management.Domain.Validation;

/// <summary>
/// The audit log records the old and new value of every changed column, and it can be
/// read by tenant admins. Values that are credentials are recorded as changed without
/// being written down, and tables that only carry tokens or message text are skipped.
/// </summary>
public static class AuditRedaction
{
    /// <summary>What is stored and shown in place of a secret value.</summary>
    public const string Mask = "***";

    private static readonly HashSet<string> SecretFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "PasswordHash", "SecurityStamp", "ConcurrencyStamp",
        "ApiKey", "SecretKey", "AuthorizationKey", "ProviderKey"
    };

    // Entities with nothing but secrets or message bodies in them: sign-in tokens, and
    // the SMS and email logs (credential messages and reset links go through those).
    private static readonly HashSet<string> SkippedEntities = new(StringComparer.OrdinalIgnoreCase)
    {
        "IdentityUserToken<string>", "IdentityUserToken", "SmsLog", "GumpNowEmailLog"
    };

    /// <summary>True for a column whose value must never be written to the audit log.</summary>
    public static bool IsSecretField(string? fieldName) =>
        !string.IsNullOrEmpty(fieldName)
        && (SecretFields.Contains(fieldName)
            || fieldName.Contains("Password", StringComparison.OrdinalIgnoreCase)
            || fieldName.Contains("Secret", StringComparison.OrdinalIgnoreCase));

    /// <summary>True for an entity that is left out of the audit log altogether.</summary>
    public static bool IsSkippedEntity(string? entityName) =>
        !string.IsNullOrEmpty(entityName) && SkippedEntities.Contains(entityName);

    /// <summary>The value to record: the mask for a secret that has a value, otherwise the value itself.</summary>
    public static object? Redact(string? fieldName, object? value) =>
        value != null && IsSecretField(fieldName) ? Mask : value;
}
