using FWU.Exam.Management.Domain.Enums;

namespace FWU.Exam.Management.Domain.Constants;

/// <summary>The three parts of a subject's marks that can each carry a <see cref="MarkStatus"/>.</summary>
public enum MarkComponent
{
    Theory,
    Practical,
    Internal
}

/// <summary>
/// How mark statuses are written, read and combined. These are the FWUEMIS rules:
/// the token is the grade letter, the grade point is 0, the subject is failed, and
/// when more than one component has a status the one FWUEMIS applied last wins.
/// </summary>
public static class MarkStatusRules
{
    /// <summary>The statuses that are not <see cref="MarkStatus.Normal"/>, in display order.</summary>
    public static IReadOnlyList<MarkStatus> Tokens { get; } =
    [
        MarkStatus.Absent,
        MarkStatus.Expelled,
        MarkStatus.NotQualified,
        MarkStatus.Withheld
    ];

    /// <summary>The grade letter FWUEMIS wrote for the status; null for <see cref="MarkStatus.Normal"/>.</summary>
    public static string? Token(MarkStatus status) => status switch
    {
        MarkStatus.Absent => "Abs",
        MarkStatus.Expelled => "Exp",
        MarkStatus.NotQualified => "NQ",
        MarkStatus.Withheld => "WH",
        _ => null
    };

    /// <summary>What a person reads: "Absent", "Expelled", "Not qualified", "Withheld".</summary>
    public static string DisplayName(MarkStatus status) => status switch
    {
        MarkStatus.Absent => "Absent",
        MarkStatus.Expelled => "Expelled",
        MarkStatus.NotQualified => "Not qualified",
        MarkStatus.Withheld => "Withheld",
        _ => "Marks"
    };

    /// <summary>
    /// Reads a status from a token, a display name or an enum name, in any case and
    /// with the spellings FWUEMIS data uses (<c>ab</c>, <c>abs</c>, <c>ex</c>, <c>exp</c>,
    /// <c>nq</c>, <c>wh</c>). Blank text and numbers are not a status.
    /// </summary>
    public static bool TryParse(string? text, out MarkStatus status)
    {
        status = MarkStatus.Normal;
        if (string.IsNullOrWhiteSpace(text)) return false;

        switch (text.Trim().ToLowerInvariant())
        {
            case "abs":
            case "ab":
            case "absent":
                status = MarkStatus.Absent;
                return true;
            case "exp":
            case "ex":
            case "expelled":
                status = MarkStatus.Expelled;
                return true;
            case "nq":
            case "not qualified":
            case "notqualified":
                status = MarkStatus.NotQualified;
                return true;
            case "wh":
            case "withheld":
            case "with held":
                status = MarkStatus.Withheld;
                return true;
            case "normal":
            case "marks":
                status = MarkStatus.Normal;
                return true;
            default:
                return false;
        }
    }

    /// <summary>True when the text is one of the tokens (Abs, Exp, NQ, WH) rather than a grade.</summary>
    public static bool IsToken(string? gradeLetter) =>
        TryParse(gradeLetter, out var status) && status != MarkStatus.Normal;

    /// <summary>
    /// The status of the whole subject from its components. FWUEMIS set Abs, then Exp,
    /// then NQ, then WH, each overwriting the last, so Withheld beats Not qualified,
    /// which beats Expelled, which beats Absent.
    /// </summary>
    public static MarkStatus Combine(MarkStatus theory, MarkStatus practical, MarkStatus internalMarks)
    {
        MarkStatus[] all = [theory, practical, internalMarks];
        if (all.Contains(MarkStatus.Withheld)) return MarkStatus.Withheld;
        if (all.Contains(MarkStatus.NotQualified)) return MarkStatus.NotQualified;
        if (all.Contains(MarkStatus.Expelled)) return MarkStatus.Expelled;
        if (all.Contains(MarkStatus.Absent)) return MarkStatus.Absent;
        return MarkStatus.Normal;
    }

    /// <summary>
    /// The statuses a component may carry. FWUEMIS recorded absence and expulsion on
    /// the theory paper and absence, not qualified and withheld on the practical and
    /// internal marks; withheld is allowed on theory too, since the office enters it.
    /// </summary>
    public static IReadOnlyList<MarkStatus> AllowedFor(MarkComponent component) => component switch
    {
        MarkComponent.Theory => [MarkStatus.Absent, MarkStatus.Expelled, MarkStatus.Withheld],
        _ => [MarkStatus.Absent, MarkStatus.NotQualified, MarkStatus.Withheld]
    };

    /// <summary>True when the status may be written on the component.</summary>
    public static bool IsAllowed(MarkComponent component, MarkStatus status) =>
        status == MarkStatus.Normal || AllowedFor(component).Contains(status);

    /// <summary>Throws when the status may not be written on the component.</summary>
    public static void EnsureAllowed(MarkComponent component, MarkStatus status)
    {
        if (!IsAllowed(component, status))
            throw new InvalidOperationException(
                $"'{DisplayName(status)}' cannot be recorded on the {component.ToString().ToLowerInvariant()} marks.");
    }
}
