namespace FWU.Exam.Management.Domain.Extensions;

public static class StringExtensions
{
    public static string GetInitials(this string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 1) 
            return words[0][0].ToString().ToUpperInvariant();
        if (words.Length == 2)
            return string.Concat(words[0][0], words[1][0]).ToUpperInvariant();
        return string.Concat(words[0][0], words[^1][0]).ToUpperInvariant();
    }

    public static string GetFullName(this string? firstName, string? lastName)
    {
        return string.Join(" ", new[] { firstName?.Trim(), lastName?.Trim() }
            .Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    public static string GetFullName(this string? firstName, string? middleName, string? lastName)
    {
        if (string.IsNullOrWhiteSpace(middleName))
            return GetFullName(firstName, lastName);
        return string.Join(" ", new[] { firstName?.Trim(), middleName?.Trim(), lastName?.Trim() }
            .Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    public static string EscapeCsv(this string? field)
    {
        if (string.IsNullOrEmpty(field)) return "";

        // Readiness audit (SEC-9): formula injection through exported CSV files.
        // A spreadsheet runs a cell that starts with = + - @ (or a tab / carriage return
        // before one) as a formula. Values typed by applicants and students end up in the
        // exports staff open in Excel, so such a value is written as text: a leading
        // apostrophe, inside quotes. Plain numbers and phone numbers (-5, +977 98...) are
        // left as they are.
        if (StartsLikeFormula(field))
            return $"\"'{field.Replace("\"", "\"\"")}\"";

        // Readiness audit (SEC-9): a carriage return now puts the value in quotes too, as a
        // line feed already did.
        if (field.Contains(',') || field.Contains('"') || field.Contains('\n') || field.Contains('\r'))
            return $"\"{field.Replace("\"", "\"\"")}\"";
        return field;
    }

    // Readiness audit (SEC-9): decides for EscapeCsv above which values are written as text.
    private static bool StartsLikeFormula(string field)
    {
        switch (field[0])
        {
            case '=':
            case '@':
            case '\t':
            case '\r':
                return true;
            case '+':
            case '-':
                // "+977 9812345678", "-5", "-12.5" hold nothing a spreadsheet can execute.
                for (var i = 1; i < field.Length; i++)
                {
                    var c = field[i];
                    if (!(char.IsAsciiDigit(c) || c == ' ' || c == '.' || c == '(' || c == ')'))
                        return true;
                }
                return false;
            default:
                return false;
        }
    }
}
