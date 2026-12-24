using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using FWU.Exam.Management.Web.Areas.Exams.Controllers;
using FWU.Exam.Management.Web.Helpers;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Audit C6: entrance applicants are anonymous and their vouchers and applications have
/// sequential ids. A visitor may open only the voucher whose payment they verified in
/// this browser, and verifying takes the code, the name and the phone number.
/// </summary>
public class EntranceApplicationAccessTests
{
    private const int ScheduleId = 21;
    private const int OwnVoucherId = 10;
    private const int OtherVoucherId = 11;
    private const int OwnApplicationId = 100;
    private const int OtherApplicationId = 101;

    private const string OwnVoucherNumber = "VCH-20261202-AB12CD34";
    private const string OwnName = "Asha Kumari Thapa";
    private const string OwnPhone = "9812345678";

    private static ApplicationVoucher Voucher(int id, string number, string name, string phone) => new()
    {
        Id = id,
        TenantId = TestData.TenantId,
        VoucherNumber = number,
        StudentName = name,
        ContactNumber = phone,
        Amount = 1000,
        ExamScheduleId = ScheduleId
    };

    private static EntranceExamApplication Application(int id, int voucherId, string firstName, ApplicationStatus status) => new()
    {
        Id = id,
        TenantId = TestData.TenantId,
        AcademicYearId = TestData.AcademicYearId,
        CollegeId = TestData.CollegeId,
        ProgramId = TestData.ProgramId,
        GenderId = 1,
        FirstName = firstName,
        LastName = "Applicant",
        DateOfBirthBS = "2062-01-01",
        ApplicationVoucherId = voucherId,
        PaymentVerified = true,
        Status = status
    };

    private static TestDb CreateDb(ApplicationStatus ownStatus = ApplicationStatus.Submitted, Action<AppDbContext>? extra = null) =>
        new(TestTenantContext.Standard(), ctx =>
        {
            TestData.SeedBase(ctx);
            TestData.SeedCollegeForStandardTenant(ctx);
            ctx.ExamSchedules.Add(TestData.Schedule(ScheduleId, 1, TestData.Entrance, null, null));
            ctx.ApplicationVouchers.Add(Voucher(OwnVoucherId, OwnVoucherNumber, OwnName, OwnPhone));
            ctx.ApplicationVouchers.Add(Voucher(OtherVoucherId, "VCH-20261202-77EE88FF", "Bikram Rana", "9800000001"));
            ctx.EntranceExamApplications.Add(Application(OwnApplicationId, OwnVoucherId, "Asha", ownStatus));
            ctx.EntranceExamApplications.Add(Application(OtherApplicationId, OtherVoucherId, "Bikram", ApplicationStatus.Submitted));
            extra?.Invoke(ctx);
        });

    private static EntranceExamApplicationService CreateService(TestDb db) =>
        new(db.Context, new TestUserContext(), emailService: null!, smsService: null!, new FeeResolver(db.Context));

    // One "browser": requests made through it share the access cookie the server hands out.
    private sealed class Browser(TestDb db)
    {
        private readonly EntranceVoucherAccess access = new(new EphemeralDataProtectionProvider());
        private string? cookie;

        public EntranceController NewRequest()
        {
            var http = new DefaultHttpContext();
            if (cookie != null)
                http.Request.Headers.Cookie = cookie;

            return new EntranceController(CreateService(db), examScheduleService: null!, esewaService: null!,
                fileUploadHelper: null!, new TestAuditLogWriter(), db.Context, access)
            {
                ControllerContext = new ControllerContext { HttpContext = http },
                TempData = new TempDataDictionary(http, new NoTempData())
            };
        }

        // Keep what the server set, exactly as a browser would send it back.
        public void Receive(EntranceController controller)
        {
            var setCookie = controller.Response.Headers.SetCookie
                .FirstOrDefault(c => c != null && c.StartsWith(EntranceVoucherAccess.CookieName + "=", StringComparison.Ordinal));
            if (setCookie != null)
                cookie = setCookie.Split(';')[0];
        }

        public async Task VerifyAsync(string code = OwnVoucherNumber, string name = OwnName, string phone = OwnPhone)
        {
            var controller = NewRequest();
            await controller.VerifyPayment(code, name, phone);
            Receive(controller);
        }
    }

    private sealed class NoTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private static void AssertSentToVerifyPayment(IActionResult result)
    {
        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(EntranceController.VerifyPayment), redirect.ActionName);
    }

    // ----- Reading and changing applications -----

    [Fact]
    public async Task Confirmation_WithoutVerifyingAPayment_ShowsNothing()
    {
        using var db = CreateDb();
        var browser = new Browser(db);

        AssertSentToVerifyPayment(await browser.NewRequest().Confirmation(OwnApplicationId));
        AssertSentToVerifyPayment(await browser.NewRequest().Confirmation(OtherApplicationId));
        AssertSentToVerifyPayment(await browser.NewRequest().Confirmation(999));
    }

    [Fact]
    public async Task Confirmation_AfterVerifying_ShowsOnlyThatApplicantsApplication()
    {
        using var db = CreateDb();
        var browser = new Browser(db);
        await browser.VerifyAsync();

        var own = Assert.IsType<ViewResult>(await browser.NewRequest().Confirmation(OwnApplicationId));
        Assert.Equal(OwnApplicationId, Assert.IsType<EntranceExamApplication>(own.Model).Id);

        AssertSentToVerifyPayment(await browser.NewRequest().Confirmation(OtherApplicationId));
    }

    [Fact]
    public async Task ApplyStep_Get_ShowsTheFormOnlyForTheVerifiedVoucher()
    {
        using var db = CreateDb();
        var browser = new Browser(db);

        AssertSentToVerifyPayment(await browser.NewRequest().ApplyStep(OwnVoucherId));

        await browser.VerifyAsync();

        var form = Assert.IsType<ViewResult>(await browser.NewRequest().ApplyStep(OwnVoucherId));
        Assert.Equal(OwnApplicationId, Assert.IsType<EntranceExamApplication>(form.Model).Id);

        AssertSentToVerifyPayment(await browser.NewRequest().ApplyStep(OtherVoucherId));
    }

    [Fact]
    public async Task ApplyStep_Post_CannotOverwriteAnotherApplicantsApplication()
    {
        using var db = CreateDb();
        var browser = new Browser(db);
        await browser.VerifyAsync();

        var forged = Application(0, OtherVoucherId, "Overwritten", ApplicationStatus.Submitted);
        var result = await browser.NewRequest().ApplyStep(forged, OtherVoucherId, null, null, null);

        AssertSentToVerifyPayment(result);
        db.Context.ChangeTracker.Clear();
        Assert.Equal("Bikram", (await db.Context.EntranceExamApplications.SingleAsync(a => a.Id == OtherApplicationId)).FirstName);
        Assert.Equal(2, await db.Context.EntranceExamApplications.CountAsync());
    }

    [Fact]
    public async Task ApplyStep_Post_OnAnApplicationUnderReview_DoesNotCreateASecondOne()
    {
        using var db = CreateDb(ApplicationStatus.UnderReview);
        var browser = new Browser(db);
        await browser.VerifyAsync();

        var again = Application(0, OwnVoucherId, "Changed", ApplicationStatus.Submitted);
        var result = await browser.NewRequest().ApplyStep(again, OwnVoucherId, null, null, null);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(EntranceController.Confirmation), redirect.ActionName);
        db.Context.ChangeTracker.Clear();
        Assert.Equal(1, await db.Context.EntranceExamApplications.CountAsync(a => a.ApplicationVoucherId == OwnVoucherId));
        Assert.Equal("Asha", (await db.Context.EntranceExamApplications.SingleAsync(a => a.Id == OwnApplicationId)).FirstName);
    }

    [Fact]
    public async Task AccessGivenToOneBrowser_DoesNotCarryToAnother()
    {
        using var db = CreateDb();
        var applicant = new Browser(db);
        await applicant.VerifyAsync();

        var someoneElse = new Browser(db);

        AssertSentToVerifyPayment(await someoneElse.NewRequest().ApplyStep(OwnVoucherId));
        AssertSentToVerifyPayment(await someoneElse.NewRequest().Confirmation(OwnApplicationId));
    }

    // ----- Verifying a payment -----

    [Theory]
    [InlineData(OwnVoucherNumber, OwnName, OwnPhone)]
    [InlineData("vch-20261202-ab12cd34", "asha kumari thapa", OwnPhone)]   // case does not matter
    [InlineData("12CD34", "Asha", OwnPhone)]                                // last six characters, first name
    [InlineData(OwnVoucherNumber, OwnName, "+977 98-1234 5678")]           // phone typed with country code and separators
    public async Task VerifyPayment_WithCodeNameAndPhone_FindsTheVoucher(string code, string name, string phone)
    {
        using var db = CreateDb();

        var voucher = await CreateService(db).VerifyPaymentAsync(code, name, phone);

        Assert.Equal(OwnVoucherId, voucher?.Id);
    }

    [Theory]
    [InlineData(OwnVoucherNumber, "", "")]                  // the code alone used to be enough
    [InlineData(OwnVoucherNumber, OwnName, "")]
    [InlineData(OwnVoucherNumber, "", OwnPhone)]
    [InlineData("12CD34", "", "")]
    [InlineData("4", OwnName, OwnPhone)]                    // a one-character "code" matched any voucher ending in it
    [InlineData("CD34", OwnName, OwnPhone)]
    [InlineData(OwnVoucherNumber, "a", OwnPhone)]           // one letter is in almost every name
    [InlineData(OwnVoucherNumber, OwnName, "9")]            // one digit is in every phone number
    [InlineData(OwnVoucherNumber, OwnName, "9800000001")]   // another applicant's phone
    [InlineData(OwnVoucherNumber, "Bikram Rana", OwnPhone)] // another applicant's name
    public async Task VerifyPayment_WithoutAllThree_FindsNothing(string code, string name, string phone)
    {
        using var db = CreateDb();

        Assert.Null(await CreateService(db).VerifyPaymentAsync(code, name, phone));
    }

    [Fact]
    public async Task VerifyPayment_WhenTwoVouchersShareTheLastSixCharacters_ReturnsTheOneThatMatchesNameAndPhone()
    {
        using var db = CreateDb(extra: ctx =>
            ctx.ApplicationVouchers.Add(Voucher(12, "VCH-20261203-9912CD34", "Chandra Oli", "9777777777")));
        var service = CreateService(db);

        Assert.Equal(OwnVoucherId, (await service.VerifyPaymentAsync("12CD34", OwnName, OwnPhone))?.Id);
        Assert.Equal(12, (await service.VerifyPaymentAsync("12CD34", "Chandra Oli", "9777777777"))?.Id);
    }

    [Fact]
    public async Task VerifyPayment_Failing_GivesNoAccess()
    {
        using var db = CreateDb();
        var browser = new Browser(db);

        await browser.VerifyAsync(OwnVoucherNumber, "", "");
        await browser.VerifyAsync("12CD34", "Someone Else", "9811111111");

        AssertSentToVerifyPayment(await browser.NewRequest().ApplyStep(OwnVoucherId));
    }

    // ----- The access cookie itself -----

    private static DefaultHttpContext RequestWithCookie(string? value)
    {
        var http = new DefaultHttpContext();
        if (value != null)
            http.Request.Headers.Cookie = $"{EntranceVoucherAccess.CookieName}={Uri.EscapeDataString(value)}";
        return http;
    }

    [Fact]
    public void AccessCookie_ThatWasForgedAlteredOrIssuedByAnotherKey_GivesNoAccess()
    {
        var provider = new EphemeralDataProtectionProvider();
        var access = new EntranceVoucherAccess(provider);
        var genuine = provider.CreateProtector(EntranceVoucherAccess.ProtectorPurpose)
            .ToTimeLimitedDataProtector().Protect("10", TimeSpan.FromMinutes(5));
        var fromAnotherKey = new EphemeralDataProtectionProvider().CreateProtector(EntranceVoucherAccess.ProtectorPurpose)
            .ToTimeLimitedDataProtector().Protect("10", TimeSpan.FromMinutes(5));

        Assert.True(access.IsGranted(RequestWithCookie(genuine), 10));
        Assert.False(access.IsGranted(RequestWithCookie(genuine), 11));
        Assert.False(access.IsGranted(RequestWithCookie("10"), 10));
        Assert.False(access.IsGranted(RequestWithCookie(genuine[..^4] + "AAAA"), 10));
        Assert.False(access.IsGranted(RequestWithCookie(fromAnotherKey), 10));
        Assert.False(access.IsGranted(RequestWithCookie(null), 10));
    }

    [Fact]
    public void AccessCookie_Expires()
    {
        var provider = new EphemeralDataProtectionProvider();
        var access = new EntranceVoucherAccess(provider);
        var expired = provider.CreateProtector(EntranceVoucherAccess.ProtectorPurpose)
            .ToTimeLimitedDataProtector().Protect("10", DateTimeOffset.UtcNow.AddMinutes(-1));

        Assert.False(access.IsGranted(RequestWithCookie(expired), 10));
    }

    [Fact]
    public void AccessCookie_IsHiddenFromScripts_AndRemembersEarlierVouchers()
    {
        var access = new EntranceVoucherAccess(new EphemeralDataProtectionProvider());

        var first = new DefaultHttpContext();
        access.Grant(first, 10);
        var setCookie = first.Response.Headers.SetCookie.ToString();
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("expires=", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("max-age=", setCookie, StringComparison.OrdinalIgnoreCase);

        // A second applicant is verified in the same browser: both forms stay reachable.
        var second = new DefaultHttpContext();
        second.Request.Headers.Cookie = setCookie.Split(';')[0];
        access.Grant(second, 11);
        var third = new DefaultHttpContext();
        third.Request.Headers.Cookie = second.Response.Headers.SetCookie.ToString().Split(';')[0];

        Assert.True(access.IsGranted(third, 10));
        Assert.True(access.IsGranted(third, 11));
        Assert.False(access.IsGranted(third, 12));
    }
}
