-- Phase 4, step 4.2: the symbol number column on the exam forms the earlier imports filled
-- only through ExamRollNumber.
-- Reads:  dbo.ExamRegistrations.
-- Writes: dbo.ExamRegistrations.SymbolNumber where it is empty and ExamRollNumber is not,
--         legacy.ImportRun.
-- Never:  changes a SymbolNumber that is already set, touches ExamRollNumber, or writes a value
--         the unique filtered index on SymbolNumber would refuse: a symbol already carried by
--         another form (FWUEMIS reused 42,396 symbols across years) or shared by several forms
--         in this run stays in ExamRollNumber only, which the application reads as the fallback.
-- Re-run: a form whose SymbolNumber is filled is skipped; the second run changes nothing.
-- Run in the application database after 04a_ExamRegistrationMap.sql (order only; this script
-- does not read the map).
SET QUOTED_IDENTIFIER ON; -- the filtered indexes on ExamRegistrations require it
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
IF OBJECT_ID('tempdb..#cand') IS NOT NULL DROP TABLE #cand;

IF OBJECT_ID('legacy.ImportRun') IS NULL
    CREATE TABLE legacy.ImportRun (
        RunId int IDENTITY(1,1) PRIMARY KEY,
        Phase nvarchar(20) NOT NULL,
        Script nvarchar(100) NOT NULL,
        StartedAt datetime2 NOT NULL,
        FinishedAt datetime2 NULL,
        RowsAffected int NULL,
        Notes nvarchar(max) NULL);

-- Active forms with the symbol only in ExamRollNumber, and why each can or cannot be filled.
SELECT e.Id, LTRIM(RTRIM(e.ExamRollNumber)) AS Sym,
       CAST(0 AS bit) AS UsedElsewhere, CAST(0 AS bit) AS SharedInRun
INTO #cand
FROM dbo.ExamRegistrations e
WHERE e.IsActive = 1
  AND (e.SymbolNumber IS NULL OR e.SymbolNumber = '')
  AND NULLIF(LTRIM(RTRIM(e.ExamRollNumber)), '') IS NOT NULL;

CREATE INDEX IX_cand_Sym ON #cand (Sym);

UPDATE c SET UsedElsewhere = 1
FROM #cand c
WHERE EXISTS (SELECT 1 FROM dbo.ExamRegistrations x WHERE x.SymbolNumber = c.Sym);

UPDATE c SET SharedInRun = 1
FROM #cand c
WHERE c.UsedElsewhere = 0
  AND EXISTS (SELECT 1 FROM #cand o WHERE o.Sym = c.Sym AND o.Id <> c.Id);

UPDATE e SET e.SymbolNumber = c.Sym
FROM dbo.ExamRegistrations e
JOIN #cand c ON c.Id = e.Id
WHERE c.UsedElsewhere = 0 AND c.SharedInRun = 0;

DECLARE @filled int = @@ROWCOUNT;
DECLARE @leftUsed int = (SELECT COUNT(*) FROM #cand WHERE UsedElsewhere = 1);
DECLARE @leftShared int = (SELECT COUNT(*) FROM #cand WHERE SharedInRun = 1);
DECLARE @neither int = (SELECT COUNT(*) FROM dbo.ExamRegistrations
                        WHERE IsActive = 1 AND NULLIF(LTRIM(RTRIM(SymbolNumber)), '') IS NULL
                          AND NULLIF(LTRIM(RTRIM(ExamRollNumber)), '') IS NULL);

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('4', '04c_FormSymbols', @started, SYSUTCDATETIME(), @filled,
        CONCAT('SymbolNumber filled from ExamRollNumber: ', @filled,
               '; left in ExamRollNumber because another form already carries the symbol: ', @leftUsed,
               '; left because several forms in the run share it: ', @leftShared,
               '; active forms with neither symbol nor roll number: ', @neither));

IF OBJECT_ID('tempdb..#cand') IS NOT NULL DROP TABLE #cand;
COMMIT;

SELECT 'ExamRegistrations symbols' AS What, @filled AS Filled, @leftUsed AS LeftSymbolUsedElsewhere,
       @leftShared AS LeftSharedInRun, @neither AS NeitherSymbolNorRoll,
       (SELECT COUNT(*) FROM dbo.ExamRegistrations WHERE IsActive = 1 AND NULLIF(SymbolNumber, '') IS NULL AND NULLIF(ExamRollNumber, '') IS NOT NULL) AS StillOnlyInRoll;
