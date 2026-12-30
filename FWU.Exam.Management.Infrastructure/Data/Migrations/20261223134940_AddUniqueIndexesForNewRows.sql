-- H10: unique indexes for rows added after this script runs. See the migration class
-- AddUniqueIndexesForNewRows and the H10-stop-new-duplicates write-up (removed from the repo 27 Dec 2026; in git history).
--
-- Data: creates four indexes and one __EFMigrationsHistory row. No table row is inserted,
-- updated or deleted. Each index is filtered to Id above the highest Id at the moment it is
-- created when the table already holds duplicates under the key, so existing rows are
-- neither blocked nor touched. Safe to re-run: a second run prints "Already there".
--
-- Filtered indexes need QUOTED_IDENTIFIER ON (sqlcmd turns it off unless run with -I).
-- XACT_ABORT rolls the whole script back if any step fails.
-- Run in a quiet window; ExamSubjectResults has about 670,000 rows to scan once.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223134940_AddUniqueIndexesForNewRows'
)
BEGIN

    SET QUOTED_IDENTIFIER ON;
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ExamRegistrations_Student_Schedule_NewRows' AND object_id = OBJECT_ID(N'[ExamRegistrations]'))
    BEGIN
        DECLARE @threshold_ExamRegistrations int = 0;
        IF EXISTS (SELECT 1 FROM [ExamRegistrations] WHERE [IsActive] = 1 AND [StudentRegistrationId] IS NOT NULL GROUP BY [StudentRegistrationId], [ExamScheduleId] HAVING COUNT(*) > 1)
            SELECT @threshold_ExamRegistrations = ISNULL(MAX([Id]), 0) FROM [ExamRegistrations];
        DECLARE @sql_ExamRegistrations nvarchar(max) = N'CREATE UNIQUE INDEX [UX_ExamRegistrations_Student_Schedule_NewRows] ON [ExamRegistrations] ([StudentRegistrationId], [ExamScheduleId]) WHERE [IsActive] = 1 AND [StudentRegistrationId] IS NOT NULL AND [Id] > ' + CAST(@threshold_ExamRegistrations AS nvarchar(20)) + N';';
        EXEC sys.sp_executesql @sql_ExamRegistrations;
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ExamRegistrations_Student_Schedule_NewRows' AND object_id = OBJECT_ID(N'[ExamRegistrations]'))
            THROW 51010, N'The index UX_ExamRegistrations_Student_Schedule_NewRows was not created; the script stops here and rolls back.', 1;
        PRINT N'Created UX_ExamRegistrations_Student_Schedule_NewRows for rows with Id above ' + CAST(@threshold_ExamRegistrations AS nvarchar(20));
    END;
    ELSE
        PRINT N'Already there: UX_ExamRegistrations_Student_Schedule_NewRows';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223134940_AddUniqueIndexesForNewRows'
)
BEGIN

    SET QUOTED_IDENTIFIER ON;
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ExamSubjectResults_Form_Offering_NewRows' AND object_id = OBJECT_ID(N'[ExamSubjectResults]'))
    BEGIN
        DECLARE @threshold_ExamSubjectResults int = 0;
        IF EXISTS (SELECT 1 FROM [ExamSubjectResults] WHERE [IsActive] = 1 GROUP BY [ExamRegistrationId], [SubjectOfferingId] HAVING COUNT(*) > 1)
            SELECT @threshold_ExamSubjectResults = ISNULL(MAX([Id]), 0) FROM [ExamSubjectResults];
        DECLARE @sql_ExamSubjectResults nvarchar(max) = N'CREATE UNIQUE INDEX [UX_ExamSubjectResults_Form_Offering_NewRows] ON [ExamSubjectResults] ([ExamRegistrationId], [SubjectOfferingId]) WHERE [IsActive] = 1 AND [Id] > ' + CAST(@threshold_ExamSubjectResults AS nvarchar(20)) + N';';
        EXEC sys.sp_executesql @sql_ExamSubjectResults;
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ExamSubjectResults_Form_Offering_NewRows' AND object_id = OBJECT_ID(N'[ExamSubjectResults]'))
            THROW 51010, N'The index UX_ExamSubjectResults_Form_Offering_NewRows was not created; the script stops here and rolls back.', 1;
        PRINT N'Created UX_ExamSubjectResults_Form_Offering_NewRows for rows with Id above ' + CAST(@threshold_ExamSubjectResults AS nvarchar(20));
    END;
    ELSE
        PRINT N'Already there: UX_ExamSubjectResults_Form_Offering_NewRows';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223134940_AddUniqueIndexesForNewRows'
)
BEGIN

    SET QUOTED_IDENTIFIER ON;
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_HallTickets_ExamRegistration_NewRows' AND object_id = OBJECT_ID(N'[HallTickets]'))
    BEGIN
        DECLARE @threshold_HallTickets int = 0;
        IF EXISTS (SELECT 1 FROM [HallTickets] WHERE [IsActive] = 1 GROUP BY [ExamRegistrationId] HAVING COUNT(*) > 1)
            SELECT @threshold_HallTickets = ISNULL(MAX([Id]), 0) FROM [HallTickets];
        DECLARE @sql_HallTickets nvarchar(max) = N'CREATE UNIQUE INDEX [UX_HallTickets_ExamRegistration_NewRows] ON [HallTickets] ([ExamRegistrationId]) WHERE [IsActive] = 1 AND [Id] > ' + CAST(@threshold_HallTickets AS nvarchar(20)) + N';';
        EXEC sys.sp_executesql @sql_HallTickets;
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_HallTickets_ExamRegistration_NewRows' AND object_id = OBJECT_ID(N'[HallTickets]'))
            THROW 51010, N'The index UX_HallTickets_ExamRegistration_NewRows was not created; the script stops here and rolls back.', 1;
        PRINT N'Created UX_HallTickets_ExamRegistration_NewRows for rows with Id above ' + CAST(@threshold_HallTickets AS nvarchar(20));
    END;
    ELSE
        PRINT N'Already there: UX_HallTickets_ExamRegistration_NewRows';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223134940_AddUniqueIndexesForNewRows'
)
BEGIN

    SET QUOTED_IDENTIFIER ON;
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_SemesterEnrollments_Admission_Instance_NewRows' AND object_id = OBJECT_ID(N'[SemesterEnrollments]'))
    BEGIN
        DECLARE @threshold_SemesterEnrollments int = 0;
        IF EXISTS (SELECT 1 FROM [SemesterEnrollments] WHERE 1 = 1 GROUP BY [StudentAdmissionId], [SemesterInstanceId] HAVING COUNT(*) > 1)
            SELECT @threshold_SemesterEnrollments = ISNULL(MAX([Id]), 0) FROM [SemesterEnrollments];
        DECLARE @sql_SemesterEnrollments nvarchar(max) = N'CREATE UNIQUE INDEX [UX_SemesterEnrollments_Admission_Instance_NewRows] ON [SemesterEnrollments] ([StudentAdmissionId], [SemesterInstanceId]) WHERE [Id] > ' + CAST(@threshold_SemesterEnrollments AS nvarchar(20)) + N';';
        EXEC sys.sp_executesql @sql_SemesterEnrollments;
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_SemesterEnrollments_Admission_Instance_NewRows' AND object_id = OBJECT_ID(N'[SemesterEnrollments]'))
            THROW 51010, N'The index UX_SemesterEnrollments_Admission_Instance_NewRows was not created; the script stops here and rolls back.', 1;
        PRINT N'Created UX_SemesterEnrollments_Admission_Instance_NewRows for rows with Id above ' + CAST(@threshold_SemesterEnrollments AS nvarchar(20));
    END;
    ELSE
        PRINT N'Already there: UX_SemesterEnrollments_Admission_Instance_NewRows';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223134940_AddUniqueIndexesForNewRows'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261223134940_AddUniqueIndexesForNewRows', N'10.0.9');
END;

COMMIT;
GO

