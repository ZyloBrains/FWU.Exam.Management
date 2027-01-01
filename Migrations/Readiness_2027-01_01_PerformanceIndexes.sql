/*
    Readiness audit (report section 4.3). Run by hand; the application and the deploy
    workflow never run it. On 1 January 2027 it had been run only on the synthetic
    load-test database.

    Purpose:  Add the lookup indexes the hot queries need and production does not have.
              On 1 January 2027 production held 80 of the 256 indexes the Entity Framework
              model defines; Users, UserClaims, StudentGuardians, StudentQualifications and
              HallTickets had a primary key and nothing else. This script adds 17 indexes,
              each one tied to a query that was measured under load (see
              PRODUCTION_READINESS_REPORT.md, section 4). It does not add the rest of the
              model indexes that production lacks: nothing measured needs them.

    Data:     Adds indexes only. No row is inserted, updated or deleted. No existing index
              is changed or dropped. No index is UNIQUE, so existing duplicates cannot make
              it fail and no save that works today starts failing.

    Safe to re-run: an index is skipped when one with the same name exists, when an index
    with the same key columns (under any name) already covers it, when the table or a
    column is missing, or when a column cannot be indexed (nvarchar(max)).

    Locking:  On Azure SQL Database the indexes are built ONLINE, so reads and writes
              continue. On editions without online builds (LocalDB, Express) the build
              holds a schema lock on the table for its duration: seconds at these sizes.
              Each index is its own statement, outside any transaction.

    Size:     About 40 MB in total at the 1 January 2027 row counts.

    Supersedes Migrations/Perf_AddMissingLookupIndexes.sql (never run on production); the
    five indexes of that script are included here under the same names.

    Run after a verified backup or database copy, in a quiet hour. To undo, run
    Readiness_2027-01_01_PerformanceIndexes_Rollback.sql.
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET LOCK_TIMEOUT 10000;

DECLARE @wanted TABLE (
    Seq int IDENTITY(1, 1),
    TableName sysname,
    IndexName sysname,
    KeyColumns nvarchar(400),       -- comma separated, in key order, no brackets
    IncludeColumns nvarchar(400),   -- comma separated or empty
    FilterClause nvarchar(400),     -- empty, or the text after WHERE
    Why nvarchar(400));

INSERT INTO @wanted (TableName, IndexName, KeyColumns, IncludeColumns, FilterClause, Why) VALUES
-- Sign-in. Every sign-in read the whole Users table to find one login name.
(N'Users',                 N'IX_Perf_Users_NormalizedUserName',               N'NormalizedUserName',       N'',         N'', N'sign-in by registration number'),
(N'Users',                 N'EmailIndex',                                     N'NormalizedEmail',          N'',         N'', N'sign-in and password reset by email'),
(N'UserClaims',            N'IX_UserClaims_UserId',                           N'UserId',                   N'',         N'', N'claims loaded at sign-in and on every session re-check'),
-- Student pages. The student is matched to their registration by email on most pages.
(N'StudentRegistrations',  N'IX_Perf_StudentRegistrations_Email',             N'Email',                    N'',         N'', N'student pages: registration by email'),
(N'StudentGuardians',      N'IX_StudentGuardians_StudentRegistrationId',      N'StudentRegistrationId',    N'',         N'', N'student profile: guardians'),
(N'StudentQualifications', N'IX_StudentQualifications_StudentRegistrationId', N'StudentRegistrationId',    N'',         N'', N'student profile: qualifications'),
(N'HallTickets',           N'IX_HallTickets_StudentRegistrationId',           N'StudentRegistrationId',    N'',         N'', N'student admit cards'),
(N'HallTickets',           N'IX_HallTickets_ExamRegistrationId',              N'ExamRegistrationId',       N'',         N'', N'admit card of an exam form'),
(N'HallTickets',           N'IX_HallTickets_ExamScheduleId',                  N'ExamScheduleId',           N'',         N'', N'admit cards of an exam schedule'),
-- College-scoped lists and their row counts (college administrators).
(N'ExamRegistrations',     N'IX_Perf_ExamRegistrations_CollegeId',            N'CollegeId',                N'TenantId', N'', N'exam form list and count of one college'),
(N'StudentAdmissions',     N'IX_Perf_StudentAdmissions_CollegeId',            N'CollegeId',                N'TenantId', N'', N'admission list and count of one college'),
(N'StudentRegistrations',  N'IX_Perf_StudentRegistrations_CollegeId_IsActive', N'CollegeId,IsActive',      N'TenantId', N'', N'student list and count of one college'),
(N'ResultRecords',         N'IX_Perf_ResultRecords_CollegeId',                N'CollegeId',                N'TenantId', N'', N'result list and count of one college'),
(N'ResultRecords',         N'IX_Perf_ResultRecords_ExamScheduleId_CollegeId', N'ExamScheduleId,CollegeId', N'',         N'', N'publish, republish and retotal of one schedule and college'),
-- Audit log page: newest first.
(N'AuditLogs',             N'IX_AuditLogs_Timestamp',                         N'Timestamp',                N'',         N'', N'audit log list ordered by time'),
-- Payment gateway returns look the payment up by invoice number or transaction id.
(N'PaymentRequestLogs',    N'IX_Perf_PaymentRequestLogs_InvoiceNumber',       N'InvoiceNumber',            N'',         N'', N'payment return by invoice number'),
(N'PaymentRequestLogs',    N'IX_Perf_PaymentRequestLogs_TransactionId',       N'TransactionId',            N'',         N'[TransactionId] IS NOT NULL', N'payment return by transaction id');

-- Online builds exist on Azure SQL Database (5), Managed Instance (8) and Enterprise (3).
DECLARE @with nvarchar(60) = CASE WHEN CAST(SERVERPROPERTY('EngineEdition') AS int) IN (3, 5, 8) THEN N' WITH (ONLINE = ON)' ELSE N'' END;

DECLARE @seq int = 1, @last int = (SELECT MAX(Seq) FROM @wanted);
DECLARE @table sysname, @index sysname, @keys nvarchar(400), @inc nvarchar(400), @filter nvarchar(400), @sql nvarchar(max), @objectId int;

WHILE @seq <= @last
BEGIN
    SELECT @table = TableName, @index = IndexName, @keys = KeyColumns, @inc = IncludeColumns, @filter = FilterClause
    FROM @wanted WHERE Seq = @seq;
    SET @objectId = OBJECT_ID(N'dbo.' + QUOTENAME(@table));

    IF @objectId IS NULL
        PRINT N'SKIPPED (table missing): ' + @table + N'.' + @index;
    ELSE IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = @objectId AND name = @index)
        PRINT N'Already there: ' + @table + N'.' + @index;
    ELSE IF EXISTS (
        -- a key or included column that is missing, or is nvarchar(max) / varbinary(max)
        SELECT 1
        FROM (SELECT LTRIM(RTRIM(value)) AS col FROM STRING_SPLIT(@keys + CASE WHEN @inc = N'' THEN N'' ELSE N',' + @inc END, N',')) w
        LEFT JOIN sys.columns c ON c.object_id = @objectId AND c.name = w.col
        WHERE c.column_id IS NULL OR c.max_length = -1)
        PRINT N'SKIPPED (a column is missing or cannot be indexed): ' + @table + N'.' + @index;
    ELSE IF EXISTS (
        -- an index with exactly these key columns, unfiltered, that also carries the included columns
        SELECT 1
        FROM sys.indexes i
        CROSS APPLY (SELECT STRING_AGG(c.name, N',') WITHIN GROUP (ORDER BY ic.key_ordinal) AS KeyList
                     FROM sys.index_columns ic
                     JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                     WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0) k
        WHERE i.object_id = @objectId AND i.type IN (1, 2) AND i.has_filter = 0 AND @filter = N''
          AND k.KeyList = @keys
          AND NOT EXISTS (
              SELECT 1 FROM STRING_SPLIT(@inc, N',') w
              WHERE LTRIM(RTRIM(w.value)) <> N''
                AND NOT EXISTS (SELECT 1 FROM sys.index_columns ic
                                JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                                WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND c.name = LTRIM(RTRIM(w.value)))))
        PRINT N'Covered by an existing index with the same key: ' + @table + N'.' + @index;
    ELSE
    BEGIN
        SET @sql = N'CREATE INDEX ' + QUOTENAME(@index) + N' ON dbo.' + QUOTENAME(@table)
            -- REPLACE keeps the key order; splitting and re-joining the list would not guarantee it.
            + N' ([' + REPLACE(@keys, N',', N'], [') + N'])'
            + CASE WHEN @inc = N'' THEN N'' ELSE N' INCLUDE ([' + REPLACE(@inc, N',', N'], [') + N'])' END
            + CASE WHEN @filter = N'' THEN N'' ELSE N' WHERE ' + @filter END
            + @with + N';';
        BEGIN TRY
            EXEC sys.sp_executesql @sql;
            PRINT N'Created: ' + @table + N'.' + @index;
        END TRY
        BEGIN CATCH
            PRINT N'FAILED: ' + @table + N'.' + @index + N' - ' + ERROR_MESSAGE();
        END CATCH;
    END;

    SET @seq += 1;
END;
