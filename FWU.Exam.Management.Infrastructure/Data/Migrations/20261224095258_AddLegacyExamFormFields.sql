-- Phase 4 of the FWUEMIS import: the columns that carry what FWUEMIS recorded on an exam form.
-- See the migration class AddLegacyExamFormFields, Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md
-- (Phase 4) and the Phase4-exam-forms write-up (removed from the repo 27 Dec 2026; in git history).
--
-- Data: adds eight columns to ExamRegistrations, all nullable except two bits that default to 0:
-- LegacyExamRegistrationId, LegacyExamScheduleId, LegacyYear, LegacyPart, LegacyResultStatus,
-- LegacyDivision, IsBack, IsWithHeld; one filtered index on LegacyExamRegistrationId; one
-- __EFMigrationsHistory row. No existing row changes. The Phase 4 import scripts
-- (Migrations/LegacyImport/04*.sql) fill the columns afterwards.
-- Safe to re-run: a second run finds the history row and changes nothing.
--
-- Run before the code that maps the columns goes out and before the Phase 4 import scripts.
-- The old code does not read the columns, so it keeps working after the script. XACT_ABORT
-- rolls everything back if any step fails.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224095258_AddLegacyExamFormFields'
)
BEGIN
    ALTER TABLE [ExamRegistrations] ADD [IsBack] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224095258_AddLegacyExamFormFields'
)
BEGIN
    ALTER TABLE [ExamRegistrations] ADD [IsWithHeld] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224095258_AddLegacyExamFormFields'
)
BEGIN
    ALTER TABLE [ExamRegistrations] ADD [LegacyDivision] nvarchar(50) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224095258_AddLegacyExamFormFields'
)
BEGIN
    ALTER TABLE [ExamRegistrations] ADD [LegacyExamRegistrationId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224095258_AddLegacyExamFormFields'
)
BEGIN
    ALTER TABLE [ExamRegistrations] ADD [LegacyExamScheduleId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224095258_AddLegacyExamFormFields'
)
BEGIN
    ALTER TABLE [ExamRegistrations] ADD [LegacyPart] nvarchar(10) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224095258_AddLegacyExamFormFields'
)
BEGIN
    ALTER TABLE [ExamRegistrations] ADD [LegacyResultStatus] nvarchar(20) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224095258_AddLegacyExamFormFields'
)
BEGIN
    ALTER TABLE [ExamRegistrations] ADD [LegacyYear] nvarchar(10) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224095258_AddLegacyExamFormFields'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_ExamRegistrations_LegacyExamRegistrationId] ON [ExamRegistrations] ([LegacyExamRegistrationId]) WHERE [LegacyExamRegistrationId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224095258_AddLegacyExamFormFields'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261224095258_AddLegacyExamFormFields', N'10.0.9');
END;

COMMIT;
GO

