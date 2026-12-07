-- Result Import tables: ExamResultImportBatches and ExamResultImportRows (one row per upload,
-- one row per imported line), with their indexes. Creates two empty tables; changes no existing data.
-- Run before the result-import code is deployed. Safe to run twice: every step is skipped once
-- __EFMigrationsHistory holds this migration.
-- XACT_ABORT rolls the whole script back if any step fails, so a failed run leaves nothing behind.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204052119_AddExamResultImportTracking'
)
BEGIN
    CREATE TABLE [ExamResultImportBatches] (
        [Id] int NOT NULL IDENTITY,
        [TenantId] int NOT NULL,
        [BatchReference] nvarchar(64) NOT NULL,
        [FileName] nvarchar(260) NULL,
        [FileSizeBytes] bigint NULL,
        [AutoResolved] bit NOT NULL,
        [AllowUpdate] bit NOT NULL,
        [ExamScheduleId] int NULL,
        [SubjectOfferingId] int NULL,
        [CollegeId] int NULL,
        [ExamScheduleName] nvarchar(255) NULL,
        [SubjectCode] nvarchar(50) NULL,
        [SubjectName] nvarchar(255) NULL,
        [RowCount] int NOT NULL,
        [CreatedCount] int NOT NULL,
        [UpdatedCount] int NOT NULL,
        [FormsCreatedCount] int NOT NULL,
        [FormsLinkedCount] int NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [ImportedByUserId] nvarchar(128) NOT NULL,
        [ImportedAtUtc] datetime2 NOT NULL,
        [CreatedBy] nvarchar(max) NULL,
        [CreatedDate] datetime2 NULL,
        [UpdatedBy] nvarchar(max) NULL,
        [UpdatedDate] datetime2 NULL,
        CONSTRAINT [PK_ExamResultImportBatches] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ExamResultImportBatches_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204052119_AddExamResultImportTracking'
)
BEGIN
    CREATE TABLE [ExamResultImportRows] (
        [Id] int NOT NULL IDENTITY,
        [TenantId] int NOT NULL,
        [ExamResultImportBatchId] int NOT NULL,
        [ExamSubjectResultId] int NULL,
        [ExamRegistrationId] int NOT NULL,
        [StudentRegistrationId] int NULL,
        [CreatedExamForm] bit NOT NULL,
        [ExamScheduleId] int NOT NULL,
        [SubjectOfferingId] int NOT NULL,
        [ExamTypeId] int NULL,
        [RegistrationNo] nvarchar(64) NULL,
        [StudentName] nvarchar(255) NULL,
        [ExamRollNo] nvarchar(50) NULL,
        [SubjectCode] nvarchar(50) NULL,
        [SubjectName] nvarchar(255) NULL,
        [TheoryMarks] real NULL,
        [PracticalMarks] real NULL,
        [InternalMarks] real NULL,
        [GradeLetter] nvarchar(5) NULL,
        [GradePoint] decimal(18,2) NULL,
        [Sgpa] decimal(18,2) NULL,
        [ResultStatus] nvarchar(255) NULL,
        [WasUpdate] bit NOT NULL,
        [ExcelRow] int NOT NULL,
        CONSTRAINT [PK_ExamResultImportRows] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ExamResultImportRows_ExamResultImportBatches_ExamResultImportBatchId] FOREIGN KEY ([ExamResultImportBatchId]) REFERENCES [ExamResultImportBatches] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_ExamResultImportRows_ExamSubjectResults_ExamSubjectResultId] FOREIGN KEY ([ExamSubjectResultId]) REFERENCES [ExamSubjectResults] ([Id]) ON DELETE SET NULL,
        CONSTRAINT [FK_ExamResultImportRows_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204052119_AddExamResultImportTracking'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ExamResultImportBatches_BatchReference] ON [ExamResultImportBatches] ([BatchReference]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204052119_AddExamResultImportTracking'
)
BEGIN
    CREATE INDEX [IX_ExamResultImportBatches_ExamScheduleId_SubjectOfferingId] ON [ExamResultImportBatches] ([ExamScheduleId], [SubjectOfferingId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204052119_AddExamResultImportTracking'
)
BEGIN
    CREATE INDEX [IX_ExamResultImportBatches_ImportedAtUtc] ON [ExamResultImportBatches] ([ImportedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204052119_AddExamResultImportTracking'
)
BEGIN
    CREATE INDEX [IX_ExamResultImportBatches_TenantId] ON [ExamResultImportBatches] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204052119_AddExamResultImportTracking'
)
BEGIN
    CREATE INDEX [IX_ExamResultImportRows_ExamRegistrationId] ON [ExamResultImportRows] ([ExamRegistrationId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204052119_AddExamResultImportTracking'
)
BEGIN
    CREATE INDEX [IX_ExamResultImportRows_ExamResultImportBatchId] ON [ExamResultImportRows] ([ExamResultImportBatchId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204052119_AddExamResultImportTracking'
)
BEGIN
    CREATE INDEX [IX_ExamResultImportRows_ExamScheduleId_SubjectOfferingId] ON [ExamResultImportRows] ([ExamScheduleId], [SubjectOfferingId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204052119_AddExamResultImportTracking'
)
BEGIN
    CREATE INDEX [IX_ExamResultImportRows_ExamSubjectResultId] ON [ExamResultImportRows] ([ExamSubjectResultId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204052119_AddExamResultImportTracking'
)
BEGIN
    CREATE INDEX [IX_ExamResultImportRows_StudentRegistrationId] ON [ExamResultImportRows] ([StudentRegistrationId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204052119_AddExamResultImportTracking'
)
BEGIN
    CREATE INDEX [IX_ExamResultImportRows_TenantId] ON [ExamResultImportRows] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204052119_AddExamResultImportTracking'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261204052119_AddExamResultImportTracking', N'10.0.9');
END;

COMMIT;
GO

