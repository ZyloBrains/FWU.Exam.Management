-- Phase 6 step 6.3 (FWUEMIS import) and Phase 7 item 3 (parity): the convocation (grace) lists.
-- See the migration class AddConvocations and the Phase6-convocations-corrections write-up (removed from the repo 27 Dec 2026; in git history).
--
-- Data: creates the tables Convocations (one row per ceremony: FWUEMIS GraceList, with its number,
-- date, the transcript window the list was built from and the highest grace number given out) and
-- ConvocationGraduates (one row per graduate: FWUEMIS GraceListDetail, the grace number, the
-- student, admission, program and the transcript the entry was built from, plus the values the list
-- printed), with their indexes, among them the unique index on ConvocationId and GraceNumber, and
-- one __EFMigrationsHistory row. No existing table or row is touched. The tables start empty; the
-- office fills them from the Convocation Lists pages, and Migrations/LegacyImport/06b_Convocations.sql
-- imports the 9 FWUEMIS lists and 7,846 graduates. Safe to re-run: a second run finds the history
-- row and changes nothing.
--
-- Run before the code that maps the tables goes out, together with
-- Migrations/Prod_AddConvocationPermissions.sql. The old code does not read the tables, so it
-- keeps working after the script. XACT_ABORT rolls everything back if any step fails.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226093842_AddConvocations'
)
BEGIN
    CREATE TABLE [Convocations] (
        [Id] int NOT NULL IDENTITY,
        [TenantId] int NOT NULL,
        [Number] int NOT NULL,
        [Name] nvarchar(100) NOT NULL,
        [ConvocationDate] datetime2 NULL,
        [ConvocationDateBs] nvarchar(20) NULL,
        [TranscriptsFrom] datetime2 NULL,
        [TranscriptsTo] datetime2 NULL,
        [Remarks] nvarchar(310) NULL,
        [LastGraceNumber] int NOT NULL,
        [IsActive] bit NOT NULL,
        [CreatedDate] datetime2 NOT NULL,
        [CreatedByUsername] nvarchar(100) NULL,
        [LegacyGraceListId] int NULL,
        CONSTRAINT [PK_Convocations] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Convocations_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226093842_AddConvocations'
)
BEGIN
    CREATE TABLE [ConvocationGraduates] (
        [Id] int NOT NULL IDENTITY,
        [TenantId] int NOT NULL,
        [ConvocationId] int NOT NULL,
        [GraceNumber] int NOT NULL,
        [StudentRegistrationId] int NOT NULL,
        [StudentAdmissionId] int NULL,
        [ProgramId] int NULL,
        [IssuedDocumentId] int NULL,
        [RegistrationNumber] nvarchar(50) NULL,
        [StudentName] nvarchar(200) NOT NULL,
        [StudentNameNepali] nvarchar(200) NULL,
        [PassYear] nvarchar(20) NULL,
        [PassSymbolNumber] nvarchar(20) NULL,
        [Cgpa] decimal(5,2) NULL,
        [Division] nvarchar(100) NULL,
        [DivisionNepali] nvarchar(100) NULL,
        [ThesisSubject] nvarchar(200) NULL,
        [ThesisSubjectNepali] nvarchar(200) NULL,
        [AddedDate] datetime2 NOT NULL,
        [AddedByUsername] nvarchar(100) NULL,
        [Remarks] nvarchar(310) NULL,
        [LegacyGraceListDetailId] int NULL,
        CONSTRAINT [PK_ConvocationGraduates] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ConvocationGraduates_Convocations_ConvocationId] FOREIGN KEY ([ConvocationId]) REFERENCES [Convocations] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_ConvocationGraduates_IssuedDocuments_IssuedDocumentId] FOREIGN KEY ([IssuedDocumentId]) REFERENCES [IssuedDocuments] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_ConvocationGraduates_Programs_ProgramId] FOREIGN KEY ([ProgramId]) REFERENCES [Programs] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_ConvocationGraduates_StudentAdmissions_StudentAdmissionId] FOREIGN KEY ([StudentAdmissionId]) REFERENCES [StudentAdmissions] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_ConvocationGraduates_StudentRegistrations_StudentRegistrationId] FOREIGN KEY ([StudentRegistrationId]) REFERENCES [StudentRegistrations] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_ConvocationGraduates_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226093842_AddConvocations'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ConvocationGraduates_ConvocationId_GraceNumber] ON [ConvocationGraduates] ([ConvocationId], [GraceNumber]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226093842_AddConvocations'
)
BEGIN
    CREATE INDEX [IX_ConvocationGraduates_IssuedDocumentId] ON [ConvocationGraduates] ([IssuedDocumentId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226093842_AddConvocations'
)
BEGIN
    CREATE INDEX [IX_ConvocationGraduates_LegacyGraceListDetailId] ON [ConvocationGraduates] ([LegacyGraceListDetailId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226093842_AddConvocations'
)
BEGIN
    CREATE INDEX [IX_ConvocationGraduates_ProgramId] ON [ConvocationGraduates] ([ProgramId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226093842_AddConvocations'
)
BEGIN
    CREATE INDEX [IX_ConvocationGraduates_StudentAdmissionId] ON [ConvocationGraduates] ([StudentAdmissionId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226093842_AddConvocations'
)
BEGIN
    CREATE INDEX [IX_ConvocationGraduates_StudentRegistrationId] ON [ConvocationGraduates] ([StudentRegistrationId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226093842_AddConvocations'
)
BEGIN
    CREATE INDEX [IX_ConvocationGraduates_TenantId] ON [ConvocationGraduates] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226093842_AddConvocations'
)
BEGIN
    CREATE INDEX [IX_Convocations_LegacyGraceListId] ON [Convocations] ([LegacyGraceListId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226093842_AddConvocations'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Convocations_TenantId_Number] ON [Convocations] ([TenantId], [Number]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226093842_AddConvocations'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261226093842_AddConvocations', N'10.0.9');
END;

COMMIT;
GO

