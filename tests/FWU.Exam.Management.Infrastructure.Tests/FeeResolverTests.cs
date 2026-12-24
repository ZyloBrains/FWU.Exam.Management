using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Payments;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Helpers;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// G3 (fee catalogue): an exam schedule's fees come from the bill title linked to it while that
/// title is in force, otherwise from the amounts typed on the schedule, so a schedule with no
/// link is charged exactly as before. Certificate fees come from the office's "Certificate"
/// bill titles, picked by document type and level.
/// </summary>
public class FeeResolverTests
{
    private const int OtherTenantId = 2;

    private static TestDb Db(Action<AppDbContext>? seed = null) =>
        new(TestTenantContext.Standard(), ctx =>
        {
            TestData.SeedBase(ctx);
            ctx.Tenants.Add(new Tenant
            {
                Id = OtherTenantId,
                Name = "Other Office",
                OfficeCode = "OTH",
                ContactNumber = "000",
                Address = "Dhangadhi",
                Email = "o@o.com",
                TenantType = TenantType.Standard,
                IsActive = true
            });
            seed?.Invoke(ctx);
        });

    private static ExamSchedule Schedule(int id, decimal? examFee = null, decimal? practicalFee = null, decimal? lateFee = null,
        int? examTitle = null, int? practicalTitle = null, int? lateTitle = null)
    {
        var schedule = TestData.Schedule(id, 1, TestData.Regular, NepalClock.Today.AddDays(10), null);
        schedule.ExamFee = examFee;
        schedule.PracticalSubjectFee = practicalFee;
        schedule.ExtendedDateCharge = lateFee;
        schedule.ExamFeeBillTitleId = examTitle;
        schedule.PracticalFeeBillTitleId = practicalTitle;
        schedule.LateFeeBillTitleId = lateTitle;
        return schedule;
    }

    private static BillTitle Title(int id, string name, decimal? amount, bool active = true,
        DateTime? applicableFrom = null, DateTime? through = null, string? category = null,
        int tenantId = TestData.TenantId, decimal? practicalFee = null) => new()
    {
        Id = id,
        TenantId = tenantId,
        BillTitleName = name,
        Code = $"T{id}",
        Category = category,
        Amount = amount,
        PracticalFee = practicalFee,
        IsActive = active,
        ApplicableDate = applicableFrom,
        ThroughDate = through
    };

    private static DateTime Today => NepalClock.Today.ToDateTime(TimeOnly.MinValue);

    // ------------------------------------------------------------------
    // Schedule fees: fallback to the schedule columns
    // ------------------------------------------------------------------

    [Fact]
    public async Task ScheduleFees_WithoutLinks_UseTheScheduleAmounts()
    {
        using var db = Db(ctx => ctx.ExamSchedules.Add(Schedule(1, examFee: 800m, practicalFee: 200m, lateFee: 100m)));

        var fees = await new FeeResolver(db.Context).ScheduleFeesAsync(1);

        Assert.Equal(800m, fees.ExamFee!.Amount);
        Assert.Equal(200m, fees.PracticalSubjectFee!.Amount);
        Assert.Equal(100m, fees.LateFee!.Amount);
        Assert.False(fees.ExamFee.FromBillTitle);
        Assert.Null(fees.ExamFee.BillTitleName);
    }

    [Fact]
    public async Task ScheduleFees_WithNoAmountAnywhere_AreNotSetUp_AndTheConvenienceReadsGiveZero()
    {
        using var db = Db(ctx => ctx.ExamSchedules.Add(Schedule(1)));
        var resolver = new FeeResolver(db.Context);

        var fees = await resolver.ScheduleFeesAsync(1);

        Assert.Null(fees.ExamFee);
        Assert.Null(fees.PracticalSubjectFee);
        Assert.Null(fees.LateFee);
        Assert.Equal(0m, await resolver.ExamFeeAsync(1));
        Assert.Equal(0m, await resolver.PracticalSubjectFeeAsync(1));
        Assert.Equal(0m, await resolver.LateFeeAsync(1));
    }

    [Fact]
    public async Task ScheduleFees_ForAnUnknownSchedule_AreNone()
    {
        using var db = Db();

        var fees = await new FeeResolver(db.Context).ScheduleFeesAsync(999);

        Assert.Same(ScheduleFees.None, fees);
        Assert.Equal(0m, await new FeeResolver(db.Context).ExamFeeAsync(999));
    }

    // ------------------------------------------------------------------
    // Schedule fees: the linked bill title
    // ------------------------------------------------------------------

    [Fact]
    public async Task ExamFee_LinkedTitleInForce_WinsOverTheScheduleAmount()
    {
        using var db = Db(ctx =>
        {
            ctx.Set<BillTitle>().Add(Title(10, "Examination Fee (Graduate)", 1200m));
            ctx.ExamSchedules.Add(Schedule(1, examFee: 800m, examTitle: 10));
        });

        var fee = (await new FeeResolver(db.Context).ScheduleFeesAsync(1)).ExamFee;

        Assert.NotNull(fee);
        Assert.Equal(1200m, fee.Amount);
        Assert.True(fee.FromBillTitle);
        Assert.Equal(10, fee.BillTitleId);
        Assert.Equal("Examination Fee (Graduate)", fee.BillTitleName);
    }

    [Fact]
    public async Task ExamFee_InactiveLinkedTitle_FallsBackToTheScheduleAmount()
    {
        using var db = Db(ctx =>
        {
            ctx.Set<BillTitle>().Add(Title(10, "Old Examination Fee", 1200m, active: false));
            ctx.ExamSchedules.Add(Schedule(1, examFee: 800m, examTitle: 10));
        });

        var fee = (await new FeeResolver(db.Context).ScheduleFeesAsync(1)).ExamFee;

        Assert.Equal(800m, fee!.Amount);
        Assert.False(fee.FromBillTitle);
    }

    [Fact]
    public async Task ExamFee_LinkedTitleOutsideItsDates_FallsBackToTheScheduleAmount()
    {
        using var db = Db(ctx =>
        {
            ctx.Set<BillTitle>().Add(Title(10, "Future Fee", 1200m, applicableFrom: Today.AddDays(1)));
            ctx.Set<BillTitle>().Add(Title(11, "Expired Fee", 1300m, through: Today.AddDays(-1)));
            ctx.ExamSchedules.Add(Schedule(1, examFee: 800m, examTitle: 10));
            ctx.ExamSchedules.Add(Schedule(2, examFee: 900m, examTitle: 11));
        });

        var fees = await new FeeResolver(db.Context).ScheduleFeesAsync([1, 2]);

        Assert.Equal(800m, fees[1].ExamFee!.Amount);
        Assert.Equal(900m, fees[2].ExamFee!.Amount);
        Assert.False(fees[1].ExamFee!.FromBillTitle);
        Assert.False(fees[2].ExamFee!.FromBillTitle);
    }

    [Fact]
    public async Task ExamFee_LinkedTitleInsideItsDates_Applies_IncludingOnTheBoundaryDays()
    {
        using var db = Db(ctx =>
        {
            ctx.Set<BillTitle>().Add(Title(10, "This Year's Fee", 1200m, applicableFrom: Today, through: Today));
            ctx.ExamSchedules.Add(Schedule(1, examFee: 800m, examTitle: 10));
        });

        var fee = (await new FeeResolver(db.Context).ScheduleFeesAsync(1)).ExamFee;

        Assert.Equal(1200m, fee!.Amount);
        Assert.True(fee.FromBillTitle);
    }

    [Fact]
    public async Task ExamFee_LinkedTitleWithoutAnAmount_FallsBackToTheScheduleAmount()
    {
        using var db = Db(ctx =>
        {
            ctx.Set<BillTitle>().Add(Title(10, "Unpriced Fee", null));
            ctx.ExamSchedules.Add(Schedule(1, examFee: 800m, examTitle: 10));
        });

        var fee = (await new FeeResolver(db.Context).ScheduleFeesAsync(1)).ExamFee;

        Assert.Equal(800m, fee!.Amount);
        Assert.False(fee.FromBillTitle);
    }

    [Fact]
    public async Task PracticalFee_LinkedTitleWithoutAnAmount_UsesItsPracticalFeeColumn()
    {
        using var db = Db(ctx =>
        {
            ctx.Set<BillTitle>().Add(Title(10, "Practical Fee (Undergraduate)", null, practicalFee: 250m));
            ctx.ExamSchedules.Add(Schedule(1, practicalFee: 200m, practicalTitle: 10));
        });

        var fee = (await new FeeResolver(db.Context).ScheduleFeesAsync(1)).PracticalSubjectFee;

        Assert.Equal(250m, fee!.Amount);
        Assert.Equal(10, fee.BillTitleId);
    }

    [Fact]
    public async Task LateFee_LinkedTitle_WinsOverTheExtendedDateCharge()
    {
        using var db = Db(ctx =>
        {
            ctx.Set<BillTitle>().Add(Title(10, "Late Fee (Undergraduate Examination - Semester)", 800m));
            ctx.ExamSchedules.Add(Schedule(1, lateFee: 100m, lateTitle: 10));
        });
        var resolver = new FeeResolver(db.Context);

        Assert.Equal(800m, await resolver.LateFeeAsync(1));
        Assert.Equal("Late Fee (Undergraduate Examination - Semester)", (await resolver.ScheduleFeesAsync(1)).LateFee!.BillTitleName);
    }

    [Fact]
    public async Task ScheduleFees_Batch_PricesEveryScheduleAndSkipsUnknownIds()
    {
        using var db = Db(ctx =>
        {
            ctx.Set<BillTitle>().Add(Title(10, "Examination Fee (Undergraduate - Semester)", 800m));
            ctx.ExamSchedules.Add(Schedule(1, examFee: 500m, examTitle: 10));
            ctx.ExamSchedules.Add(Schedule(2, examFee: 600m));
        });

        var fees = await new FeeResolver(db.Context).ScheduleFeesAsync([1, 2, 3]);

        Assert.Equal(2, fees.Count);
        Assert.Equal(800m, fees[1].ExamFee!.Amount);
        Assert.Equal(600m, fees[2].ExamFee!.Amount);
        Assert.False(fees.ContainsKey(3));
    }

    [Fact]
    public async Task StudentDashboard_ExamFeeReads_GoThroughTheResolver()
    {
        using var db = Db(ctx =>
        {
            ctx.Set<BillTitle>().Add(Title(10, "Examination Fee (Graduate)", 1200m));
            ctx.Set<BillTitle>().Add(Title(11, "Practical Fee (Graduate)", 300m));
            ctx.ExamSchedules.Add(Schedule(1, examFee: 800m, practicalFee: 200m, examTitle: 10, practicalTitle: 11));
            ctx.ExamSchedules.Add(Schedule(2, examFee: 800m, practicalFee: 200m));
        });
        var dashboard = new StudentDashboardService(db.Context, new TestUserContext(),
            NullLogger<StudentDashboardService>.Instance, new NullKhaltiService(), new FeeResolver(db.Context));

        Assert.Equal(1200m, await dashboard.GetExamFeeForScheduleAsync(1));
        Assert.Equal(300m, await dashboard.GetPracticalSubjectFeeForScheduleAsync(1));
        Assert.Equal(800m, await dashboard.GetExamFeeForScheduleAsync(2));
        Assert.Equal(200m, await dashboard.GetPracticalSubjectFeeForScheduleAsync(2));
    }

    // ------------------------------------------------------------------
    // Certificate fees
    // ------------------------------------------------------------------

    [Fact]
    public async Task CertificateFee_PicksTheActiveCertificateTitleNamedForTheType()
    {
        using var db = Db(ctx =>
        {
            ctx.Set<BillTitle>().Add(Title(10, "Migration Certificate Fee", 500m, category: FeeResolver.CertificateCategory));
            ctx.Set<BillTitle>().Add(Title(11, "Original Certificate Fee (Undergraduate)", 1500m, category: FeeResolver.CertificateCategory));
        });
        var resolver = new FeeResolver(db.Context);

        var migration = await resolver.CertificateFeeAsync(TestData.TenantId, IssuedDocumentType.Migration);
        var original = await resolver.CertificateFeeAsync(TestData.TenantId, IssuedDocumentType.Original);
        var transcript = await resolver.CertificateFeeAsync(TestData.TenantId, IssuedDocumentType.Transcript);

        Assert.Equal(500m, migration!.Amount);
        Assert.Equal("Migration Certificate Fee", migration.BillTitleName);
        Assert.Equal(1500m, original!.Amount);
        Assert.Null(transcript);
    }

    [Fact]
    public async Task CertificateFee_PrefersTheTitleOfTheStudentsLevel()
    {
        using var db = Db(ctx =>
        {
            ctx.Set<BillTitle>().Add(Title(10, "Transcript Fee (Undergraduate)", 1000m, category: FeeResolver.CertificateCategory));
            ctx.Set<BillTitle>().Add(Title(11, "Transcript Fee (Graduate)", 1500m, category: FeeResolver.CertificateCategory));
        });
        var resolver = new FeeResolver(db.Context);

        var undergraduate = await resolver.CertificateFeeAsync(TestData.TenantId, IssuedDocumentType.Transcript, "Undergraduate");
        var graduate = await resolver.CertificateFeeAsync(TestData.TenantId, IssuedDocumentType.Transcript, "Graduate");
        var unknownLevel = await resolver.CertificateFeeAsync(TestData.TenantId, IssuedDocumentType.Transcript, "Ph.D.");

        // "Graduate" is a whole word only in the graduate title, never a substring hit on "Undergraduate".
        Assert.Equal(1000m, undergraduate!.Amount);
        Assert.Equal(1500m, graduate!.Amount);
        Assert.NotNull(unknownLevel);
    }

    [Fact]
    public async Task CertificateFee_IgnoresInactive_OtherCategory_OutOfDate_AndOtherTenantTitles()
    {
        using var db = Db(ctx =>
        {
            ctx.Set<BillTitle>().Add(Title(10, "Transcript Fee", 1000m, active: false, category: FeeResolver.CertificateCategory));
            ctx.Set<BillTitle>().Add(Title(11, "Transcript Fee", 1100m, category: "Miscellaneous"));
            ctx.Set<BillTitle>().Add(Title(12, "Transcript Fee", 1200m, category: FeeResolver.CertificateCategory, through: Today.AddDays(-1)));
            ctx.Set<BillTitle>().Add(Title(13, "Transcript Fee", 1300m, category: FeeResolver.CertificateCategory, tenantId: OtherTenantId));
        });
        var resolver = new FeeResolver(db.Context);

        Assert.Null(await resolver.CertificateFeeAsync(TestData.TenantId, IssuedDocumentType.Transcript));
        Assert.Equal(1300m, (await resolver.CertificateFeeAsync(OtherTenantId, IssuedDocumentType.Transcript))!.Amount);
    }

    [Fact]
    public void DisplayName_IsTheDocumentTypesDisplayAttribute()
    {
        Assert.Equal("Transcript", FeeResolver.DisplayName(IssuedDocumentType.Transcript));
        Assert.Equal("Provisional Certificate", FeeResolver.DisplayName(IssuedDocumentType.Provisional));
        Assert.Equal("Migration Certificate", FeeResolver.DisplayName(IssuedDocumentType.Migration));
        Assert.Equal("Original Certificate", FeeResolver.DisplayName(IssuedDocumentType.Original));
    }
}
