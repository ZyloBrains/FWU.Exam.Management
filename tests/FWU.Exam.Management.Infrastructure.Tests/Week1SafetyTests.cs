using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Payments;
using FWU.Exam.Management.Domain.Entities.Permissions;
using FWU.Exam.Management.Domain.Helpers;
using FWU.Exam.Management.Infrastructure.Services;
using FWU.Exam.Management.Infrastructure.Services.Permissions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

public class Week1SafetyTests
{
    [Theory]
    [InlineData("2026-12-23T18:14:59", "2026-12-23")]
    [InlineData("2026-12-23T18:15:00", "2026-12-24")]
    public void NepalDate_ChangesAtMidnightInNepal(string utc, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), NepalClock.DateAt(DateTime.Parse(utc)));

    [Theory]
    [InlineData("GET", false)]
    [InlineData("HEAD", false)]
    [InlineData("POST", true)]
    public void OnlySubmittedForms_CountTowardsTheLoginLimit(string method, bool counts) =>
        Assert.Equal(counts, FWU.Exam.Management.Web.Helpers.AccountActionRateLimitKey.Counts(method));

    [Fact]
    public void GradePoint_FollowsAnEditedScheme()
    {
        using var db = new TestDb(TestTenantContext.Standard());
        GradingScheme Scheme(decimal point) => new() { Id = 9001, Name = "S", GradeDefinitions = [new GradeDefinition { GradeLetter = "A", GradePoint = point }] };

        Assert.Equal(3.6m, new GradeCalculationService(db.Context).GetGradePointValue("A", Scheme(3.6m)));
        Assert.Equal(4.0m, new GradeCalculationService(db.Context).GetGradePointValue("A", Scheme(4.0m)));
    }

    [Theory]
    [InlineData(null, false)] // started, perhaps abandoned: the student may still pay
    [InlineData(0, false)]
    [InlineData(3, true)]
    public async Task UnderVerification_IsOnlyAPaymentWaitingForAnAnswer(int? status, bool expected)
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            TestData.SeedBase(ctx);
            ctx.StudentRegistrations.Add(TestData.StudentRegistration(1, "stu1@test.com"));
            ctx.ExamSchedules.Add(TestData.Schedule(22, 1, TestData.Regular,
                DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(1)), DateTime.UtcNow.AddMonths(2)));
        });
        db.Context.Database.ExecuteSqlRaw("PRAGMA foreign_keys=OFF");
        db.Context.Set<PaymentRequestLog>().Add(new PaymentRequestLog
        {
            TenantId = TestData.TenantId, ExamScheduleId = 22, StudentRegistrationId = 1, PaymentRequestLogStatus = status
        });
        await db.Context.SaveChangesAsync();

        var service = new StudentDashboardService(db.Context, new TestUserContext(),
            NullLogger<StudentDashboardService>.Instance, new NullKhaltiService(), new FeeResolver(db.Context));
        Assert.Equal(expected, await service.HasPaymentUnderVerificationAsync(22, 1));
    }

    [Fact]
    public async Task Permissions_ComeFromTheUsersOwnRoles_AndOnlyActiveOnes()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            ctx.Roles.AddRange(new IdentityRole { Id = "r1", Name = "R1" }, new IdentityRole { Id = "r2", Name = "R2" });
            ctx.Users.Add(TestData.User("u1", "u1@test.com"));
            ctx.UserRoles.Add(new IdentityUserRole<string> { UserId = "u1", RoleId = "r1" });
            ctx.Set<Permission>().AddRange(
                new Permission { Id = 9001, Name = "a.view", Group = "a", IsActive = true },
                new Permission { Id = 9002, Name = "a.off", Group = "a", IsActive = false },
                new Permission { Id = 9003, Name = "b.view", Group = "b", IsActive = true });
            ctx.Set<RolePermission>().AddRange(
                new RolePermission { RoleId = "r1", PermissionId = 9001 },
                new RolePermission { RoleId = "r1", PermissionId = 9002 },
                new RolePermission { RoleId = "r2", PermissionId = 9003 });
        });
        var service = new PermissionService(db.Context, new MemoryCache(new MemoryCacheOptions()), new TestAuditLogWriter());

        Assert.Equal(["a.view"], await service.GetUserPermissionsAsync("u1"));
    }

    [Theory]
    [InlineData("Development", 0)]
    [InlineData("Production", 1)]
    public async Task ESewaSkipVerification_WorksOnlyInDevelopment(string environment, int expectedCalls)
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            TestData.SeedBase(ctx);
            ctx.Set<ESewaConfiguration>().Add(new ESewaConfiguration
            {
                TenantId = TestData.TenantId, ProductCode = "P", SecretKey = "K",
                PostUrl = "https://esewa.test/post", VerifyUrl = "https://esewa.test/verify"
            });
        });
        var handler = new CountingHandler();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ESewaConfig:SkipVerification"] = "true" }).Build();
        var service = new ESewaService(db.Context, new HttpClient(handler), configuration, new Env(environment));

        var response = await service.VerifyTransactionAsync("t1", 100m);

        Assert.Equal(expectedCalls, handler.Calls);
        Assert.Equal(expectedCalls == 0 ? "COMPLETE" : "PENDING", response!.Status);
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent("{\"status\":\"PENDING\"}") });
        }
    }

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
