-- Registration numbers become unique across the whole system (not only within a tenant).
-- Run before the new code is deployed. The first step stops with error 51001 if a number is
-- already used by two registrations; correct them and run the script again. Safe to run twice.
-- Filtered indexes need QUOTED_IDENTIFIER ON (sqlcmd turns it off unless run with -I).
-- XACT_ABORT rolls the whole script back if any step fails, including the duplicate check.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261203022724_MakeRegistrationNumberUniqueAcrossTenants'
)
BEGIN
    IF EXISTS (SELECT 1 FROM [StudentRegistrations]
               WHERE [RegistrationNumber] IS NOT NULL
               GROUP BY [RegistrationNumber] HAVING COUNT(*) > 1)
    BEGIN
        THROW 51001, N'A registration number is used by more than one student registration. Decide which registration each number belongs to and correct the others, then apply this migration again.', 1;
    END
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261203022724_MakeRegistrationNumberUniqueAcrossTenants'
)
BEGIN
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_StudentRegistrations_TenantId_RegistrationNumber' AND object_id = OBJECT_ID(N'[StudentRegistrations]'))
        DROP INDEX [IX_StudentRegistrations_TenantId_RegistrationNumber] ON [StudentRegistrations];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261203022724_MakeRegistrationNumberUniqueAcrossTenants'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_StudentRegistrations_RegistrationNumber] ON [StudentRegistrations] ([RegistrationNumber]) WHERE [RegistrationNumber] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261203022724_MakeRegistrationNumberUniqueAcrossTenants'
)
BEGIN
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_StudentRegistrations_TenantId' AND object_id = OBJECT_ID(N'[StudentRegistrations]'))
        CREATE INDEX [IX_StudentRegistrations_TenantId] ON [StudentRegistrations] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261203022724_MakeRegistrationNumberUniqueAcrossTenants'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261203022724_MakeRegistrationNumberUniqueAcrossTenants', N'10.0.9');
END;

COMMIT;
GO

