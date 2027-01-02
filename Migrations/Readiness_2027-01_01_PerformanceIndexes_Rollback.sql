/*
    Readiness audit (report section 4.3). Run by hand, and only to undo the script named
    below.

    Purpose:  Undo Readiness_2027-01_01_PerformanceIndexes.sql by dropping the indexes it
              creates.

    Data:     Drops indexes only. No row is changed. Every index in the list is non-unique,
              so dropping it removes no rule; queries that used it go back to reading the
              whole table, as they did before.

    Assumes:  these indexes did not exist before that script ran. That was true of
              production on 1 January 2027 (none of the 17 names existed). If one of them
              was created earlier by other means, remove its line below before running.

    Safe to re-run: an index that is not there is skipped. Unique indexes and primary
    keys are never dropped, even if they carry one of these names.
*/
SET NOCOUNT ON;
SET LOCK_TIMEOUT 10000;

DECLARE @drop TABLE (Seq int IDENTITY(1, 1), TableName sysname, IndexName sysname);
INSERT INTO @drop (TableName, IndexName) VALUES
(N'Users',                 N'IX_Perf_Users_NormalizedUserName'),
(N'Users',                 N'EmailIndex'),
(N'UserClaims',            N'IX_UserClaims_UserId'),
(N'StudentRegistrations',  N'IX_Perf_StudentRegistrations_Email'),
(N'StudentGuardians',      N'IX_StudentGuardians_StudentRegistrationId'),
(N'StudentQualifications', N'IX_StudentQualifications_StudentRegistrationId'),
(N'HallTickets',           N'IX_HallTickets_StudentRegistrationId'),
(N'HallTickets',           N'IX_HallTickets_ExamRegistrationId'),
(N'HallTickets',           N'IX_HallTickets_ExamScheduleId'),
(N'ExamRegistrations',     N'IX_Perf_ExamRegistrations_CollegeId'),
(N'StudentAdmissions',     N'IX_Perf_StudentAdmissions_CollegeId'),
(N'StudentRegistrations',  N'IX_Perf_StudentRegistrations_CollegeId_IsActive'),
(N'ResultRecords',         N'IX_Perf_ResultRecords_CollegeId'),
(N'ResultRecords',         N'IX_Perf_ResultRecords_ExamScheduleId_CollegeId'),
(N'AuditLogs',             N'IX_AuditLogs_Timestamp'),
(N'PaymentRequestLogs',    N'IX_Perf_PaymentRequestLogs_InvoiceNumber'),
(N'PaymentRequestLogs',    N'IX_Perf_PaymentRequestLogs_TransactionId');

DECLARE @seq int = 1, @last int = (SELECT MAX(Seq) FROM @drop), @table sysname, @index sysname, @sql nvarchar(max);
WHILE @seq <= @last
BEGIN
    SELECT @table = TableName, @index = IndexName FROM @drop WHERE Seq = @seq;
    IF EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID(N'dbo.' + QUOTENAME(@table)) AND name = @index
                 AND is_unique = 0 AND is_primary_key = 0 AND is_unique_constraint = 0)
    BEGIN
        SET @sql = N'DROP INDEX ' + QUOTENAME(@index) + N' ON dbo.' + QUOTENAME(@table) + N';';
        EXEC sys.sp_executesql @sql;
        PRINT N'Dropped: ' + @table + N'.' + @index;
    END
    ELSE
        PRINT N'Not there (or unique, left alone): ' + @table + N'.' + @index;
    SET @seq += 1;
END;
