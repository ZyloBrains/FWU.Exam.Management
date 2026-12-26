-- P7 (FWUEMIS parity): Nepali names and the office settings. See the migration class
-- AddNepaliNamesAndTenantSettings and the P7-nepali-names-and-office-settings write-up (removed from the repo 27 Dec 2026; in git history).
--
-- Data: adds five nullable nvarchar(200) columns, Programs.ProgramNameNepali and
-- Programs.DegreeNameNepali, SubjectCatalogs.SubjectNameNepali, Levels.LevelNameNepali and
-- Faculties.NameNepali (the FWUEMIS Nepali names printed on certificates); creates the table
-- TenantSettings (one row of office settings per tenant: FWUEMIS GlobalSetting) with its
-- unique TenantId index; and adds one __EFMigrationsHistory row. No existing row changes: the
-- new columns start NULL and the table starts empty, so every office reads the defaults until
-- it saves settings. Safe to re-run: a second run finds the history row and changes nothing.
--
-- Run before the code that maps the columns and the table goes out, together with
-- Migrations/Prod_AddTenantSettingsPermission.sql, and before Migrations/Prod_SeedNepaliNames.sql,
-- which fills the new columns from FWUEMIS. The old code does not read them, so it keeps working
-- after the script. XACT_ABORT rolls everything back if any step fails.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223210755_AddNepaliNamesAndTenantSettings'
)
BEGIN
    ALTER TABLE [SubjectCatalogs] ADD [SubjectNameNepali] nvarchar(200) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223210755_AddNepaliNamesAndTenantSettings'
)
BEGIN
    ALTER TABLE [Programs] ADD [DegreeNameNepali] nvarchar(200) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223210755_AddNepaliNamesAndTenantSettings'
)
BEGIN
    ALTER TABLE [Programs] ADD [ProgramNameNepali] nvarchar(200) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223210755_AddNepaliNamesAndTenantSettings'
)
BEGIN
    ALTER TABLE [Levels] ADD [LevelNameNepali] nvarchar(200) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223210755_AddNepaliNamesAndTenantSettings'
)
BEGIN
    ALTER TABLE [Faculties] ADD [NameNepali] nvarchar(200) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223210755_AddNepaliNamesAndTenantSettings'
)
BEGIN
    CREATE TABLE [TenantSettings] (
        [Id] int NOT NULL IDENTITY,
        [TenantId] int NOT NULL,
        [PrintNepaliNamesOnCertificates] bit NOT NULL,
        [RequireDoubleEntryBeforePublish] bit NOT NULL,
        [ShowSubjectNamesInLedger] bit NOT NULL,
        [UpdatedByUsername] nvarchar(100) NULL,
        [UpdatedDate] datetime2 NULL,
        CONSTRAINT [PK_TenantSettings] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_TenantSettings_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223210755_AddNepaliNamesAndTenantSettings'
)
BEGIN
    CREATE UNIQUE INDEX [IX_TenantSettings_TenantId] ON [TenantSettings] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223210755_AddNepaliNamesAndTenantSettings'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261223210755_AddNepaliNamesAndTenantSettings', N'10.0.9');
END;

COMMIT;
GO

