namespace FWU.Exam.Management.Domain.Exceptions;

/// <summary>
/// Thrown when saving a student registration would touch a login account that does not
/// belong to that registration: the email is already used by another account, or the
/// linked account holds a non-student role. The message is safe to show to the user.
/// </summary>
public sealed class StudentAccountConflictException(string message) : InvalidOperationException(message);
