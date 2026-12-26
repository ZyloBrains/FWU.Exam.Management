-- P1 (FWUEMIS parity): mark statuses on subject results. See the migration class
-- AddMarkStatusToExamSubjectResults and the P1-mark-status-tokens write-up (removed from the repo 27 Dec 2026; in git history).
--
-- Data: adds four int columns to ExamSubjectResults, each NOT NULL with default 0
-- (0 = Normal, 1 = Absent, 2 = Expelled, 3 = NotQualified, 4 = Withheld), and one
-- __EFMigrationsHistory row. No table row is inserted, updated or deleted; every
-- existing result reads as "Normal" until marks entry or an import says otherwise.
-- Safe to re-run: a second run finds the history row and changes nothing.
--
-- Run before the code that maps the columns goes out: the old code does not read
-- them, so it keeps working after the script. XACT_ABORT rolls the whole script back
-- if any step fails. ExamSubjectResults has about 670,000 rows; adding a column with
-- a default is a metadata change on SQL Server and takes seconds.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223182827_AddMarkStatusToExamSubjectResults'
)
BEGIN
    ALTER TABLE [ExamSubjectResults] ADD [InternalMarkStatus] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223182827_AddMarkStatusToExamSubjectResults'
)
BEGIN
    ALTER TABLE [ExamSubjectResults] ADD [MarkStatus] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223182827_AddMarkStatusToExamSubjectResults'
)
BEGIN
    ALTER TABLE [ExamSubjectResults] ADD [PracticalMarkStatus] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223182827_AddMarkStatusToExamSubjectResults'
)
BEGIN
    ALTER TABLE [ExamSubjectResults] ADD [TheoryMarkStatus] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223182827_AddMarkStatusToExamSubjectResults'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261223182827_AddMarkStatusToExamSubjectResults', N'10.0.9');
END;

COMMIT;
GO

