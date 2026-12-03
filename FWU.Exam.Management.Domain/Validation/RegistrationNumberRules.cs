namespace FWU.Exam.Management.Domain.Validation;

/// <summary>
/// What a registration number may look like. A registration number is unique across the
/// whole system and is the student's login name, so it is kept to characters a login name
/// can hold and that compare the same way everywhere: ASCII letters and digits, plus
/// '-', '.' and '_'. Anything else (an email address, spaces, look-alike Unicode letters)
/// could name an account it does not belong to.
/// </summary>
public static class RegistrationNumberRules
{
    public const int MaxLength = 50;

    public static bool IsWellFormed(string? registrationNumber)
    {
        if (string.IsNullOrEmpty(registrationNumber) || registrationNumber.Length > MaxLength)
            return false;

        if (!char.IsAsciiLetterOrDigit(registrationNumber[0]))
            return false;

        foreach (var c in registrationNumber)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '-' && c != '.' && c != '_')
                return false;
        }

        return true;
    }
}
