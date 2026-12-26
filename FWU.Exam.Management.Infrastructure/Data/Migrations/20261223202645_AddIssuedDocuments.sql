-- P5 (FWUEMIS parity): the certificate issue register. See the migration class
-- AddIssuedDocuments and the P5-certificate-register write-up (removed from the repo 27 Dec 2026; in git history).
--
-- Data: creates the table IssuedDocuments (one row per transcript, provisional, migration
-- or original certificate issued: FWUEMIS PrintedDocument) with its indexes, among them the
-- unique index on TenantId, DocumentType and IssueNumber that keeps one issue number per
-- document type within an office, and one __EFMigrationsHistory row. No existing table or
-- row is touched. The table starts empty; the office fills it from the Certificates pages,
-- and Phase 6 of the roadmap imports the 24,264 FWUEMIS entries into it later. Safe to
-- re-run: a second run finds the history row and changes nothing.
--
-- Run before the code that maps the table goes out, together with
-- Migrations/Prod_AddCertificatePermissions.sql. The old code does not read the table, so
-- it keeps working after the script. XACT_ABORT rolls everything back if any step fails.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223202645_AddIssuedDocuments'
)
BEGIN
    CREATE TABLE [IssuedDocuments] (
        [Id] int NOT NULL IDENTITY,
        [TenantId] int NOT NULL,
        [DocumentType] int NOT NULL,
        [IssueNumber] int NOT NULL,
        [DocumentNumber] nvarchar(100) NULL,
        [DocumentNumber2] nvarchar(100) NULL,
        [DocumentNumber3] nvarchar(100) NULL,
        [StudentRegistrationId] int NOT NULL,
        [StudentAdmissionId] int NULL,
        [ProgramId] int NULL,
        [CompletionYear] nvarchar(20) NULL,
        [Cgpa] decimal(4,2) NULL,
        [Division] nvarchar(100) NULL,
        [DivisionNepali] nvarchar(100) NULL,
        [PreparedDate] datetime2 NULL,
        [IssuedDate] datetime2 NOT NULL,
        [IssuedDateBs] nvarchar(20) NULL,
        [IssuedByUsername] nvarchar(100) NULL,
        [IsPrinted] bit NOT NULL,
        [PrintedDate] datetime2 NULL,
        [ReprintCount] int NOT NULL,
        [LastReprintedDate] datetime2 NULL,
        [IsReturned] bit NOT NULL,
        [ReturnedDate] datetime2 NULL,
        [ReturnedByUsername] nvarchar(100) NULL,
        [ReturnRemarks] nvarchar(310) NULL,
        [IsActive] bit NOT NULL,
        [CancelledDate] datetime2 NULL,
        [CancelledByUsername] nvarchar(100) NULL,
        [Remarks] nvarchar(310) NULL,
        [LegacyPrintedDocumentId] int NULL,
        CONSTRAINT [PK_IssuedDocuments] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_IssuedDocuments_Programs_ProgramId] FOREIGN KEY ([ProgramId]) REFERENCES [Programs] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_IssuedDocuments_StudentAdmissions_StudentAdmissionId] FOREIGN KEY ([StudentAdmissionId]) REFERENCES [StudentAdmissions] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_IssuedDocuments_StudentRegistrations_StudentRegistrationId] FOREIGN KEY ([StudentRegistrationId]) REFERENCES [StudentRegistrations] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_IssuedDocuments_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223202645_AddIssuedDocuments'
)
BEGIN
    CREATE INDEX [IX_IssuedDocuments_IssuedDate] ON [IssuedDocuments] ([IssuedDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223202645_AddIssuedDocuments'
)
BEGIN
    CREATE INDEX [IX_IssuedDocuments_LegacyPrintedDocumentId] ON [IssuedDocuments] ([LegacyPrintedDocumentId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223202645_AddIssuedDocuments'
)
BEGIN
    CREATE INDEX [IX_IssuedDocuments_ProgramId] ON [IssuedDocuments] ([ProgramId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223202645_AddIssuedDocuments'
)
BEGIN
    CREATE INDEX [IX_IssuedDocuments_StudentAdmissionId] ON [IssuedDocuments] ([StudentAdmissionId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223202645_AddIssuedDocuments'
)
BEGIN
    CREATE INDEX [IX_IssuedDocuments_StudentRegistrationId_DocumentType] ON [IssuedDocuments] ([StudentRegistrationId], [DocumentType]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223202645_AddIssuedDocuments'
)
BEGIN
    CREATE UNIQUE INDEX [IX_IssuedDocuments_TenantId_DocumentType_IssueNumber] ON [IssuedDocuments] ([TenantId], [DocumentType], [IssueNumber]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223202645_AddIssuedDocuments'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261223202645_AddIssuedDocuments', N'10.0.9');
END;

COMMIT;
GO

