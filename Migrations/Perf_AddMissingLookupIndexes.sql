/*
    Purpose:  Add five lookup indexes that production did not have on 23 December 2026.
              Without them, finding a student by email reads all 44,641 registrations and
              publishing a result reads all 151,100 result records.

    Data:     Adds indexes only. No row is inserted, updated or deleted, and no existing
              index is changed.

    Safe to re-run: each index is created only when no index of that name exists, and only
    when its columns can be indexed.

    The indexes are not unique on purpose: a unique index would fail if old duplicates
    exist. The Entity Framework model has unique indexes on some of these columns under
    other names; those can follow once duplicates have been checked.

    Run after the backup is verified, in a quiet window.
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET LOCK_TIMEOUT 10000;

DECLARE @indexes TABLE (TableName sysname, IndexName sysname, KeyColumns nvarchar(200), FirstColumn sysname);
INSERT INTO @indexes VALUES
    (N'StudentRegistrations', N'IX_Perf_StudentRegistrations_Email',         N'[Email]',                       N'Email'),
    (N'Users',                N'IX_Perf_Users_NormalizedUserName',           N'[NormalizedUserName]',          N'NormalizedUserName'),
    (N'Users',                N'IX_Perf_Users_NormalizedEmail',              N'[NormalizedEmail]',             N'NormalizedEmail'),
    (N'HallTickets',          N'IX_Perf_HallTickets_ExamRegistrationId',     N'[ExamRegistrationId]',          N'ExamRegistrationId'),
    (N'ResultRecords',        N'IX_Perf_ResultRecords_ExamScheduleId_CollegeId', N'[ExamScheduleId], [CollegeId]', N'ExamScheduleId');

DECLARE @table sysname, @index sysname, @keys nvarchar(200), @first sysname, @sql nvarchar(max);
DECLARE work CURSOR LOCAL FAST_FORWARD FOR SELECT TableName, IndexName, KeyColumns, FirstColumn FROM @indexes;
OPEN work;
FETCH NEXT FROM work INTO @table, @index, @keys, @first;
WHILE @@FETCH_STATUS = 0
BEGIN
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.' + @table) AND name = @index)
        PRINT N'Already there: ' + @index;
    ELSE IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.' + @table) AND name = @first AND max_length <> -1)
        PRINT N'SKIPPED (column missing or nvarchar(max)): ' + @index;
    ELSE
    BEGIN
        SET @sql = N'CREATE INDEX ' + QUOTENAME(@index) + N' ON dbo.' + QUOTENAME(@table) + N' (' + @keys + N');';
        EXEC sys.sp_executesql @sql;
        PRINT N'Created: ' + @index;
    END;
    FETCH NEXT FROM work INTO @table, @index, @keys, @first;
END;
CLOSE work;
DEALLOCATE work;
