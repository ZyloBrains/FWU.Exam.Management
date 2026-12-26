-- Phase 6 step 6.4 (FWUEMIS import): the anonymised-marking register. See the migration class
-- AddExamRollCodings and the Phase6-roll-coding write-up (removed from the repo 27 Dec 2026; in git history).
--
-- Data: creates the table ExamRollCodings (one row per coded answer sheet: FWUEMIS
-- ExamRollNoCoding, the code number used in place of the symbol, the mark entered against it and
-- the symbol it was decoded to, linked to the form and the marks row where they exist) with its
-- indexes and one __EFMigrationsHistory row. No existing table or row is touched. The table starts
-- empty; Migrations/LegacyImport/06d_ExamRollCoding.sql fills it from the FWUEMIS staging table.
-- The application has no page for it yet (roadmap Phase 7 item 4). Safe to re-run: a second run
-- finds the history row and changes nothing.
--
-- Run before the code that maps the table goes out. The old code does not read the table, so it
-- keeps working after the script. XACT_ABORT rolls everything back if any step fails.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226091926_AddExamRollCodings'
)
BEGIN
    CREATE TABLE [ExamRollCodings] (
        [Id] int NOT NULL IDENTITY,
        [TenantId] int NOT NULL,
        [AcademicYearId] int NOT NULL,
        [ExamTypeId] int NOT NULL,
        [SubjectOfferingId] int NOT NULL,
        [ExamScheduleId] int NULL,
        [CodeRollNumber] int NOT NULL,
        [DecodedSymbolNumber] nvarchar(20) NULL,
        [ExamRegistrationId] int NULL,
        [ExamSubjectResultId] int NULL,
        [EnteredMark] decimal(6,2) NULL,
        [ObtainedMark] decimal(6,2) NULL,
        [IsVerified] bit NOT NULL,
        [CodedByUsername] nvarchar(100) NULL,
        [CodedDate] datetime2 NOT NULL,
        [MarkEnteredByUsername] nvarchar(100) NULL,
        [MarkEnteredDate] datetime2 NULL,
        [LegacyYear] nvarchar(5) NULL,
        [LegacyPart] nvarchar(5) NULL,
        [LegacyExamRollNoCodingId] int NULL,
        CONSTRAINT [PK_ExamRollCodings] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ExamRollCodings_AcademicYears_AcademicYearId] FOREIGN KEY ([AcademicYearId]) REFERENCES [AcademicYears] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_ExamRollCodings_ExamRegistrations_ExamRegistrationId] FOREIGN KEY ([ExamRegistrationId]) REFERENCES [ExamRegistrations] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_ExamRollCodings_ExamSchedules_ExamScheduleId] FOREIGN KEY ([ExamScheduleId]) REFERENCES [ExamSchedules] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_ExamRollCodings_ExamSubjectResults_ExamSubjectResultId] FOREIGN KEY ([ExamSubjectResultId]) REFERENCES [ExamSubjectResults] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_ExamRollCodings_ExamTypes_ExamTypeId] FOREIGN KEY ([ExamTypeId]) REFERENCES [ExamTypes] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_ExamRollCodings_SubjectOfferings_SubjectOfferingId] FOREIGN KEY ([SubjectOfferingId]) REFERENCES [SubjectOfferings] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_ExamRollCodings_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226091926_AddExamRollCodings'
)
BEGIN
    CREATE INDEX [IX_ExamRollCodings_AcademicYearId] ON [ExamRollCodings] ([AcademicYearId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226091926_AddExamRollCodings'
)
BEGIN
    CREATE INDEX [IX_ExamRollCodings_ExamRegistrationId] ON [ExamRollCodings] ([ExamRegistrationId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226091926_AddExamRollCodings'
)
BEGIN
    CREATE INDEX [IX_ExamRollCodings_ExamScheduleId] ON [ExamRollCodings] ([ExamScheduleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226091926_AddExamRollCodings'
)
BEGIN
    CREATE INDEX [IX_ExamRollCodings_ExamSubjectResultId] ON [ExamRollCodings] ([ExamSubjectResultId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226091926_AddExamRollCodings'
)
BEGIN
    CREATE INDEX [IX_ExamRollCodings_ExamTypeId] ON [ExamRollCodings] ([ExamTypeId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226091926_AddExamRollCodings'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_ExamRollCodings_LegacyExamRollNoCodingId] ON [ExamRollCodings] ([LegacyExamRollNoCodingId]) WHERE [LegacyExamRollNoCodingId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226091926_AddExamRollCodings'
)
BEGIN
    CREATE INDEX [IX_ExamRollCodings_SubjectOfferingId] ON [ExamRollCodings] ([SubjectOfferingId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226091926_AddExamRollCodings'
)
BEGIN
    CREATE INDEX [IX_ExamRollCodings_TenantId_AcademicYearId_ExamTypeId_SubjectOfferingId_CodeRollNumber] ON [ExamRollCodings] ([TenantId], [AcademicYearId], [ExamTypeId], [SubjectOfferingId], [CodeRollNumber]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261226091926_AddExamRollCodings'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261226091926_AddExamRollCodings', N'10.0.9');
END;

COMMIT;
GO
