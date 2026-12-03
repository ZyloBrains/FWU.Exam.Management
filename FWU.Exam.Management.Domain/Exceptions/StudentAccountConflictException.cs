namespace FWU.Exam.Management.Domain.Exceptions;

/// <summary>
/// Thrown when saving a student registration would touch a login account that does not
/// belong to that registration: the email is already used by another account, the
/// registration number is also carried by another registration, the login name is already
/// taken, or the linked account holds a non-student role. The message is safe to show to
/// the user.
/// </summary>
public sealed class StudentAccountConflictException(string message, string? field = null) : InvalidOperationException(message)
{
    /// <summary>The form field the message is about, or null when it concerns the registration as a whole.</summary>
    public string? Field { get; } = field;
}
