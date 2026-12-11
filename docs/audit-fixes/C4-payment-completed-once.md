# C4 · A payment is completed once, by whichever path reaches it first

One real payment could credit two exam forms: a double click, a replayed gateway callback or two admins confirming at once could each create an exam registration, and a signed gateway response for one payment could settle a different, unpaid form. Now every path completes a payment through one atomic step, callbacks complete only the signed-in student's own payment that matches the gateway reference, and one gateway transaction can settle only one payment log.

## What was wrong

Exam-form payments (`PaymentRequestLog`) are marked paid by these paths. In `StudentDashboardController`: `ESewaCallback` (with callback data, or with a status check when eSewa sends none), `KhaltiCallback` and the fee-waiver path `CompleteWaivedRegistrationAsync`. In `PaymentReconciliationService`: the single-payment check (`ReconcilePaymentAsync`), "Check All Pending" (`ReconcilePendingWithDetailsAsync`), the background poller (`ReconcilePendingBatchAsync`) and manual confirm (`ConfirmPaymentManuallyAsync`). The audit's list leaves out the waiver path, which followed the same pattern.

- **No atomic completion.** Each path checked "not paid yet" with a plain read (`ESewaCallback` did not check at all), ran the registration step (`HandlePostPaymentRegistration` in the controller, `CompleteExamRegistrationAsync` in the reconciliation service), then marked the log paid (`UpdatePaymentRequestLogAsync`, or the private `UpdateLogAsync`) in separate saves, with no transaction. The registration step's own "does a registration exist?" check is also a read followed by an insert. Two requests at the same moment could both get through and create two exam registrations, admit cards and symbol numbers. A refresh of the eSewa return page processed the payment again.
- **eSewa callback not tied to the payment.** The log came from the session first, then from the `uuid` query parameter (`FindPaymentLogByTransactionUuidAsync`), then from the student's latest pending log; the first two were not checked against the signed-in student. The signed payload was verified with eSewa using the payload's own uuid and amount, but the log completed was the one resolved earlier, and its amount was never compared. A valid signed response from one payment could complete another, unpaid log.
- **Khalti callback not tied to the payment.** The log named by the signed state token was rejected only if it was a Khalti log whose `ProviderReferenceId` and `TransactionId` were both set and both different from the `pidx`. The invoice fallback (`purchase_order_id`) accepted any Khalti log with that invoice number, whatever its `pidx`. A last fallback after the Khalti lookup took any log found by `pidx`. None of them checked that the log belonged to the signed-in student. The Khalti amount check already existed and is unchanged.
- **No database rule.** Nothing stopped one gateway transaction from completing two logs. The only lock was the static `SemaphoreSlim _batchLock` in `PaymentReconciliationService`; it works inside one process, and only "Check All Pending" takes it.
- **Repeating invoice numbers.** They were `INV-{yyyyMMddHHmmss}-{registrationId}`, so two attempts in the same second shared one. The audit found the result in the dev database: logs 112 and 113 share an invoice and a provider transaction id, both Completed, one second apart.
- **Paid was not final.** A late "failed" callback could set a paid log back to Failed through `UpdatePaymentRequestLogAsync`, and `MarkPaymentLogPendingVerificationAsync` could move a paid log back to pending.

## What changed

**One completion step.** New `IStudentDashboardService.CompletePaymentOnceAsync(logId, reference, responseData, responseMessage, completeRegistrationAsync)` in `StudentDashboardService`. It returns the new enum `PaymentCompletionOutcome` (`Completed`, `AlreadyCompleted`, `NotFound`, `DuplicateGatewayTransaction`) and works in this order:

1. Reads the log through the tenant filter. Missing gives `NotFound`; status 1 gives `AlreadyCompleted`.
2. For a log whose `PaymentProvider` is `Khalti` or `Esewa` and a non-empty reference, builds the settlement key `{PaymentProvider}:{reference}`. If another completed log, in any tenant, has that key, or has the same provider and the reference as its `ProviderTransactionId` or `TransactionId`, it returns `DuplicateGatewayTransaction` and changes nothing.
3. Opens a transaction, or joins the caller's. On SQL Server, when the log has a `StudentRegistrationId`, it takes `sp_getapplock` on `exam-form:{ExamScheduleId}:{StudentRegistrationId}`: exclusive, held until the transaction ends, 15-second timeout, throws if not granted.
4. Claims the log with one `ExecuteUpdateAsync`: where `Id` matches and status is not 1, set status 1, `PaymentStatus = Completed` and `GatewaySettlementKey`. Zero rows: rollback, `AlreadyCompleted`. A unique-index violation (SQL errors 2601/2627): rollback, `DuplicateGatewayTransaction`.
5. Runs the caller's registration step, then `UpdatePaymentRequestLogAsync` (transaction ids, `PaidAt`, `VerifiedAt`, success response log), then commits. If anything throws, it rolls back, clears the change tracker so a later save cannot write the rolled-back state, and rethrows. The log stays unpaid.

Every path listed above now calls it: the reconciliation checks through `CompletePaymentAsync`, manual confirm directly. The private `UpdateLogAsync` is removed. The `PaymentVerified`, `PaymentProcessed`, `PaymentReconciled` and `PaymentConfirmedManually` audit entries and the "exam form submitted" notification happen only when the outcome is `Completed`. `_batchLock` is unchanged; double completion no longer depends on it.

**Settlement key column.** New nullable `PaymentRequestLog.GatewaySettlementKey` (`nvarchar(260)`) with the filtered unique index `IX_PaymentRequestLogs_GatewaySettlementKey` (`WHERE [GatewaySettlementKey] IS NOT NULL`), configured in `AppDbContext`. Only the claim writes it. Waiver logs never get one. A manual confirm of a Khalti or eSewa log uses the log's stored `TransactionId` (or `ADMIN-{id}`) as the reference, so the key holds that value.

**A gateway transaction that was already used.** In the callbacks, `HoldDuplicateGatewayTransactionAsync` writes a warning audit entry (`PaymentVerificationFailed`, reason `duplicate_gateway_transaction`), marks the log pending verification (status 3) and shows the student the "under verification" message. In reconciliation, `DescribeUncompletedOutcomeAsync` returns "Gateway transaction '...' has already settled another payment. This payment was not confirmed; manual review required.", adds a failed response-log row and the same audit entry, and leaves the log status alone. For `AlreadyCompleted`, reconciliation answers "Payment is already marked as paid." and the callbacks show the normal success page.

**Callbacks bound to the student and the payment.**

- New helpers `GetOwnStudentRegistrationIdAsync` (finds the student by user id; the old eSewa fallback went by e-mail) and `IsOwnPaymentLog`. Every log a callback uses must carry the signed-in student's `StudentRegistrationId`.
- `ESewaCallback` looks the log up by `uuid` first, now with `GetPaymentLogByProviderReferenceAsync` (it also matches `ProviderReferenceId`, which keeps the uuid after completion overwrites `TransactionId`), then by session, then the student's latest pending log. A new guard, `RedirectIfPaymentAlreadyCompletedAsync`, sends a paid log straight to the success page. After the signature check, the log is the one started with the signed payload's `transaction_uuid`. If that is not one of the student's logs, a `uuid_not_owned` warning is audited and the payment goes to the existing "could not be linked" path, which holds it for the exam office. New amount check: the paid amount and the log amount, each rounded to whole rupees, must match; otherwise the log is held as pending verification (reason `amount_mismatch`).
- `KhaltiCallback` accepts the state-token log, the invoice log or the `pidx` log only when `IsBoundKhaltiLog` holds: the student's own log, provider Khalti, and `ProviderReferenceId` or `TransactionId` equal to the `pidx`. The `pidx` lookup now runs before the idempotency guard; the unchecked fallback after the Khalti lookup is gone.
- `HandlePostPaymentRegistration` throws `InvalidOperationException` when the log is not the signed-in student's, which rolls the completion back.

**Paid is final.** `UpdatePaymentRequestLogAsync` and `MarkPaymentLogPendingVerificationAsync` reload the log first (the claim is a set-based UPDATE the change tracker does not see) and ignore a failure or pending update on a completed log.

**Invoice numbers.** `NewInvoiceNumber` builds `INV-{yyyyMMddHHmmss}-{registrationId}-{6 hex characters from 3 random bytes}` in `ApplyAgain`, `ESewaPayment`, `KhaltiPayment` and the waiver path. That is at most 36 characters; the column allows 50.

## Why this way

- **The claim is inside the transaction.** The audit sketched a claim to a "Processing" status, followed by a transaction for the registration and completion. Here the claim runs inside that transaction and sets the paid state directly, so a failure also undoes the claim and a later attempt can still complete the payment (a test shows this). A concurrent caller blocks on the row lock until the first transaction ends, then matches zero rows (code comment).
- **A new key column, not the audit's unique indexes on `InvoiceNumber` and on (`PaymentProvider`, `ProviderTransactionId`).** The key is written only when a gateway payment completes, so all existing rows are null and never block the index (code comment). The dev data already holds completed duplicates (logs 112 and 113), and a unique index on the existing columns cannot be created over duplicate values.
- **A lookup and an index.** The lookup catches references on rows completed before the column existed; the index catches two logs racing with the same reference (code comment).
- **Only Khalti and eSewa logs get a key.** Waiver references are internal and say nothing about money received (code comment); two waiver logs may share one.
- **An app lock per student and schedule.** A double click can start two payment attempts, so two different logs can each win their own claim. The registration step checks "does one exist?" before inserting, so completions for one student and schedule are run one at a time (code comment). The lock is skipped on other database providers, such as the SQLite used by the tests.
- **The registration step is passed in.** The controller and the reconciliation service keep their own registration code (`HandlePostPaymentRegistration`, `CompleteExamRegistrationAsync`), and both now run inside the same claim and transaction.
- **The ownership check is repeated in `HandlePostPaymentRegistration`.** Callers check first; the throw rolls the completion back if a caller ever forgets (code comment).
- **The gateway's own reference picks the log.** The signed eSewa payload names the payment eSewa is returning for, so it decides which log is paid. A Khalti log must match the `pidx`, because otherwise the `pidx` of one paid transaction could settle any other Khalti log (code comments).
- **Hold, do not fail.** Amount mismatches, unknown uuids and reused gateway transactions are held as pending verification for the exam office, because money may have been taken and cannot be confirmed automatically (code comments). The existing Khalti amount check already worked this way.
- **A random invoice suffix.** It makes every payment attempt's invoice distinct (code comment).

## How it was checked

`PaymentCompletionTests` (new, in `tests/FWU.Exam.Management.Infrastructure.Tests`) has 8 test cases, all `[Fact]`. They run `StudentDashboardService` against the SQLite in-memory `TestDb` and prove that:

- a completion sets status 1, `PaymentStatus`, `ProviderTransactionId`, `GatewaySettlementKey` (`Khalti:TXN-1`) and `PaidAt`, writes one success response log and runs the registration step once;
- a replayed callback and a later manual confirm on the same log get `AlreadyCompleted`, run no registration and write nothing;
- the same reference on a second log gets `DuplicateGatewayTransaction` and leaves that log untouched;
- a reference held only in the `ProviderTransactionId` of a log completed before the key existed still blocks a second log;
- when the registration step throws, the log stays unpaid with no key and no response log, and a later attempt completes it;
- two waiver logs with the same reference both complete, without keys;
- a late failure update and a pending-verification update do not downgrade a completed log;
- the EF model has a unique index on `GatewaySettlementKey`.

Not covered by automated tests: the controller changes (callback binding, eSewa amount check, invoice numbers), the reconciliation service changes, and the SQL Server-only parts (`sp_getapplock`, the 2601/2627 catch). The tests make one call after another, so they do not run two completions at the same time.

At this commit the full suite has 331 tests, and all pass except the three `StudentDashboardServiceTests` cases that already failed on `develop` (the H19 commit marks them `Category=KnownFailure`).

## Deploying it

- **Run the database script before the new code starts.** The column and its index ship in migration `20261202122204_AddSettlementKeyStudentLinkAndResultIndexes`, committed separately right after C11; this commit has no migration of its own. The script is `FWU.Exam.Management.Infrastructure/Data/Migrations/20261202122204_AddSettlementKeyStudentLinkAndResultIndexes.sql`. The entity now maps `GatewaySettlementKey`, so until the column exists every query that loads a `PaymentRequestLog` fails with "Invalid column name". The index cannot fail on existing data, because the new column starts empty.
- **The script also carries other items' changes.** Run the whole file as it is: it sets `QUOTED_IDENTIFIER ON` (filtered indexes need it) and `XACT_ABORT ON`, and runs as one transaction. It first stops if a grading scheme has two grade bands with the same minimum percentage; then nothing in it is applied, this column included. Correct the bands under Exams > Grading Schemes and run it again. It does nothing if the migration is already recorded in `__EFMigrationsHistory`.
- No new settings or permissions.
- **What users will notice.** Invoice numbers have a six-character suffix. Refreshing the eSewa return page shows the success page without processing the payment again. A payment shows as "under verification" and waits in Payment Reconciliation when its eSewa amount differs from the form, when the signed eSewa response names a payment the student did not start, or when its gateway transaction already settled another log.
- **Watch after release.** Audit entries `PaymentVerificationFailed` with reason `duplicate_gateway_transaction`, `amount_mismatch` or `uuid_not_owned`. Errors containing "Could not acquire the payment completion lock." mean a completion waited more than 15 seconds and was rolled back; the payment stays unpaid until a later callback, reconciliation run or manual confirm completes it.

## Left open

- Rows completed before this release have no `GatewaySettlementKey`, so the unique index guards new completions only. For older rows the only guard is the `ProviderTransactionId`/`TransactionId` lookup in `CompletePaymentOnceAsync`. Existing double completions, such as dev logs 112 and 113, are not found or repaired.
- `InvoiceNumber` has no unique index. The random suffix makes a repeat unlikely, but the database does not enforce it.
- A log held as a duplicate stays in the pending list. Each "Check All Pending" run, and each background run when `PaymentReconciliation:IntervalMinutes` is set, checks it again and adds another failed response-log row and warning audit entry, until the exam office confirms or fails it.
- The claim is a set-based UPDATE and skips SaveChanges interceptors, so the data-change row from `AuditLogInterceptor` no longer shows the change of status, `PaymentStatus` and `GatewaySettlementKey`. The activity audit entries listed above still record the completion.
- The entrance-exam eSewa flow (`EntranceExamApplicationService.CompleteEsewaPaymentAsync`, called from `EntranceController`) marks `PaymentRequestLogs` paid with its own check-then-save and does not use `CompletePaymentOnceAsync`. It was outside this item.
