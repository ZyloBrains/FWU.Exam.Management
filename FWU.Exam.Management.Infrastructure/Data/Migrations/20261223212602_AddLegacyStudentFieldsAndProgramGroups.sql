-- Phase 1 of the FWUEMIS import: the student-master columns the Phase 3 scripts fill. See the
-- migration class AddLegacyStudentFieldsAndProgramGroups, Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md
-- (Phase 1 point 3 and Phase 3) and Migrations/LegacyImport/.
--
-- Data: adds four nullable columns to StudentRegistrations (HasSubmittedMigration bit NOT NULL
-- default 0, MigrationIssuedDateBs, OldRegistrationNumber, Remarks), nine nullable columns to
-- StudentAdmissions (Cgpa, CompletionYear, LegacyStudentAdmissionId, ProgramGroupId,
-- Specialization, SpecializationNepali, ThesisTitle, VivaDateBs, VivaSubmissionDateBs), the table
-- ProgramGroups (FWUEMIS ProgramGroup) with its index, two indexes on StudentAdmissions, the
-- ProgramGroups foreign key, and one __EFMigrationsHistory row. StudentAdmissions.BatchId already
-- exists; its foreign key to Batches is re-created with NO ACTION, and dropped first only if it
-- exists under its EF name (production's constraints may differ, H18). No existing row changes.
-- Safe to re-run: a second run finds the history row and changes nothing.
--
-- Run before the code that maps the columns goes out and before the Phase 3 import scripts
-- (Migrations/LegacyImport/03_*.sql). The old code does not read the columns, so it keeps
-- working after the script. XACT_ABORT rolls everything back if any step fails.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_StudentAdmissions_Batches_BatchId' AND parent_object_id = OBJECT_ID(N'[StudentAdmissions]'))
        ALTER TABLE [StudentAdmissions] DROP CONSTRAINT [FK_StudentAdmissions_Batches_BatchId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentRegistrations] ADD [HasSubmittedMigration] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentRegistrations] ADD [MigrationIssuedDateBs] nvarchar(20) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentRegistrations] ADD [OldRegistrationNumber] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentRegistrations] ADD [Remarks] nvarchar(255) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentAdmissions] ADD [Cgpa] decimal(4,2) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentAdmissions] ADD [CompletionYear] nvarchar(20) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentAdmissions] ADD [LegacyStudentAdmissionId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentAdmissions] ADD [ProgramGroupId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentAdmissions] ADD [Specialization] nvarchar(510) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentAdmissions] ADD [SpecializationNepali] nvarchar(200) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentAdmissions] ADD [ThesisTitle] nvarchar(510) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentAdmissions] ADD [VivaDateBs] nvarchar(20) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentAdmissions] ADD [VivaSubmissionDateBs] nvarchar(20) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    CREATE TABLE [ProgramGroups] (
        [Id] int NOT NULL IDENTITY,
        [ProgramId] int NOT NULL,
        [Name] nvarchar(100) NOT NULL,
        [NameNepali] nvarchar(100) NULL,
        [IsActive] bit NOT NULL,
        CONSTRAINT [PK_ProgramGroups] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ProgramGroups_Programs_ProgramId] FOREIGN KEY ([ProgramId]) REFERENCES [Programs] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    CREATE INDEX [IX_StudentAdmissions_LegacyStudentAdmissionId] ON [StudentAdmissions] ([LegacyStudentAdmissionId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    CREATE INDEX [IX_StudentAdmissions_ProgramGroupId] ON [StudentAdmissions] ([ProgramGroupId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    CREATE INDEX [IX_ProgramGroups_ProgramId_Name] ON [ProgramGroups] ([ProgramId], [Name]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentAdmissions] ADD CONSTRAINT [FK_StudentAdmissions_Batches_BatchId] FOREIGN KEY ([BatchId]) REFERENCES [Batches] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    ALTER TABLE [StudentAdmissions] ADD CONSTRAINT [FK_StudentAdmissions_ProgramGroups_ProgramGroupId] FOREIGN KEY ([ProgramGroupId]) REFERENCES [ProgramGroups] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223212602_AddLegacyStudentFieldsAndProgramGroups'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261223212602_AddLegacyStudentFieldsAndProgramGroups', N'10.0.9');
END;

COMMIT;
GO

