using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Web.Data.Seeders;

/// <summary>
/// Seeds the CGPA bands that decide a graduate's division (FWUEMIS <c>Division</c> table,
/// read on 24 December 2026) onto the grading schemes. A scheme gets its bands only while it
/// has none, so bands the office has edited are never overwritten.
/// </summary>
/// <remarks>
/// FWUEMIS kept the bands per level, faculty and regime (OLD/NEW) and never recorded which
/// batches a regime applied to. The mapping of the OLD and NEW regimes onto grading schemes
/// below is inferred from the FWUEMIS grade groups ("From 2025" groups are NEW, the rest
/// OLD) and must be confirmed by the Exam Controller Office. The production counterpart is
/// Migrations/Prod_SeedDivisionRules.sql.
/// </remarks>
public static class DivisionRuleSeeder
{
    private sealed record Band(string Name, string NameNepali, decimal Min, decimal Max);

    private static readonly Band[] UgOld =
    [
        new("Distinction", "विशिष्ट", 3.50m, 4.00m),
        new("First", "प्रथम", 3.00m, 3.49m),
        new("Second", "द्वितीय", 2.00m, 2.99m)
    ];

    private static readonly Band[] GraduateOld =
    [
        new("Distinction", "विशिष्ट", 4.00m, 4.00m),
        new("Very Good", "अतिउत्तम", 3.70m, 3.99m),
        new("Good", "उत्तम", 3.30m, 3.69m),
        new("Fair", "पास", 3.00m, 3.29m)
    ];

    private static readonly Band[] Engineering =
    [
        new("First Division with Distinction", "विशिष्ट", 3.60m, 4.00m),
        new("First", "प्रथम", 3.00m, 3.59m),
        new("Second", "द्वितीय", 2.00m, 2.99m),
        new("Pass", "पास", 1.00m, 1.99m)
    ];

    private static readonly Band[] MPhil =
    [
        new("Distinction", "विशिष्ट", 3.60m, 4.00m),
        new("First", "प्रथम", 3.30m, 3.59m),
        new("Second", "द्वितीय", 3.00m, 3.29m)
    ];

    private static readonly Band[] UgAgricultureOld =
    [
        new("Distinction", "विशिष्ट", 3.56m, 4.00m),
        new("First", "प्रथम", 2.96m, 3.55m),
        new("Second", "द्वितीय", 2.36m, 2.95m),
        new("Pass", "पास", 1.00m, 2.35m)
    ];

    private static readonly Band[] GraduateNew =
    [
        new("Distinction", "विशिष्ट", 3.60m, 4.00m),
        new("First", "प्रथम", 3.20m, 3.59m),
        new("Second", "द्वितीय", 2.80m, 3.19m),
        new("Pass", "पास", 2.20m, 2.79m)
    ];

    private static readonly Band[] UgNew =
    [
        new("Distinction", "विशिष्ट", 3.60m, 4.00m),
        new("First", "प्रथम", 3.00m, 3.59m),
        new("Second", "द्वितीय", 2.40m, 2.99m),
        new("Pass", "पास", 2.00m, 2.39m)
    ];

    /// <summary>Scheme name (as GradingSeeder writes it) to the FWUEMIS bands it uses.</summary>
    private static readonly (string[] SchemeNames, Band[] Bands)[] Mappings =
    [
        (["UG New", "FWU UG Old", "FWU UG BA.LLB New", "FWU UG New"], UgOld),
        (["FWU Graduate New", "FWU Graduate Old"], GraduateOld),
        (["FWU UG BE Old"], Engineering),
        (["FWU MPhil"], MPhil),
        (["FWU UG AG Old"], UgAgricultureOld),
        (["FWU Graduate New 2081 (From 2025)"], GraduateNew),
        (["FWU UG New (From 2025)", "FWU BSC MLT (From 2024)", "FWU BPH (From 2025)"], UgNew)
    ];

    public static async Task SeedDivisionRulesAsync(IServiceProvider serviceProvider)
    {
        var context = serviceProvider.GetRequiredService<AppDbContext>();

        var schemes = await context.GradingSchemes
            .Include(s => s.DivisionRules)
            .ToListAsync();

        var added = false;
        foreach (var (schemeNames, bands) in Mappings)
        {
            foreach (var scheme in schemes.Where(s => schemeNames.Contains(s.Name)))
            {
                // Only a scheme with no bands yet is seeded: the office's edits stand.
                if (scheme.DivisionRules.Count > 0)
                    continue;

                for (var i = 0; i < bands.Length; i++)
                {
                    context.DivisionRules.Add(new DivisionRule
                    {
                        GradingSchemeId = scheme.Id,
                        Name = bands[i].Name,
                        NameNepali = bands[i].NameNepali,
                        MinCgpa = bands[i].Min,
                        MaxCgpa = bands[i].Max,
                        DisplayOrder = i + 1
                    });
                    added = true;
                }
            }
        }

        if (added)
            await context.SaveChangesAsync();
    }
}
