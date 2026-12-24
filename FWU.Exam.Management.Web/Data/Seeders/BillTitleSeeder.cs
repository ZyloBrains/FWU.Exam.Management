using FWU.Exam.Management.Domain.Entities.Payments;
using FWU.Exam.Management.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Web.Data.Seeders;

/// <summary>
/// Seeds the Office of the Controller of Examinations' fee catalogue (FWUEMIS FeeName and
/// FeeDetail, read on 24 December 2026) as bill titles of tenant 1. A title is added only
/// while no bill title of the tenant carries its fee code, so titles the office has edited,
/// renamed or deactivated are never touched. The production counterpart is
/// Migrations/Prod_SeedBillTitles.sql.
/// </summary>
/// <remarks>
/// The category is the FWUEMIS fee name, except that the transcript, provisional, migration,
/// original certificate and duplicate marksheet fees are grouped under "Certificate": that is
/// the category <see cref="Infrastructure.Services.FeeResolver"/> prices certificate issues
/// from. FWUEMIS held no Active flag on any row (all NULL), so every row is seeded active.
/// Spacing inside parentheses was tidied and one FWUEMIS typo ("Udergraduate") corrected.
/// </remarks>
public static class BillTitleSeeder
{
    private const int OfficeTenantId = 1;

    private sealed record Row(string Code, string Name, string Category, decimal Amount);

    private static readonly Row[] Catalogue =
    [
        new("03/007.1", "Examination Fee (Undergraduate - Semester)", "Examination Fee", 800.00m),
        new("03/007.2", "Examination Fee (Undergraduate - Yearly)", "Examination Fee", 900.00m),
        new("03/007.3", "Examination Fee (Graduate)", "Examination Fee", 1200.00m),
        new("03/004.1", "Registration Fee (National Board)", "Registration Fee", 1000.00m),
        new("03/004.2", "Registration Fee (Foreign Board)", "Registration Fee", 1500.00m),
        new("03/019.1", "Late Fee (Registration - National Board)", "Late Fee", 1000.00m),
        new("03/019.2", "Late Fee (Registration - Foreign Board)", "Late Fee", 1500.00m),
        new("03/019.3", "Late Fee (Undergraduate Examination - Semester)", "Late Fee", 800.00m),
        new("03/019.4", "Late Fee (Undergraduate Examination - Yearly)", "Late Fee", 900.00m),
        new("03/019.5", "Late Fee (Graduate Examination)", "Late Fee", 1200.00m),
        new("03/008.1", "Practical Fee (Undergraduate)", "Practical Fee", 200.00m),
        new("03/008.2", "Practical Fee (Graduate)", "Practical Fee", 300.00m),
        new("03/018", "Retotaling Fee", "Retotaling Fee", 500.00m),
        new("03/015.1", "Transcript Fee (Undergraduate)", "Certificate", 1000.00m),
        new("03/015.2", "Transcript Fee (Graduate)", "Certificate", 1500.00m),
        new("03/015.3", "Provisional Certificate Fee (Undergraduate)", "Certificate", 500.00m),
        new("03/015.4", "Provisional Certificate Fee (Graduate)", "Certificate", 750.00m),
        new("03/015.5", "Migration Certificate Fee", "Certificate", 500.00m),
        new("03/015.6", "Original Certificate Fee (Undergraduate)", "Certificate", 1500.00m),
        new("03/015.7", "Original Certificate Fee (Graduate)", "Certificate", 2000.00m),
        new("03/024.1", "Duplicate Mark Sheet Fee", "Certificate", 200.00m),
        new("03/024.2", "Duplicate Registration Card", "Duplicate Registration Card Fee", 125.00m),
        new("03/024.3", "Certification Fee", "Miscellaneous", 200.00m),
        new("05/001", "Convocation Deposit", "Convocation Deposit", 4000.00m),
        new("03/017.1", "Convocation Fee (Undergraduate)", "Convocation Fee", 1500.00m),
        new("03/017.2", "Convocation Fee (Graduate)", "Convocation Fee", 2000.00m),
        new("03/017.3", "Convocation Application Fee", "Convocation Fee", 50.00m),
        new("03/017.4", "Convocation Fee (Guardian)", "Convocation Fee", 250.00m),
        new("10", "Miscellaneous", "Miscellaneous", 0.00m),
    ];

    public static async Task SeedBillTitlesAsync(IServiceProvider serviceProvider)
    {
        var context = serviceProvider.GetRequiredService<AppDbContext>();

        if (!await context.Tenants.AnyAsync(t => t.Id == OfficeTenantId))
            return;

        var existingCodes = await context.Set<BillTitle>()
            .IgnoreQueryFilters()
            .Where(b => b.TenantId == OfficeTenantId && b.Code != null)
            .Select(b => b.Code!)
            .ToListAsync();
        var known = new HashSet<string>(existingCodes, StringComparer.OrdinalIgnoreCase);

        var added = false;
        foreach (var row in Catalogue)
        {
            if (known.Contains(row.Code))
                continue;

            context.Set<BillTitle>().Add(new BillTitle
            {
                TenantId = OfficeTenantId,
                Code = row.Code,
                BillTitleName = row.Name,
                Category = row.Category,
                Amount = row.Amount,
                IsActive = true
            });
            added = true;
        }

        if (added)
            await context.SaveChangesAsync();
    }
}
