-- P4 (FWUEMIS parity): division bands per grading scheme. See the migration class
-- AddDivisionRules and the P4-division-rules write-up (removed from the repo 27 Dec 2026; in git history).
--
-- Data: creates the table DivisionRules (one CGPA band per row, owned by a grading scheme,
-- deleted with it) with one index, and one __EFMigrationsHistory row. No existing table or
-- row is touched. The table starts empty; Migrations/Prod_SeedDivisionRules.sql fills it
-- with the FWUEMIS bands afterwards. Safe to re-run: a second run finds the history row and
-- changes nothing.
--
-- Run before the code that maps the table goes out, then run Prod_SeedDivisionRules.sql.
-- The old code does not read the table, so it keeps working after the script. XACT_ABORT
-- rolls everything back if any step fails.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223201819_AddDivisionRules'
)
BEGIN
    CREATE TABLE [DivisionRules] (
        [Id] int NOT NULL IDENTITY,
        [GradingSchemeId] int NOT NULL,
        [MinCgpa] decimal(4,2) NOT NULL,
        [MaxCgpa] decimal(4,2) NOT NULL,
        [Name] nvarchar(100) NOT NULL,
        [NameNepali] nvarchar(100) NULL,
        [DisplayOrder] int NOT NULL,
        CONSTRAINT [PK_DivisionRules] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_DivisionRules_GradingSchemes_GradingSchemeId] FOREIGN KEY ([GradingSchemeId]) REFERENCES [GradingSchemes] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223201819_AddDivisionRules'
)
BEGIN
    CREATE INDEX [IX_DivisionRules_GradingSchemeId_DisplayOrder] ON [DivisionRules] ([GradingSchemeId], [DisplayOrder]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223201819_AddDivisionRules'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261223201819_AddDivisionRules', N'10.0.9');
END;

COMMIT;
GO

