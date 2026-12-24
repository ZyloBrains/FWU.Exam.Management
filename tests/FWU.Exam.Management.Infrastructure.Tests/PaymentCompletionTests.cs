using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Payments;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Audit C4: one real payment must credit exactly one exam form, however many
/// callbacks, admins or reconciliation runs try to complete it.
/// </summary>
public class PaymentCompletionTests
{
    private const string Email = "stu@test.com";
    private const int ScheduleId = 21;

    private static StudentDashboardService CreateService(TestDb db) =>
        new(db.Context, new TestUserContext(), NullLogger<StudentDashboardService>.Instance, new NullKhaltiService(), new FeeResolver(db.Context));

    private static TestDb CreateDb(params PaymentRequestLog[] logs) =>
        new(TestTenantContext.Standard(), ctx =>
        {
            TestData.SeedBase(ctx);
            ctx.StudentRegistrations.Add(TestData.StudentRegistration(1, Email));
            ctx.ExamSchedules.Add(TestData.Schedule(ScheduleId, 2, TestData.Regular, null, null));
            ctx.Set<PaymentType>().Add(new PaymentType { Id = 1, PaymentTypeName = "Khalti", IsActive = true });
            ctx.PaymentRequestLogs.AddRange(logs);
        });

    private static PaymentRequestLog Log(int id, string provider = PaymentProviders.Khalti, int? status = null) => new()
    {
        Id = id,
        TenantId = TestData.TenantId,
        PaymentRequestLogStatus = status,
        PaymentStatus = status == 1 ? PaymentStatusValues.Completed : PaymentStatusValues.Initiated,
        PaymentProvider = provider,
        InvoiceNumber = $"INV-{id}",
        ForwardedTimestamp = DateTime.UtcNow,
        FullName = "Test Student",
        Amount = 1000,
        FullRequestContent = "{}",
        PaymentTypeId = 1,
        StudentRegistrationId = 1,
        ExamScheduleId = ScheduleId,
        ProviderReferenceId = $"pidx-{id}",
        TransactionId = $"pidx-{id}"
    };

    [Fact]
    public async Task CompletePaymentOnce_CompletesThePayment_AndRunsRegistrationOnce()
    {
        using var db = CreateDb(Log(1));
        var service = CreateService(db);
        var registrations = 0;

        var outcome = await service.CompletePaymentOnceAsync(1, "TXN-1", "{}", "verified",
            () => { registrations++; return Task.CompletedTask; });

        Assert.Equal(PaymentCompletionOutcome.Completed, outcome);
        Assert.Equal(1, registrations);

        db.Context.ChangeTracker.Clear();
        var log = await db.Context.PaymentRequestLogs.SingleAsync(l => l.Id == 1);
        Assert.Equal(1, log.PaymentRequestLogStatus);
        Assert.Equal(PaymentStatusValues.Completed, log.PaymentStatus);
        Assert.Equal("TXN-1", log.ProviderTransactionId);
        Assert.Equal("Khalti:TXN-1", log.GatewaySettlementKey);
        Assert.NotNull(log.PaidAt);
        Assert.Single(await db.Context.Set<PaymentResponseLog>().Where(r => r.PaymentRequestLogId == 1 && r.IsSuccess).ToListAsync());
    }

    [Fact]
    public async Task CompletePaymentOnce_SecondCallForSameLog_DoesNotRegisterAgain()
    {
        using var db = CreateDb(Log(1));
        var service = CreateService(db);
        var registrations = 0;
        Task Register() { registrations++; return Task.CompletedTask; }

        var first = await service.CompletePaymentOnceAsync(1, "TXN-1", "{}", "callback", Register);
        var replay = await service.CompletePaymentOnceAsync(1, "TXN-1", "{}", "replayed callback", Register);
        var manual = await service.CompletePaymentOnceAsync(1, "ADMIN-1", "remark", "manual confirm", Register);

        Assert.Equal(PaymentCompletionOutcome.Completed, first);
        Assert.Equal(PaymentCompletionOutcome.AlreadyCompleted, replay);
        Assert.Equal(PaymentCompletionOutcome.AlreadyCompleted, manual);
        Assert.Equal(1, registrations);
        Assert.Single(await db.Context.Set<PaymentResponseLog>().Where(r => r.PaymentRequestLogId == 1).ToListAsync());
    }

    [Fact]
    public async Task CompletePaymentOnce_SameGatewayTransaction_CannotSettleASecondLog()
    {
        using var db = CreateDb(Log(1), Log(2));
        var service = CreateService(db);
        var registrations = 0;
        Task Register() { registrations++; return Task.CompletedTask; }

        var first = await service.CompletePaymentOnceAsync(1, "TXN-1", "{}", "callback", Register);
        var second = await service.CompletePaymentOnceAsync(2, "TXN-1", "{}", "replayed onto another log", Register);

        Assert.Equal(PaymentCompletionOutcome.Completed, first);
        Assert.Equal(PaymentCompletionOutcome.DuplicateGatewayTransaction, second);
        Assert.Equal(1, registrations);

        db.Context.ChangeTracker.Clear();
        var untouched = await db.Context.PaymentRequestLogs.SingleAsync(l => l.Id == 2);
        Assert.Null(untouched.PaymentRequestLogStatus);
        Assert.Null(untouched.GatewaySettlementKey);
    }

    [Fact]
    public async Task CompletePaymentOnce_TransactionUsedByALogCompletedBeforeTheKeyExisted_IsStillRejected()
    {
        // Rows completed before GatewaySettlementKey was added have no key; the
        // provider transaction id on them must still block a replay.
        var legacy = Log(1, status: 1);
        legacy.ProviderTransactionId = "TXN-OLD";
        using var db = CreateDb(legacy, Log(2));
        var service = CreateService(db);

        var outcome = await service.CompletePaymentOnceAsync(2, "TXN-OLD", "{}", "replay", () => Task.CompletedTask);

        Assert.Equal(PaymentCompletionOutcome.DuplicateGatewayTransaction, outcome);
    }

    [Fact]
    public async Task CompletePaymentOnce_WhenRegistrationFails_LeavesThePaymentUnpaid()
    {
        using var db = CreateDb(Log(1));
        var service = CreateService(db);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CompletePaymentOnceAsync(1, "TXN-1", "{}", "callback",
                () => throw new InvalidOperationException("registration failed")));

        var log = await db.Context.PaymentRequestLogs.AsNoTracking().SingleAsync(l => l.Id == 1);
        Assert.Null(log.PaymentRequestLogStatus);
        Assert.Null(log.GatewaySettlementKey);
        Assert.Empty(await db.Context.Set<PaymentResponseLog>().Where(r => r.PaymentRequestLogId == 1).ToListAsync());

        // The payment can still be completed by a later, successful attempt.
        var retry = await service.CompletePaymentOnceAsync(1, "TXN-1", "{}", "reconciliation", () => Task.CompletedTask);
        Assert.Equal(PaymentCompletionOutcome.Completed, retry);
    }

    [Fact]
    public async Task CompletePaymentOnce_WaiverReferences_AreNotTreatedAsGatewayTransactions()
    {
        // Two waiver logs can carry the same internal reference; neither is a gateway
        // transaction, so no settlement key is written and both may complete.
        using var db = CreateDb(Log(1, PaymentProviders.Waiver), Log(2, PaymentProviders.Waiver));
        var service = CreateService(db);

        var first = await service.CompletePaymentOnceAsync(1, "INV-SAME", "{}", "waiver", () => Task.CompletedTask);
        var second = await service.CompletePaymentOnceAsync(2, "INV-SAME", "{}", "waiver", () => Task.CompletedTask);

        Assert.Equal(PaymentCompletionOutcome.Completed, first);
        Assert.Equal(PaymentCompletionOutcome.Completed, second);
        Assert.All(await db.Context.PaymentRequestLogs.AsNoTracking().ToListAsync(), l => Assert.Null(l.GatewaySettlementKey));
    }

    [Fact]
    public async Task CompletedPayment_IsNotDowngraded_ByLateFailureOrPendingUpdates()
    {
        using var db = CreateDb(Log(1));
        var service = CreateService(db);
        await service.CompletePaymentOnceAsync(1, "TXN-1", "{}", "callback", () => Task.CompletedTask);

        await service.UpdatePaymentRequestLogAsync(1, "", false, "{}", "late failure callback");
        await service.MarkPaymentLogPendingVerificationAsync(1, "{}", "repeat callback could not be verified");

        db.Context.ChangeTracker.Clear();
        var log = await db.Context.PaymentRequestLogs.SingleAsync(l => l.Id == 1);
        Assert.Equal(1, log.PaymentRequestLogStatus);
        Assert.Equal(PaymentStatusValues.Completed, log.PaymentStatus);
        Assert.Equal("TXN-1", log.ProviderTransactionId);
    }

    [Fact]
    public void GatewaySettlementKey_HasAUniqueIndex()
    {
        using var db = CreateDb();
        var index = db.Context.Model.FindEntityType(typeof(PaymentRequestLog))!
            .GetIndexes()
            .Single(i => i.Properties.Select(p => p.Name).SequenceEqual([nameof(PaymentRequestLog.GatewaySettlementKey)]));

        Assert.True(index.IsUnique);
    }
}
