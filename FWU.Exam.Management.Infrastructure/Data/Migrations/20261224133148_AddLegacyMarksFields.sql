-- Phase 5 of the FWUEMIS import: the columns that carry what FWUEMIS recorded on a subject marks
-- row. See the migration class AddLegacyMarksFields, Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md
-- (Phase 5) and the Phase5-subject-marks write-up (removed from the repo 27 Dec 2026; in git history).
--
-- Data: adds seven nullable columns to ExamSubjectResults (LegacyExamSubjectMarksId,
-- GradeLetterInternal, LegacyGradePoint decimal(5,2), LegacyRemark, LegacyThreshold decimal(8,2),
-- InternalMarksDeviated, LedgerRowIndex), one filtered index on LegacyExamSubjectMarksId, and one
-- __EFMigrationsHistory row. No existing row changes. The Phase 5 import scripts
-- (Migrations/LegacyImport/05*.sql) fill the columns afterwards.
-- Safe to re-run: a second run finds the history row and changes nothing.
--
-- Run before the code that maps the columns goes out and before the Phase 5 import scripts.
-- The old code does not read the columns, so it keeps working after the script. XACT_ABORT
-- rolls everything back if any step fails.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224133148_AddLegacyMarksFields'
)
BEGIN
    ALTER TABLE [ExamSubjectResults] ADD [GradeLetterInternal] nvarchar(10) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224133148_AddLegacyMarksFields'
)
BEGIN
    ALTER TABLE [ExamSubjectResults] ADD [InternalMarksDeviated] real NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224133148_AddLegacyMarksFields'
)
BEGIN
    ALTER TABLE [ExamSubjectResults] ADD [LedgerRowIndex] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224133148_AddLegacyMarksFields'
)
BEGIN
    ALTER TABLE [ExamSubjectResults] ADD [LegacyExamSubjectMarksId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224133148_AddLegacyMarksFields'
)
BEGIN
    ALTER TABLE [ExamSubjectResults] ADD [LegacyGradePoint] decimal(5,2) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224133148_AddLegacyMarksFields'
)
BEGIN
    ALTER TABLE [ExamSubjectResults] ADD [LegacyRemark] nvarchar(6) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224133148_AddLegacyMarksFields'
)
BEGIN
    ALTER TABLE [ExamSubjectResults] ADD [LegacyThreshold] decimal(8,2) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224133148_AddLegacyMarksFields'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_ExamSubjectResults_LegacyExamSubjectMarksId] ON [ExamSubjectResults] ([LegacyExamSubjectMarksId]) WHERE [LegacyExamSubjectMarksId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261224133148_AddLegacyMarksFields'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261224133148_AddLegacyMarksFields', N'10.0.9');
END;

COMMIT;
GO

