using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FWU.Exam.Management.Infrastructure.Data;

/// <summary>
/// Retries a query or a single SaveChanges when Azure SQL reports one of its routine
/// transient faults (a failover, throttling, a dropped connection), so those do not
/// reach the user as errors.
///
/// Work the application runs inside its own transaction (BeginTransaction) is left
/// alone and fails as it always did. EF could only retry it by replaying the whole
/// unit, and those units create accounts, issue registration numbers and set ids on
/// the caller's entities, so a blind replay could do the work twice. The stock
/// retrying strategy refuses such transactions outright; this one runs them unretried.
/// To give one of them retries, make it replayable and wrap it in
/// <c>context.Database.CreateExecutionStrategy().ExecuteAsync(...)</c>.
/// </summary>
public sealed class TransactionAwareRetryStrategy(ExecutionStrategyDependencies dependencies)
    : SqlServerRetryingExecutionStrategy(dependencies, MaxRetries, MaxDelay, errorNumbersToAdd: null)
{
    public const int MaxRetries = 5;
    public static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(10);

    // Read only while a command is being run or has just failed. It must not be read
    // from RetriesOnFailure: EF reads that property while it is still building the
    // context's services, and asking for the transaction there deadlocks.
    private bool InsideApplicationTransaction =>
        Dependencies.CurrentContext.Context.Database.CurrentTransaction != null;

    protected override void OnFirstExecution()
    {
        if (InsideApplicationTransaction)
        {
            // The base class throws here. Run the command once, with no retries.
            ExceptionsEncountered.Clear();
            return;
        }

        base.OnFirstExecution();
    }

    // A transaction EF opened itself (for one SaveChanges) is already gone by the time
    // its failure reaches this check, so those are still retried.
    protected override bool ShouldRetryOn(Exception? exception) =>
        !InsideApplicationTransaction && base.ShouldRetryOn(exception);
}
