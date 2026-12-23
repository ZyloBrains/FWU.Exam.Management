using System.Text.Json.Serialization;

namespace FWU.Exam.Management.Domain.Enums;

/// <summary>
/// Why a mark is not a number. FWUEMIS wrote these as the tokens <c>Abs</c>, <c>Exp</c>,
/// <c>NQ</c> and <c>WH</c> in the mark columns and as the grade letter; here the mark
/// column stays empty and the status says why. <see cref="Normal"/> means the mark is
/// a number, or has not been entered yet.
/// </summary>
/// <remarks>
/// Serialised by name (for example <c>"Absent"</c>) so the marks entry pages and the
/// JSON they exchange never deal in numbers that mean nothing to a reader.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MarkStatus
{
    /// <summary>A number, or not entered yet.</summary>
    Normal = 0,

    /// <summary>The student did not sit the paper (FWUEMIS <c>Abs</c>).</summary>
    Absent = 1,

    /// <summary>The student was expelled from the exam (FWUEMIS <c>Exp</c>). Voids every subject of the exam form.</summary>
    Expelled = 2,

    /// <summary>Not qualified to sit, for example internal marks or attendance below the minimum (FWUEMIS <c>NQ</c>).</summary>
    NotQualified = 3,

    /// <summary>The result is withheld by the office (FWUEMIS <c>WH</c>).</summary>
    Withheld = 4
}
