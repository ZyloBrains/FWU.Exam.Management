BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201173304_AddAccountLockoutEscalationState'
)
BEGIN
    ALTER TABLE [Users] ADD [FailedLoginWindowStartedAtUtc] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201173304_AddAccountLockoutEscalationState'
)
BEGIN
    ALTER TABLE [Users] ADD [LastLockoutAtUtc] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201173304_AddAccountLockoutEscalationState'
)
BEGIN
    ALTER TABLE [Users] ADD [RecentLockoutCount] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201173304_AddAccountLockoutEscalationState'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261201173304_AddAccountLockoutEscalationState', N'10.0.9');
END;

COMMIT;
GO

