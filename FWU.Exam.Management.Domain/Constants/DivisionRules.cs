using FWU.Exam.Management.Domain.Entities;

namespace FWU.Exam.Management.Domain.Constants;

/// <summary>
/// How a division is read off a grading scheme's CGPA bands (FWUEMIS <c>Division</c>):
/// the CGPA is rounded to two places and the band whose range contains it wins; a CGPA
/// above the highest band still earns the highest, one below the lowest earns none.
/// </summary>
public static class DivisionRules
{
    public static DivisionRule? Resolve(decimal cgpa, IEnumerable<DivisionRule>? rules)
    {
        if (rules == null) return null;
        var rounded = Math.Round(cgpa, 2, MidpointRounding.AwayFromZero);

        var ordered = rules.OrderBy(r => r.MinCgpa).ToList();
        if (ordered.Count == 0) return null;

        var match = ordered.LastOrDefault(r => rounded >= r.MinCgpa && rounded <= r.MaxCgpa);
        if (match != null) return match;

        // Bands are written as 3.00 to 3.49 and 3.50 to 4.00: a CGPA such as 3.495 falls in
        // the gap after rounding only in theory; one above the top band is still the top.
        var top = ordered[^1];
        return rounded > top.MaxCgpa ? top : null;
    }

    /// <summary>
    /// The FWUEMIS CGPA: credit-weighted mean of grade points over every subject counted,
    /// rounded to two places. Null when no credits are counted.
    /// </summary>
    public static decimal? Cgpa(IEnumerable<(decimal GradePoint, decimal Credits)> subjects)
    {
        decimal weighted = 0, credits = 0;
        foreach (var (gp, cr) in subjects)
        {
            if (cr <= 0) continue;
            weighted += gp * cr;
            credits += cr;
        }
        return credits > 0 ? Math.Round(weighted / credits, 2, MidpointRounding.AwayFromZero) : null;
    }
}
