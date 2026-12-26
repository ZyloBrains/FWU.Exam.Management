-- P3 (FWUEMIS parity): the result confirmation lock. See the migration class
-- AddResultConfirmationLock and the P3-result-confirmation-lock write-up (removed from the repo 27 Dec 2026; in git history).
--
-- Data: adds three columns to ExamRegistrations (IsResultConfirmed bit NOT NULL default 0,
-- ResultConfirmedByUsername nvarchar(100) NULL, ResultConfirmedDate datetime2 NULL) and one
-- __EFMigrationsHistory row. No table row is inserted, updated or deleted; no result is
-- locked by this script. A result becomes confirmed only when the office publishes it or
-- clicks Lock results. Safe to re-run: a second run finds the history row and changes nothing.
--
-- Run before the code that maps the columns goes out, together with
-- Migrations/Prod_AddResultsUnconfirmPermission.sql. The old code does not read the
-- columns, so it keeps working after the script. XACT_ABORT rolls everything back if any
-- step fails. ExamRegistrations has about 395,000 rows; adding a column with a constant
-- default is a metadata change on SQL Server and takes seconds.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223200433_AddResultConfirmationLock'
)
BEGIN
    ALTER TABLE [ExamRegistrations] ADD [IsResultConfirmed] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223200433_AddResultConfirmationLock'
)
BEGIN
    ALTER TABLE [ExamRegistrations] ADD [ResultConfirmedByUsername] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223200433_AddResultConfirmationLock'
)
BEGIN
    ALTER TABLE [ExamRegistrations] ADD [ResultConfirmedDate] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223200433_AddResultConfirmationLock'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261223200433_AddResultConfirmationLock', N'10.0.9');
END;

COMMIT;
GO

