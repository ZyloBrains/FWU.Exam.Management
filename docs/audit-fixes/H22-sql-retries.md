# H22 · Transient Azure SQL faults are retried outside application transactions

Azure SQL drops connections, fails over and throttles as a matter of routine, and the app turned every such blip into an error for the user. Queries and single saves are now retried automatically; work inside a transaction the application opened itself still runs once and fails as before.

## What was wrong

`FWU.Exam.Management.Web/EntryPoint.cs` registered the context with:

```csharp
options.UseSqlServer(defaultConnection, sql => sql.CommandTimeout(120));
```

No execution strategy was set, so EF Core used its default SQL Server strategy, which never retries. A failover, a reconfiguration, throttling or a dropped connection reached whoever was mid-request as an exception and an error page. The audit's example: a student whose payment goes through during such a blip is shown the payment-failure page.

Every command could also run for 120 seconds. The audit notes that under load, slow scans then hold pooled connections for up to two minutes and can drain the default pool of 100.

The audit's fix was `EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: 10 s)`, a 30-second timeout, and moving the flows that call `BeginTransactionAsync` into `context.Database.CreateExecutionStrategy().ExecuteAsync(...)`. The two steps only work together, and the second has a cost the audit does not discuss:

- EF's stock retrying strategy throws `InvalidOperationException` ("does not support user-initiated transactions") as soon as a command runs inside a transaction the application opened. Turning it on without the wrapping would break each of those flows on every call.
- Inside `ExecuteAsync`, EF replays the whole unit after a fault. These units create accounts, issue registration numbers and set ids on the caller's entities, so a blind replay could do that work twice.

## What changed

**Retry strategy.** New class `TransactionAwareRetryStrategy` in `FWU.Exam.Management.Infrastructure/Data/`. It derives from EF's `SqlServerRetryingExecutionStrategy` with the audit's numbers: `MaxRetries = 5`, `MaxDelay = 10 s`, and `errorNumbersToAdd: null`, so EF's own list of SQL Server transient errors decides what counts as transient.

- Outside an application transaction it acts like the stock strategy. A query or a single `SaveChanges` that hits a transient fault is retried with back-off, up to five times. Other errors are not retried.
- While `Database.CurrentTransaction` is set (the application called `BeginTransaction`), the overridden `OnFirstExecution` does not throw; it clears the recorded exceptions and lets the command run. The overridden `ShouldRetryOn` returns false, so a fault propagates exactly as it did before.
- A `SaveChanges` outside an application transaction opens its own transaction. That transaction is already gone when the failure is checked, so the whole save is retried.
- Once the application's transaction ends, retries apply again.

**Wiring and settings.** `EntryPoint.cs` reads two settings before `AddDbContext<AppDbContext>`:

| Setting | Default | Effect |
|---|---|---|
| `Database:RetryOnTransientFaults` | `true` | When true, `UseSqlServer` registers `TransactionAwareRetryStrategy`. When false, no strategy is set: the old behaviour. |
| `Database:CommandTimeoutSeconds` | `120` | Passed to `sql.CommandTimeout(...)`. Missing, zero or negative falls back to 120. |

No service code changes. The flows that call `BeginTransactionAsync` are untouched.

## Why this way

- **A custom strategy rather than `EnableRetryOnFailure`.** The stock strategy refuses application-opened transactions. This one retries wherever a replay is safe without help (one query, one save) and runs the transactional units once, so no existing flow breaks and none is replayed half-done. The class comment gives the route for later: make a unit replayable, then wrap it in `CreateExecutionStrategy().ExecuteAsync(...)`.
- **The transaction check is in `OnFirstExecution` and `ShouldRetryOn`, not in `RetriesOnFailure`.** EF reads `RetriesOnFailure` while it is still building the context's services, and asking for the transaction there deadlocks (code comment). As a result, `RetriesOnFailure` does not depend on whether a transaction is open.
- **The audit's retry numbers.** Five retries, a 10-second cap on the delay and EF's default error list, as the audit proposed.
- **Optional settings with safe defaults.** Nothing needs configuring to deploy, and retries can be switched off without a code change. The timeout is now a setting, but its default stays at the old 120 seconds. The audit's 30 seconds comes with a separate, longer timeout for exports and jobs, which this change does not add.

## How it was checked

`TransactionAwareRetryStrategyTests`, 5 cases (`[Fact]`), run on an in-memory SQLite database with the strategy plugged in. A transient fault is simulated by throwing `TimeoutException`, which EF's SQL Server detector treats as transient.

- `OutsideATransaction_ATransientFaultIsRetried`: one fault, then success; the operation ran twice.
- `OutsideATransaction_AnOrdinaryErrorIsNotRetried`: an `InvalidOperationException` runs once and propagates.
- `InsideAnApplicationTransaction_QueriesAndSavesRunAsBefore`: inside `BeginTransactionAsync`, a query, `SaveChangesAsync` and `ExecuteUpdateAsync` run and commit. The stock strategy throws here.
- `InsideAnApplicationTransaction_ATransientFaultIsNotRetried`: inside a transaction, a transient fault runs once and propagates unchanged.
- `AfterTheTransactionEnds_RetriesApplyAgain`: after a transaction is rolled back and disposed, a transient fault is retried again.

The tests never raise real SQL Server error numbers, so EF's list of transient SQL errors is not exercised.

Smoke test on a throwaway LocalDB database built from the migrations, with retries on: login, list pages, and the convert-to-admission flow, which at this commit runs inside its own transaction.

At this commit the full suite has 420 tests, and all pass except the three known `StudentDashboardServiceTests` failures, marked `Category=KnownFailure` (see H19).

## Deploying it

- No database change.
- Both settings are optional. As App Service settings or environment variables they are `Database__RetryOnTransientFaults` and `Database__CommandTimeoutSeconds`. They are read once at startup, so a change takes effect after a restart. A value that is not a valid boolean or whole number stops the app at startup.
- To turn retries off, set `Database__RetryOnTransientFaults` to `false`.
- What users notice: during a transient fault a request now waits while EF retries (up to five times, at most 10 seconds between attempts) instead of failing at once.
- When the retries run out, the logged error is EF's `RetryLimitExceededException` with the SQL error inside it, not the bare SQL error.

## Left open

- Five flows open their own transaction, so they are not retried and a transient fault still fails the request. Each must be made safe to replay before it moves into `CreateExecutionStrategy().ExecuteAsync(...)`:
  - `ExamScheduleService.DeleteExamScheduleAsync`
  - `StudentDashboardService.CompletePaymentOnceAsync` (payment completion, added by C4). The audit's payment example is therefore only partly covered.
  - `StudentRegistrationService.CreateStudentRegistrationAsync` and `UpdateStudentRegistrationAsync`
  - `SubjectOfferingService.SaveSubjectOfferingChangesAsync`
- The audit's list also named `EntranceExamApplicationService.ConvertToAdmissionAsync`. It still opens its own transaction at this commit; the separate convert-to-admission fix in this batch (CONV) replaces that with a single `SaveChanges`, which is retried like any other save.
- The command timeout is still 120 seconds. The audit asks for 30 seconds, with a longer timeout for exports and jobs.
