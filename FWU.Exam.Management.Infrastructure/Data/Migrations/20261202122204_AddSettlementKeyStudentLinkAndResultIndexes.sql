-- Filtered indexes need QUOTED_IDENTIFIER ON (sqlcmd turns it off unless run with -I).
-- XACT_ABORT rolls the whole script back if any step fails, including the grade-band check.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202122204_AddSettlementKeyStudentLinkAndResultIndexes'
)
BEGIN
    IF EXISTS (SELECT 1 FROM [GradeDefinitions]
               GROUP BY [GradingSchemeId], [MinPercentage] HAVING COUNT(*) > 1)
    BEGIN
        THROW 51000, N'Two grade bands in the same grading scheme start at the same minimum percentage. Correct them under Exams > Grading Schemes, then apply this migration again.', 1;
    END;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202122204_AddSettlementKeyStudentLinkAndResultIndexes'
)
BEGIN
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_GradeDefinitions_GradingSchemeId' AND object_id = OBJECT_ID(N'[GradeDefinitions]'))
        DROP INDEX [IX_GradeDefinitions_GradingSchemeId] ON [GradeDefinitions];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202122204_AddSettlementKeyStudentLinkAndResultIndexes'
)
BEGIN
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ExamSubjectResults_ExamRegistrationId_ExamScheduleId_IsActive' AND object_id = OBJECT_ID(N'[ExamSubjectResults]'))
        DROP INDEX [IX_ExamSubjectResults_ExamRegistrationId_ExamScheduleId_IsActive] ON [ExamSubjectResults];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202122204_AddSettlementKeyStudentLinkAndResultIndexes'
)
BEGIN
    ALTER TABLE [PaymentRequestLogs] ADD [GatewaySettlementKey] nvarchar(260) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202122204_AddSettlementKeyStudentLinkAndResultIndexes'
)
BEGIN
    ALTER TABLE [ExamRegistrations] ADD [StudentRegistrationId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202122204_AddSettlementKeyStudentLinkAndResultIndexes'
)
BEGIN
    EXEC(N'
        UPDATE er
        SET er.[StudentRegistrationId] = av.[StudentRegistrationId]
        FROM [ExamRegistrations] er
        INNER JOIN [ApplicationVouchers] av ON av.[Id] = er.[ApplicationVoucherId]
        INNER JOIN [StudentRegistrations] sr ON sr.[Id] = av.[StudentRegistrationId]
        WHERE er.[StudentRegistrationId] IS NULL;
    ');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202122204_AddSettlementKeyStudentLinkAndResultIndexes'
)
BEGIN
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ResultRecords_RegistrationNumber' AND object_id = OBJECT_ID(N'[ResultRecords]'))
        CREATE INDEX [IX_ResultRecords_RegistrationNumber] ON [ResultRecords] ([RegistrationNumber]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202122204_AddSettlementKeyStudentLinkAndResultIndexes'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_PaymentRequestLogs_GatewaySettlementKey] ON [PaymentRequestLogs] ([GatewaySettlementKey]) WHERE [GatewaySettlementKey] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202122204_AddSettlementKeyStudentLinkAndResultIndexes'
)
BEGIN
    CREATE UNIQUE INDEX [IX_GradeDefinitions_GradingSchemeId_MinPercentage] ON [GradeDefinitions] ([GradingSchemeId], [MinPercentage]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202122204_AddSettlementKeyStudentLinkAndResultIndexes'
)
BEGIN
    CREATE INDEX [IX_ExamSubjectResults_ExamRegistrationId_ExamScheduleId_IsActive] ON [ExamSubjectResults] ([ExamRegistrationId], [ExamScheduleId], [IsActive]) INCLUDE ([SubjectOfferingId], [TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202122204_AddSettlementKeyStudentLinkAndResultIndexes'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_ExamRegistrations_StudentRegistrationId_IsActive] ON [ExamRegistrations] ([StudentRegistrationId], [IsActive]) WHERE [StudentRegistrationId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202122204_AddSettlementKeyStudentLinkAndResultIndexes'
)
BEGIN
    ALTER TABLE [ExamRegistrations] ADD CONSTRAINT [FK_ExamRegistrations_StudentRegistrations_StudentRegistrationId] FOREIGN KEY ([StudentRegistrationId]) REFERENCES [StudentRegistrations] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261202122204_AddSettlementKeyStudentLinkAndResultIndexes'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261202122204_AddSettlementKeyStudentLinkAndResultIndexes', N'10.0.9');
END;

COMMIT;
GO

