using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// FWUEMIS parity P4: a grading scheme carries the CGPA bands that decide a graduate's
/// division (the FWUEMIS Division table). The bands are read on the rounded CGPA, the
/// CGPA is the credit-weighted mean of grade points, and the scheme editor keeps the
/// bands in step with the form.
/// </summary>
public class DivisionRulesTests
{
    private static List<DivisionRule> UgOldBands(int schemeId = 1) =>
    [
        new() { Id = 1, GradingSchemeId = schemeId, Name = "Distinction", NameNepali = "विशिष्ट", MinCgpa = 3.50m, MaxCgpa = 4.00m, DisplayOrder = 1 },
        new() { Id = 2, GradingSchemeId = schemeId, Name = "First", NameNepali = "प्रथम", MinCgpa = 3.00m, MaxCgpa = 3.49m, DisplayOrder = 2 },
        new() { Id = 3, GradingSchemeId = schemeId, Name = "Second", NameNepali = "द्वितीय", MinCgpa = 2.00m, MaxCgpa = 2.99m, DisplayOrder = 3 }
    ];

    // ------------------------------------------------------------------
    // Resolve
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(3.49, "First")]
    [InlineData(3.50, "Distinction")]
    [InlineData(4.00, "Distinction")]
    [InlineData(3.00, "First")]
    [InlineData(2.99, "Second")]
    [InlineData(2.00, "Second")]
    public void Resolve_PicksTheBandWhoseRangeHoldsTheCgpa(double cgpa, string expected)
    {
        var band = DivisionRules.Resolve((decimal)cgpa, UgOldBands());

        Assert.NotNull(band);
        Assert.Equal(expected, band.Name);
    }

    [Fact]
    public void Resolve_RoundsToTwoPlacesBeforeReadingTheBands()
    {
        // 3.495 rounds half away from zero to 3.50: Distinction, not the gap between bands.
        Assert.Equal("Distinction", DivisionRules.Resolve(3.495m, UgOldBands())!.Name);
        // 3.494 rounds to 3.49: First.
        Assert.Equal("First", DivisionRules.Resolve(3.494m, UgOldBands())!.Name);
    }

    [Fact]
    public void Resolve_ACgpaAboveTheTopBand_StillEarnsTheTopBand()
    {
        var bands = UgOldBands();
        bands[0].MaxCgpa = 3.99m;

        Assert.Equal("Distinction", DivisionRules.Resolve(4.00m, bands)!.Name);
    }

    [Fact]
    public void Resolve_BelowTheLowestBand_IsNoDivision()
    {
        Assert.Null(DivisionRules.Resolve(1.99m, UgOldBands()));
        Assert.Null(DivisionRules.Resolve(0m, UgOldBands()));
    }

    [Fact]
    public void Resolve_WithoutBands_IsNoDivision()
    {
        Assert.Null(DivisionRules.Resolve(3.5m, null));
        Assert.Null(DivisionRules.Resolve(3.5m, []));
    }

    // ------------------------------------------------------------------
    // Cgpa
    // ------------------------------------------------------------------

    [Fact]
    public void Cgpa_IsTheCreditWeightedMeanRoundedToTwoPlaces()
    {
        // (4.0*3 + 3.0*3 + 2.0*2) / 8 = 25 / 8 = 3.125, rounded half away from zero to 3.13
        var cgpa = DivisionRules.Cgpa([(4.0m, 3m), (3.0m, 3m), (2.0m, 2m)]);
        Assert.Equal(3.13m, cgpa);

        // (3.7*3 + 3.3*2) / 5 = 17.7 / 5 = 3.54
        Assert.Equal(3.54m, DivisionRules.Cgpa([(3.7m, 3m), (3.3m, 2m)]));

        // (4*1 + 3.3*2) / 3 = 10.6 / 3 = 3.5333... -> 3.53
        Assert.Equal(3.53m, DivisionRules.Cgpa([(4.0m, 1m), (3.3m, 2m)]));
    }

    [Fact]
    public void Cgpa_IgnoresSubjectsWithoutCredits_AndIsNullWithNone()
    {
        Assert.Equal(3.0m, DivisionRules.Cgpa([(3.0m, 3m), (4.0m, 0m)]));
        Assert.Null(DivisionRules.Cgpa([(4.0m, 0m)]));
        Assert.Null(DivisionRules.Cgpa([]));
    }

    // ------------------------------------------------------------------
    // Grading scheme service
    // ------------------------------------------------------------------

    private static GradingSchemeService Service(TestDb db) =>
        new(db.Context, new TestUserContext().WithUser("admin", null, null, [], [Role.SuperAdmin]));

    private static void SeedScheme(AppDbContext ctx)
    {
        TestData.SeedBase(ctx);
        var scheme = new GradingScheme { Id = 1, Name = "Scheme 1", IsActive = true };
        scheme.GradeDefinitions.Add(new GradeDefinition
        {
            Id = 1, GradeLetter = "A", MinPercentage = 0, MaxPercentage = 100, GradePoint = 4.0m,
            IsPass = true, DisplayOrder = 1, Remark = "Pass", GradingSchemeId = 1
        });
        foreach (var band in UgOldBands())
            scheme.DivisionRules.Add(band);
        ctx.GradingSchemes.Add(scheme);
    }

    [Fact]
    public async Task GetGradingSchemeById_ReturnsTheDivisionRules()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedScheme);

        var scheme = await Service(db).GetGradingSchemeByIdAsync(1);

        Assert.NotNull(scheme);
        Assert.Equal(3, scheme.DivisionRules.Count);
        Assert.Equal(["Distinction", "First", "Second"],
            scheme.DivisionRules.OrderBy(r => r.DisplayOrder).Select(r => r.Name).ToArray());
        Assert.Equal("विशिष्ट", scheme.DivisionRules.Single(r => r.Name == "Distinction").NameNepali);
    }

    [Fact]
    public async Task UpdateGradingScheme_AddsUpdatesAndRemovesDivisionRules()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedScheme);

        // Keep Distinction (changed), drop First, keep Second untouched, add Pass.
        var incoming = new GradingScheme
        {
            Id = 1,
            Name = "Scheme 1",
            IsActive = true,
            GradeDefinitions =
            [
                new GradeDefinition { Id = 1, GradeLetter = "A", MinPercentage = 0, MaxPercentage = 100, GradePoint = 4.0m, IsPass = true, DisplayOrder = 1 }
            ],
            DivisionRules =
            [
                new DivisionRule { Id = 1, Name = "Distinction", NameNepali = "विशिष्ट", MinCgpa = 3.60m, MaxCgpa = 4.00m, DisplayOrder = 1 },
                new DivisionRule { Id = 3, Name = "Second", NameNepali = "द्वितीय", MinCgpa = 2.00m, MaxCgpa = 2.99m, DisplayOrder = 2 },
                new DivisionRule { Id = 0, Name = "Pass", NameNepali = "पास", MinCgpa = 1.00m, MaxCgpa = 1.99m, DisplayOrder = 3 }
            ]
        };

        await Service(db).UpdateGradingSchemeAsync(incoming, [], new Dictionary<int, int?>());

        var stored = await db.Context.DivisionRules.AsNoTracking()
            .Where(r => r.GradingSchemeId == 1)
            .OrderBy(r => r.DisplayOrder)
            .ToListAsync();

        Assert.Equal(3, stored.Count);
        Assert.Equal(["Distinction", "Second", "Pass"], stored.Select(r => r.Name).ToArray());
        Assert.Equal(3.60m, stored[0].MinCgpa);
        Assert.DoesNotContain(stored, r => r.Name == "First");
        Assert.All(stored, r => Assert.Equal(1, r.GradingSchemeId));
        Assert.True(stored[2].Id > 0);
    }

    [Fact]
    public async Task UpdateGradingScheme_WithoutDivisionRulesOnTheForm_LeavesTheStoredOnes()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedScheme);

        var incoming = new GradingScheme
        {
            Id = 1,
            Name = "Scheme 1 renamed",
            IsActive = true,
            GradeDefinitions = null!,
            DivisionRules = null!
        };

        await Service(db).UpdateGradingSchemeAsync(incoming, [], new Dictionary<int, int?>());

        Assert.Equal(3, await db.Context.DivisionRules.CountAsync(r => r.GradingSchemeId == 1));
        Assert.Equal("Scheme 1 renamed", (await db.Context.GradingSchemes.AsNoTracking().SingleAsync(s => s.Id == 1)).Name);
    }
}
