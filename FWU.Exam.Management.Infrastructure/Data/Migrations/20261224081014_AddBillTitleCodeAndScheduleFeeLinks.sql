-- G3 (fee catalogue): links an exam schedule to the bill titles its exam, practical and late
-- fees are charged under, and gives bill titles a stable code the fee lookup uses. See the
-- migration class AddBillTitleCodeAndScheduleFeeLinks and the G1-G3-retotal-portal-fees write-up (removed from the repo 27 Dec 2026; in git history).
--
-- Data: adds three nullable int columns to ExamSchedules (ExamFeeBillTitleId,
-- PracticalFeeBillTitleId, LateFeeBillTitleId) with one index each and a NO ACTION foreign key
-- to BillTitle, adds the nullable column Code nvarchar(50) to BillTitle, and one
-- __EFMigrationsHistory row. No existing row changes: every schedule keeps its fee amounts and
-- the links stay empty until the office picks a bill title on the schedule form.
-- Safe to re-run: a second run finds the history row and changes nothing.
--
-- Run before the code that maps the columns goes out, then Migrations/Prod_SeedBillTitles.sql
-- to load the fee catalogue. The old code does not read the columns, so it keeps working after
-- the script. XACT_ABORT rolls everything back if any step fails.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224081014_AddBillTitleCodeAndScheduleFeeLinks'
)
BEGIN
    ALTER TABLE [ExamSchedules] ADD [ExamFeeBillTitleId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224081014_AddBillTitleCodeAndScheduleFeeLinks'
)
BEGIN
    ALTER TABLE [ExamSchedules] ADD [LateFeeBillTitleId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224081014_AddBillTitleCodeAndScheduleFeeLinks'
)
BEGIN
    ALTER TABLE [ExamSchedules] ADD [PracticalFeeBillTitleId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224081014_AddBillTitleCodeAndScheduleFeeLinks'
)
BEGIN
    ALTER TABLE [BillTitle] ADD [Code] nvarchar(50) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224081014_AddBillTitleCodeAndScheduleFeeLinks'
)
BEGIN
    CREATE INDEX [IX_ExamSchedules_ExamFeeBillTitleId] ON [ExamSchedules] ([ExamFeeBillTitleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224081014_AddBillTitleCodeAndScheduleFeeLinks'
)
BEGIN
    CREATE INDEX [IX_ExamSchedules_LateFeeBillTitleId] ON [ExamSchedules] ([LateFeeBillTitleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224081014_AddBillTitleCodeAndScheduleFeeLinks'
)
BEGIN
    CREATE INDEX [IX_ExamSchedules_PracticalFeeBillTitleId] ON [ExamSchedules] ([PracticalFeeBillTitleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224081014_AddBillTitleCodeAndScheduleFeeLinks'
)
BEGIN
    ALTER TABLE [ExamSchedules] ADD CONSTRAINT [FK_ExamSchedules_BillTitle_ExamFeeBillTitleId] FOREIGN KEY ([ExamFeeBillTitleId]) REFERENCES [BillTitle] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224081014_AddBillTitleCodeAndScheduleFeeLinks'
)
BEGIN
    ALTER TABLE [ExamSchedules] ADD CONSTRAINT [FK_ExamSchedules_BillTitle_LateFeeBillTitleId] FOREIGN KEY ([LateFeeBillTitleId]) REFERENCES [BillTitle] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224081014_AddBillTitleCodeAndScheduleFeeLinks'
)
BEGIN
    ALTER TABLE [ExamSchedules] ADD CONSTRAINT [FK_ExamSchedules_BillTitle_PracticalFeeBillTitleId] FOREIGN KEY ([PracticalFeeBillTitleId]) REFERENCES [BillTitle] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224081014_AddBillTitleCodeAndScheduleFeeLinks'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261224081014_AddBillTitleCodeAndScheduleFeeLinks', N'10.0.9');
END;

COMMIT;
GO

