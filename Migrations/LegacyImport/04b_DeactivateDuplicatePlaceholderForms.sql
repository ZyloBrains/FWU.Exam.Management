-- Phase 4, step 4.2: the placeholder forms made redundant by the exam form map.
-- A legacy form mapped to a workbook form ('twin' in legacy.ExamRegistrationMap) may also have
-- its placeholder here (the form whose Id is the FWUEMIS id, see 04a). The placeholder is a
-- duplicate of the workbook form; one that carries nothing (no subject marks, no hall ticket,
-- no retotal request) is deactivated; one that carries something is kept and listed.
-- Reads:  legacy.ExamRegistrationMap, legacy.ExamRegistration, dbo.ExamRegistrations,
--         dbo.ExamSubjectResults, dbo.HallTickets, dbo.RetotalRequests.
-- Writes: dbo.ExamRegistrations (IsActive = 0 and a Remarks note on the bare duplicates only),
--         legacy.ExamRegistrationDuplicate (one row per placeholder looked at), legacy.ImportRun.
-- Never:  deletes a form, touches a form that carries marks, a hall ticket or a retotal request,
--         or touches a form that is not a placeholder of a twin-mapped legacy form.
-- Re-run: a placeholder already in legacy.ExamRegistrationDuplicate is skipped.
-- Run in the application database after 04a_ExamRegistrationMap.sql.
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
IF OBJECT_ID('tempdb..#dup') IS NOT NULL DROP TABLE #dup;

IF OBJECT_ID('legacy.ImportRun') IS NULL
    CREATE TABLE legacy.ImportRun (
        RunId int IDENTITY(1,1) PRIMARY KEY, Phase nvarchar(20) NOT NULL, Script nvarchar(100) NOT NULL,
        StartedAt datetime2 NOT NULL, FinishedAt datetime2 NULL, RowsAffected int NULL, Notes nvarchar(max) NULL);
IF OBJECT_ID('legacy.ExamRegistrationDuplicate') IS NULL
    CREATE TABLE legacy.ExamRegistrationDuplicate (
        LegacyId int NOT NULL PRIMARY KEY,
        PlaceholderFormId int NOT NULL,
        KeptFormId int NOT NULL,
        Action nvarchar(40) NOT NULL,
        RunId int NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());

DECLARE @runId int = (SELECT ISNULL(MAX(RunId), 0) + 1 FROM legacy.ImportRun);

-- The placeholders of twin-mapped legacy forms not yet looked at, and what each carries.
SELECT m.LegacyId, e.Id AS PlaceholderFormId, m.NewId AS KeptFormId,
       CASE
           WHEN EXISTS (SELECT 1 FROM dbo.ExamSubjectResults r WHERE r.ExamRegistrationId = e.Id) THEN 'kept: has subjects'
           WHEN EXISTS (SELECT 1 FROM dbo.HallTickets h WHERE h.ExamRegistrationId = e.Id) THEN 'kept: has hall ticket'
           WHEN EXISTS (SELECT 1 FROM dbo.RetotalRequests q WHERE q.ExamRegistrationId = e.Id) THEN 'kept: has retotal request'
           WHEN e.IsActive = 0 THEN 'already inactive'
           ELSE 'deactivated'
       END AS Action
INTO #dup
FROM legacy.ExamRegistrationMap m
JOIN dbo.ExamRegistrations e ON e.Id = m.LegacyId AND e.Id <> m.NewId
WHERE m.MatchedBy LIKE 'twin%'
  AND NOT EXISTS (SELECT 1 FROM legacy.ExamRegistrationDuplicate d WHERE d.LegacyId = m.LegacyId);

UPDATE e SET
    e.IsActive = 0,
    e.Remarks = LEFT(CONCAT(NULLIF(e.Remarks, '') + '; ', 'Duplicate of form ', d.KeptFormId, '; FWUEMIS import Phase 4'), 255)
FROM dbo.ExamRegistrations e
JOIN #dup d ON d.PlaceholderFormId = e.Id
WHERE d.Action = 'deactivated';
DECLARE @deactivated int = @@ROWCOUNT;

INSERT INTO legacy.ExamRegistrationDuplicate (LegacyId, PlaceholderFormId, KeptFormId, Action, RunId)
SELECT LegacyId, PlaceholderFormId, KeptFormId, Action, @runId FROM #dup;
DECLARE @recorded int = @@ROWCOUNT;

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('4', '04b_DeactivateDuplicatePlaceholderForms', @started, SYSUTCDATETIME(), @deactivated,
        CONCAT('Placeholder duplicates deactivated: ', @deactivated, '; placeholders recorded this run: ', @recorded,
               '; kept because they carry subjects, a hall ticket or a retotal request: ',
               (SELECT COUNT(*) FROM #dup WHERE Action LIKE 'kept%'),
               '; duplicate table rows: ', (SELECT COUNT(*) FROM legacy.ExamRegistrationDuplicate)));
COMMIT;

SELECT 'ExamRegistrationDuplicate' AS What, (SELECT COUNT(*) FROM legacy.ExamRegistrationDuplicate) AS Rows_, @deactivated AS DeactivatedThisRun, @recorded AS RecordedThisRun;
SELECT d.Action, COUNT(*) AS Rows_ FROM legacy.ExamRegistrationDuplicate d GROUP BY d.Action ORDER BY d.Action;

IF OBJECT_ID('tempdb..#dup') IS NOT NULL DROP TABLE #dup;
