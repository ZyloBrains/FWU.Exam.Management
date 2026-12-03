using FWU.Exam.Management.Infrastructure.Data;
using FWU.Exam.Management.Infrastructure.Interceptor;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Audit H22: transient SQL faults are retried, except inside a transaction the
/// application opened itself, which must run exactly once.
/// </summary>
public class TransactionAwareRetryStrategyTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly AppDbContext _context;

    public TransactionAwareRetryStrategyTests()
    {
        _connection.Open();
        var tenant = TestTenantContext.Standard();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection, sqlite => sqlite.ExecutionStrategy(dependencies => new TransactionAwareRetryStrategy(dependencies)))
            .AddInterceptors(new TenantSaveChangesInterceptor(tenant, NullLogger<TenantSaveChangesInterceptor>.Instance))
            .Options;
        _context = new AppDbContext(options, NullLogger<AppDbContext>.Instance, tenant);
        _context.Database.EnsureCreated();
        TestData.SeedBase(_context);
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    // The SQL Server transient-fault detector treats a timeout as transient.
    private static Exception TransientFault() => new TimeoutException("simulated transient fault");

    [Fact]
    public async Task OutsideATransaction_ATransientFaultIsRetried()
    {
        var strategy = _context.Database.CreateExecutionStrategy();
        var attempts = 0;

        var result = await strategy.ExecuteAsync(async () =>
        {
            if (++attempts == 1) throw TransientFault();
            return await _context.Programs.CountAsync();
        });

        Assert.Equal(2, attempts);
        Assert.True(result > 0);
    }

    [Fact]
    public async Task OutsideATransaction_AnOrdinaryErrorIsNotRetried()
    {
        var strategy = _context.Database.CreateExecutionStrategy();
        var attempts = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() => strategy.ExecuteAsync(() =>
        {
            attempts++;
            throw new InvalidOperationException("a real bug");
#pragma warning disable CS0162
            return Task.CompletedTask;
#pragma warning restore CS0162
        }));

        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task InsideAnApplicationTransaction_QueriesAndSavesRunAsBefore()
    {
        // The stock retrying strategy throws here ("does not support user-initiated transactions").
        await using var transaction = await _context.Database.BeginTransactionAsync();

        var program = await _context.Programs.FirstAsync();
        program.ProgramName += " (edited)";
        await _context.SaveChangesAsync();
        await _context.Programs.Where(p => p.Id == program.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.IsActive, true));
        await transaction.CommitAsync();

        _context.ChangeTracker.Clear();
        Assert.EndsWith("(edited)", (await _context.Programs.SingleAsync(p => p.Id == program.Id)).ProgramName);
    }

    [Fact]
    public async Task InsideAnApplicationTransaction_ATransientFaultIsNotRetried()
    {
        var strategy = _context.Database.CreateExecutionStrategy();
        var attempts = 0;

        await using var transaction = await _context.Database.BeginTransactionAsync();

        await Assert.ThrowsAsync<TimeoutException>(() => strategy.ExecuteAsync(() =>
        {
            attempts++;
            throw TransientFault();
#pragma warning disable CS0162
            return Task.CompletedTask;
#pragma warning restore CS0162
        }));

        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task AfterTheTransactionEnds_RetriesApplyAgain()
    {
        await using (var transaction = await _context.Database.BeginTransactionAsync())
        {
            await transaction.RollbackAsync();
        }

        var strategy = _context.Database.CreateExecutionStrategy();
        Assert.True(strategy.RetriesOnFailure);

        var attempts = 0;
        await strategy.ExecuteAsync(() =>
        {
            if (++attempts == 1) throw TransientFault();
            return Task.CompletedTask;
        });
        Assert.Equal(2, attempts);
    }
}
