-- Phase 5, step 5.2a: the FWUEMIS subject marks on the twin-mapped exam forms, which already
-- carry their marks from the workbook import. Each legacy row is tied to the result row of the
-- same subject code on the mapped form (legacy.MarksMap 'existing'); empty columns on that row
-- are filled from FWUEMIS; where both sides hold a value and disagree, the pair is written to
-- legacy.MarksDifference for the office, and the application's value stays. A legacy row with
-- no result row of its code on the form is inserted (MatchedBy 'inserted') with the same column
-- rules 05c uses for the other forms.
-- Reads:  legacy.vLegacyMarks and legacy.SubjectDetailMap (both from 05a), legacy.ExamRegistrationMap
--         (04a), dbo.ExamRegistrations, dbo.ExamSchedules, dbo.SemesterInstances,
--         dbo.SubjectOfferings, dbo.SubjectCatalogs, dbo.GradingSchemePrograms.
-- Writes: dbo.ExamSubjectResults (fills empty columns on matched rows; inserts the unmatched),
--         legacy.MarksMap, legacy.MarksDifference (created when missing), legacy.ImportRun.
-- Never:  replaces a value already on a result row; changes a mark status on an existing row
--         (a status that differs is reported); maps a legacy row when more than one result row
--         of its code sits on the form (reported); deletes anything. A confirmed form
--         (IsResultConfirmed = 1) gets empty columns filled only, like any other, and is counted.
-- Re-run: a legacy row already in legacy.MarksMap is skipped; a difference already recorded
--         for the same legacy row and column is not written again; the second run changes nothing.
-- Run in the application database after 05a_SubjectDetailMap.sql and the migration
-- AddLegacyMarksFields; production after Phase 0 staged legacy.*.
SET QUOTED_IDENTIFIER ON; -- the filtered indexes on ExamSubjectResults require it
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
IF OBJECT_ID('tempdb..#src') IS NOT NULL DROP TABLE #src;
IF OBJECT_ID('tempdb..#res') IS NOT NULL DROP TABLE #res;
IF OBJECT_ID('tempdb..#match') IS NOT NULL DROP TABLE #match;
IF OBJECT_ID('tempdb..#ins') IS NOT NULL DROP TABLE #ins;
IF OBJECT_ID('tempdb..#new') IS NOT NULL DROP TABLE #new;

IF OBJECT_ID('legacy.ImportRun') IS NULL
    CREATE TABLE legacy.ImportRun (
        RunId int IDENTITY(1,1) PRIMARY KEY,
        Phase nvarchar(20) NOT NULL,
        Script nvarchar(100) NOT NULL,
        StartedAt datetime2 NOT NULL,
        FinishedAt datetime2 NULL,
        RowsAffected int NULL,
        Notes nvarchar(max) NULL);

IF OBJECT_ID('legacy.ExamRegistrationMap') IS NULL
    THROW 50000, N'04a_ExamRegistrationMap.sql has not run: the exam form map is missing.', 1;
IF OBJECT_ID('legacy.vLegacyMarks') IS NULL OR OBJECT_ID('legacy.SubjectDetailMap') IS NULL
    THROW 50000, N'05a_SubjectDetailMap.sql has not run: the marks view or the subject map is missing.', 1;
IF COL_LENGTH('dbo.ExamSubjectResults', 'LegacyExamSubjectMarksId') IS NULL
    THROW 50000, N'The migration AddLegacyMarksFields has not been applied: ExamSubjectResults.LegacyExamSubjectMarksId is missing.', 1;

IF OBJECT_ID('legacy.MarksMap') IS NULL
    CREATE TABLE legacy.MarksMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('legacy.MarksMap') AND name = 'IX_legacy_MarksMap_NewId')
    CREATE INDEX IX_legacy_MarksMap_NewId ON legacy.MarksMap (NewId);

IF OBJECT_ID('legacy.MarksDifference') IS NULL
    CREATE TABLE legacy.MarksDifference (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_legacy_MarksDifference PRIMARY KEY,
        LegacyId int NOT NULL,
        ResultId int NOT NULL,
        ColumnName nvarchar(40) NOT NULL,
        LegacyValue nvarchar(50) NULL,
        AppValue nvarchar(50) NULL,
        RunId int NULL,
        CreatedAt datetime2 NOT NULL CONSTRAINT DF_legacy_MarksDifference_CreatedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_legacy_MarksDifference UNIQUE (LegacyId, ColumnName));

-- The run row first, so the map, difference and result rows carry its id.
INSERT INTO legacy.ImportRun (Phase, Script, StartedAt) VALUES ('5', '05b_MarksOnTwinForms', @started);
DECLARE @runId int = SCOPE_IDENTITY();

-- ---------------------------------------------------------------------------
-- The legacy rows on twin forms that are not mapped yet.
-- ---------------------------------------------------------------------------
SELECT v.LegacyId, v.LegacyFormId, v.NewFormId, UPPER(v.SubjectCode) AS Code, v.DefaultOfferingId,
       v.TheoryMarks, v.TheoryConfirm, v.PracticalMarks, v.PracticalConfirm, v.InternalMarks, v.InternalConfirm,
       v.TheoryStatus, v.PracticalStatus, v.InternalStatus, v.MarkStatus,
       v.GradeLetter, v.GradeLetterTheory, v.GradeLetterPractical, v.GradeLetterInternal,
       v.LegacyGradePoint, v.LegacyRemark, v.LegacyThreshold, v.InternalMarksDeviated, v.LedgerRowIndex,
       v.Remarks, v.IsActive, v.IsLooseEntry, v.IsExtra, v.CreatedDate,
       e.TenantId, e.ExamScheduleId, e.IsSupplementary, e.IsResultConfirmed,
       s.ExamTypeId, s.ProgramId, si.AcademicYearId
INTO #src
FROM legacy.vLegacyMarks v
JOIN legacy.ExamRegistrationMap m ON m.LegacyId = v.LegacyFormId AND m.MatchedBy = N'twin'
JOIN dbo.ExamRegistrations e ON e.Id = v.NewFormId
JOIN dbo.ExamSchedules s ON s.Id = e.ExamScheduleId
LEFT JOIN dbo.SemesterInstances si ON si.Id = s.SemesterInstanceId
WHERE NOT EXISTS (SELECT 1 FROM legacy.MarksMap mm WHERE mm.LegacyId = v.LegacyId);
CREATE UNIQUE CLUSTERED INDEX IX_src ON #src (LegacyId);
CREATE INDEX IX_src_form ON #src (NewFormId, Code);

-- The active result rows on those forms, by subject code, that no legacy row has claimed yet.
SELECT r.Id AS ResultId, r.ExamRegistrationId AS NewFormId, UPPER(LTRIM(RTRIM(c.SubjectCode))) AS Code,
       r.SubjectOfferingId, r.ObtainedMarksTheory, r.ObtainedMarksTheoryConfirm, r.ObtainedMarksPractical,
       r.ObtainedMarksPracticalConfirm, r.ObtainedMarksTheoryInternal, r.GradeLetter, r.GradeLetterTheory,
       r.GradeLetterPractical, r.GradeLetterInternal, r.LegacyExamSubjectMarksId, r.LegacyGradePoint, r.LegacyRemark,
       r.LegacyThreshold, r.InternalMarksDeviated, r.LedgerRowIndex, r.Remarks,
       r.TheoryMarkStatus, r.PracticalMarkStatus, r.InternalMarkStatus, r.MarkStatus
INTO #res
FROM dbo.ExamSubjectResults r
JOIN dbo.SubjectOfferings o ON o.Id = r.SubjectOfferingId
JOIN dbo.SubjectCatalogs c ON c.Id = o.SubjectCatalogId
WHERE r.IsActive = 1
  AND EXISTS (SELECT 1 FROM #src x WHERE x.NewFormId = r.ExamRegistrationId)
  AND NOT EXISTS (SELECT 1 FROM legacy.MarksMap mm WHERE mm.NewId = r.Id);
CREATE INDEX IX_res_form ON #res (NewFormId, Code) INCLUDE (ResultId);

-- One legacy row to one result row: exactly one result row of the code on the form, and
-- exactly one legacy row of the code on the form.
SELECT x.LegacyId,
       (SELECT COUNT(*) FROM #res r WHERE r.NewFormId = x.NewFormId AND r.Code = x.Code) AS ResultRows,
       (SELECT COUNT(*) FROM #src y WHERE y.NewFormId = x.NewFormId AND y.Code = x.Code) AS LegacyRows,
       (SELECT MIN(r.ResultId) FROM #res r WHERE r.NewFormId = x.NewFormId AND r.Code = x.Code) AS ResultId
INTO #match
FROM #src x;
CREATE UNIQUE CLUSTERED INDEX IX_match ON #match (LegacyId);

DECLARE @ambiguous int = (SELECT COUNT(*) FROM #match WHERE ResultRows > 1 OR (ResultRows = 1 AND LegacyRows > 1));
DECLARE @confirmedTouched int = (SELECT COUNT(*) FROM #match mt JOIN #src x ON x.LegacyId = mt.LegacyId WHERE mt.ResultRows = 1 AND mt.LegacyRows = 1 AND x.IsResultConfirmed = 1);

-- ---------------------------------------------------------------------------
-- Map the matched pairs.
-- ---------------------------------------------------------------------------
INSERT INTO legacy.MarksMap (LegacyId, NewId, MatchedBy, RunId)
SELECT mt.LegacyId, mt.ResultId, N'existing', @runId
FROM #match mt WHERE mt.ResultRows = 1 AND mt.LegacyRows = 1;
DECLARE @existing int = @@ROWCOUNT;

-- Differences: both sides hold a value and they disagree. Statuses: either side not Normal and
-- they differ. Grades compared trimmed, case-insensitive.
INSERT INTO legacy.MarksDifference (LegacyId, ResultId, ColumnName, LegacyValue, AppValue, RunId)
SELECT d.LegacyId, d.ResultId, d.ColumnName, d.LegacyValue, d.AppValue, @runId
FROM (
    SELECT x.LegacyId, r.ResultId, N'TheoryMarks' AS ColumnName, CONVERT(nvarchar(50), x.TheoryMarks) AS LegacyValue, CONVERT(nvarchar(50), r.ObtainedMarksTheory) AS AppValue
    FROM #match mt JOIN #src x ON x.LegacyId = mt.LegacyId JOIN #res r ON r.ResultId = mt.ResultId
    WHERE mt.ResultRows = 1 AND mt.LegacyRows = 1 AND x.TheoryMarks IS NOT NULL AND r.ObtainedMarksTheory IS NOT NULL AND x.TheoryMarks <> r.ObtainedMarksTheory
    UNION ALL
    SELECT x.LegacyId, r.ResultId, N'PracticalMarks', CONVERT(nvarchar(50), x.PracticalMarks), CONVERT(nvarchar(50), r.ObtainedMarksPractical)
    FROM #match mt JOIN #src x ON x.LegacyId = mt.LegacyId JOIN #res r ON r.ResultId = mt.ResultId
    WHERE mt.ResultRows = 1 AND mt.LegacyRows = 1 AND x.PracticalMarks IS NOT NULL AND r.ObtainedMarksPractical IS NOT NULL AND x.PracticalMarks <> r.ObtainedMarksPractical
    UNION ALL
    SELECT x.LegacyId, r.ResultId, N'InternalMarks', CONVERT(nvarchar(50), x.InternalMarks), CONVERT(nvarchar(50), r.ObtainedMarksTheoryInternal)
    FROM #match mt JOIN #src x ON x.LegacyId = mt.LegacyId JOIN #res r ON r.ResultId = mt.ResultId
    WHERE mt.ResultRows = 1 AND mt.LegacyRows = 1 AND x.InternalMarks IS NOT NULL AND r.ObtainedMarksTheoryInternal IS NOT NULL AND x.InternalMarks <> r.ObtainedMarksTheoryInternal
    UNION ALL
    SELECT x.LegacyId, r.ResultId, N'GradeLetter', x.GradeLetter, r.GradeLetter
    FROM #match mt JOIN #src x ON x.LegacyId = mt.LegacyId JOIN #res r ON r.ResultId = mt.ResultId
    WHERE mt.ResultRows = 1 AND mt.LegacyRows = 1 AND x.GradeLetter IS NOT NULL AND NULLIF(LTRIM(RTRIM(r.GradeLetter)), '') IS NOT NULL
      AND UPPER(x.GradeLetter) <> UPPER(LTRIM(RTRIM(r.GradeLetter)))
    UNION ALL
    SELECT x.LegacyId, r.ResultId, N'MarkStatus', CONVERT(nvarchar(50), x.MarkStatus), CONVERT(nvarchar(50), r.MarkStatus)
    FROM #match mt JOIN #src x ON x.LegacyId = mt.LegacyId JOIN #res r ON r.ResultId = mt.ResultId
    WHERE mt.ResultRows = 1 AND mt.LegacyRows = 1 AND (x.MarkStatus <> 0 OR r.MarkStatus <> 0) AND x.MarkStatus <> r.MarkStatus
) d
WHERE NOT EXISTS (SELECT 1 FROM legacy.MarksDifference md WHERE md.LegacyId = d.LegacyId AND md.ColumnName = d.ColumnName);
DECLARE @differences int = @@ROWCOUNT;

-- What the fill will write, counted before the update.
DECLARE @fTheory int, @fTheoryConfirm int, @fPractical int, @fPracticalConfirm int, @fInternal int,
        @fGrade int, @fGradeTheory int, @fGradePractical int, @fGradeInternal int, @fLegacyId int,
        @fGradePoint int, @fRemark int, @fThreshold int, @fDeviated int, @fLedger int, @fRemarks int;
SELECT @fTheory = SUM(CASE WHEN r.ObtainedMarksTheory IS NULL AND x.TheoryMarks IS NOT NULL AND r.TheoryMarkStatus = 0 THEN 1 ELSE 0 END),
       @fTheoryConfirm = SUM(CASE WHEN r.ObtainedMarksTheoryConfirm IS NULL AND x.TheoryConfirm IS NOT NULL THEN 1 ELSE 0 END),
       @fPractical = SUM(CASE WHEN r.ObtainedMarksPractical IS NULL AND x.PracticalMarks IS NOT NULL AND r.PracticalMarkStatus = 0 THEN 1 ELSE 0 END),
       @fPracticalConfirm = SUM(CASE WHEN r.ObtainedMarksPracticalConfirm IS NULL AND x.PracticalConfirm IS NOT NULL THEN 1 ELSE 0 END),
       @fInternal = SUM(CASE WHEN r.ObtainedMarksTheoryInternal IS NULL AND x.InternalMarks IS NOT NULL AND r.InternalMarkStatus = 0 THEN 1 ELSE 0 END),
       @fGrade = SUM(CASE WHEN NULLIF(LTRIM(RTRIM(r.GradeLetter)), '') IS NULL AND x.GradeLetter IS NOT NULL THEN 1 ELSE 0 END),
       @fGradeTheory = SUM(CASE WHEN NULLIF(LTRIM(RTRIM(r.GradeLetterTheory)), '') IS NULL AND x.GradeLetterTheory IS NOT NULL THEN 1 ELSE 0 END),
       @fGradePractical = SUM(CASE WHEN NULLIF(LTRIM(RTRIM(r.GradeLetterPractical)), '') IS NULL AND x.GradeLetterPractical IS NOT NULL THEN 1 ELSE 0 END),
       @fGradeInternal = SUM(CASE WHEN r.GradeLetterInternal IS NULL AND x.GradeLetterInternal IS NOT NULL THEN 1 ELSE 0 END),
       @fLegacyId = SUM(CASE WHEN r.LegacyExamSubjectMarksId IS NULL THEN 1 ELSE 0 END),
       @fGradePoint = SUM(CASE WHEN r.LegacyGradePoint IS NULL AND x.LegacyGradePoint IS NOT NULL THEN 1 ELSE 0 END),
       @fRemark = SUM(CASE WHEN r.LegacyRemark IS NULL AND x.LegacyRemark IS NOT NULL THEN 1 ELSE 0 END),
       @fThreshold = SUM(CASE WHEN r.LegacyThreshold IS NULL AND x.LegacyThreshold IS NOT NULL THEN 1 ELSE 0 END),
       @fDeviated = SUM(CASE WHEN r.InternalMarksDeviated IS NULL AND x.InternalMarksDeviated IS NOT NULL THEN 1 ELSE 0 END),
       @fLedger = SUM(CASE WHEN r.LedgerRowIndex IS NULL AND x.LedgerRowIndex IS NOT NULL THEN 1 ELSE 0 END),
       @fRemarks = SUM(CASE WHEN NULLIF(LTRIM(RTRIM(r.Remarks)), '') IS NULL AND x.Remarks IS NOT NULL THEN 1 ELSE 0 END)
FROM #match mt JOIN #src x ON x.LegacyId = mt.LegacyId JOIN #res r ON r.ResultId = mt.ResultId
WHERE mt.ResultRows = 1 AND mt.LegacyRows = 1;

-- Fill the empty columns. A mark is filled only where its component status is Normal, so a
-- row recorded as absent is not given a number.
UPDATE r SET
    r.ObtainedMarksTheory = CASE WHEN r.ObtainedMarksTheory IS NULL AND r.TheoryMarkStatus = 0 THEN x.TheoryMarks ELSE r.ObtainedMarksTheory END,
    r.ObtainedMarksTheoryConfirm = COALESCE(r.ObtainedMarksTheoryConfirm, x.TheoryConfirm),
    r.ObtainedMarksPractical = CASE WHEN r.ObtainedMarksPractical IS NULL AND r.PracticalMarkStatus = 0 THEN x.PracticalMarks ELSE r.ObtainedMarksPractical END,
    r.ObtainedMarksPracticalConfirm = COALESCE(r.ObtainedMarksPracticalConfirm, x.PracticalConfirm),
    r.ObtainedMarksTheoryInternal = CASE WHEN r.ObtainedMarksTheoryInternal IS NULL AND r.InternalMarkStatus = 0 THEN x.InternalMarks ELSE r.ObtainedMarksTheoryInternal END,
    r.GradeLetter = COALESCE(NULLIF(LTRIM(RTRIM(r.GradeLetter)), ''), x.GradeLetter),
    r.GradeLetterTheory = COALESCE(NULLIF(LTRIM(RTRIM(r.GradeLetterTheory)), ''), x.GradeLetterTheory),
    r.GradeLetterPractical = COALESCE(NULLIF(LTRIM(RTRIM(r.GradeLetterPractical)), ''), x.GradeLetterPractical),
    r.GradeLetterInternal = COALESCE(r.GradeLetterInternal, x.GradeLetterInternal),
    r.LegacyExamSubjectMarksId = COALESCE(r.LegacyExamSubjectMarksId, x.LegacyId),
    r.LegacyGradePoint = COALESCE(r.LegacyGradePoint, x.LegacyGradePoint),
    r.LegacyRemark = COALESCE(r.LegacyRemark, x.LegacyRemark),
    r.LegacyThreshold = COALESCE(r.LegacyThreshold, x.LegacyThreshold),
    r.InternalMarksDeviated = COALESCE(r.InternalMarksDeviated, x.InternalMarksDeviated),
    r.LedgerRowIndex = COALESCE(r.LedgerRowIndex, x.LedgerRowIndex),
    r.Remarks = COALESCE(NULLIF(LTRIM(RTRIM(r.Remarks)), ''), x.Remarks),
    r.UpdatedBy = COALESCE(r.UpdatedBy, N'FWUEMIS import'),
    r.UpdatedDate = CASE WHEN r.UpdatedDate IS NULL THEN SYSUTCDATETIME() ELSE r.UpdatedDate END
FROM dbo.ExamSubjectResults r
JOIN #match mt ON mt.ResultId = r.Id AND mt.ResultRows = 1 AND mt.LegacyRows = 1
JOIN #src x ON x.LegacyId = mt.LegacyId
WHERE (r.ObtainedMarksTheory IS NULL AND x.TheoryMarks IS NOT NULL AND r.TheoryMarkStatus = 0)
   OR (r.ObtainedMarksTheoryConfirm IS NULL AND x.TheoryConfirm IS NOT NULL)
   OR (r.ObtainedMarksPractical IS NULL AND x.PracticalMarks IS NOT NULL AND r.PracticalMarkStatus = 0)
   OR (r.ObtainedMarksPracticalConfirm IS NULL AND x.PracticalConfirm IS NOT NULL)
   OR (r.ObtainedMarksTheoryInternal IS NULL AND x.InternalMarks IS NOT NULL AND r.InternalMarkStatus = 0)
   OR (NULLIF(LTRIM(RTRIM(r.GradeLetter)), '') IS NULL AND x.GradeLetter IS NOT NULL)
   OR (NULLIF(LTRIM(RTRIM(r.GradeLetterTheory)), '') IS NULL AND x.GradeLetterTheory IS NOT NULL)
   OR (NULLIF(LTRIM(RTRIM(r.GradeLetterPractical)), '') IS NULL AND x.GradeLetterPractical IS NOT NULL)
   OR (r.GradeLetterInternal IS NULL AND x.GradeLetterInternal IS NOT NULL)
   OR r.LegacyExamSubjectMarksId IS NULL
   OR (r.LegacyGradePoint IS NULL AND x.LegacyGradePoint IS NOT NULL)
   OR (r.LegacyRemark IS NULL AND x.LegacyRemark IS NOT NULL)
   OR (r.LegacyThreshold IS NULL AND x.LegacyThreshold IS NOT NULL)
   OR (r.InternalMarksDeviated IS NULL AND x.InternalMarksDeviated IS NOT NULL)
   OR (r.LedgerRowIndex IS NULL AND x.LedgerRowIndex IS NOT NULL)
   OR (NULLIF(LTRIM(RTRIM(r.Remarks)), '') IS NULL AND x.Remarks IS NOT NULL);
DECLARE @rowsFilled int = @@ROWCOUNT;

-- ---------------------------------------------------------------------------
-- Legacy rows with no result row of their code on the form: insert, as 05c does.
-- Offering: the one the schedule's other result rows use for that code when exactly one,
-- else the subject map's default. Grading scheme: the program's scheme for the schedule's
-- academic year, else the program-wide one (how marks entry resolves it).
-- ---------------------------------------------------------------------------
SELECT x.*,
       COALESCE(
           (SELECT MIN(r2.SubjectOfferingId) FROM dbo.ExamSubjectResults r2 JOIN dbo.SubjectOfferings o2 ON o2.Id = r2.SubjectOfferingId JOIN dbo.SubjectCatalogs c2 ON c2.Id = o2.SubjectCatalogId
             WHERE r2.ExamScheduleId = x.ExamScheduleId AND r2.IsActive = 1 AND UPPER(LTRIM(RTRIM(c2.SubjectCode))) = x.Code
             HAVING COUNT(DISTINCT r2.SubjectOfferingId) = 1),
           x.DefaultOfferingId) AS OfferingId,
       COALESCE(
           (SELECT TOP 1 gp.GradingSchemeId FROM dbo.GradingSchemePrograms gp WHERE gp.ProgramId = x.ProgramId AND gp.IsActive = 1 AND gp.AcademicYearId = x.AcademicYearId ORDER BY gp.GradingSchemeId DESC),
           (SELECT TOP 1 gp.GradingSchemeId FROM dbo.GradingSchemePrograms gp WHERE gp.ProgramId = x.ProgramId AND gp.IsActive = 1 AND gp.AcademicYearId IS NULL ORDER BY gp.GradingSchemeId DESC)) AS GradingSchemeId
INTO #new
FROM #src x
JOIN #match mt ON mt.LegacyId = x.LegacyId
WHERE mt.ResultRows = 0 AND mt.LegacyRows = 1;

DECLARE @noOffering int = (SELECT COUNT(*) FROM #new WHERE OfferingId IS NULL);

CREATE TABLE #ins (ResultId int NOT NULL, LegacyId int NOT NULL);

INSERT INTO dbo.ExamSubjectResults
    (TenantId, ExamRegistrationId, ExamTypeId, SubjectOfferingId, ExamScheduleId,
     ObtainedMarksTheory, ObtainedMarksTheoryConfirm, ObtainedMarksPractical, ObtainedMarksPracticalConfirm,
     ObtainedMarksTheoryInternal, ObtainedMarksPracticalInternal, ObtainedMarks,
     GradeLetter, GradeLetterTheory, GradeLetterPractical, GradeLetterInternal, Remarks,
     IsActive, IsLooseEntry, IsTheoryRegistered, IsPracticalRegistered, IsExtra, IsSubmitted, IsSupplementary,
     GradingSchemeId, TheoryMarkStatus, PracticalMarkStatus, InternalMarkStatus, MarkStatus,
     LegacyExamSubjectMarksId, LegacyGradePoint, LegacyRemark, LegacyThreshold, InternalMarksDeviated, LedgerRowIndex,
     CreatedBy, CreatedDate)
OUTPUT inserted.Id, inserted.LegacyExamSubjectMarksId INTO #ins (ResultId, LegacyId)
SELECT n.TenantId, n.NewFormId, n.ExamTypeId, n.OfferingId, n.ExamScheduleId,
       n.TheoryMarks, n.TheoryConfirm, n.PracticalMarks, n.PracticalConfirm,
       n.InternalMarks, NULL,
       CASE WHEN n.TheoryMarks IS NULL AND n.PracticalMarks IS NULL AND n.InternalMarks IS NULL THEN NULL
            ELSE COALESCE(n.TheoryMarks, 0) + COALESCE(n.PracticalMarks, 0) + COALESCE(n.InternalMarks, 0) END,
       n.GradeLetter, n.GradeLetterTheory, n.GradeLetterPractical, n.GradeLetterInternal, n.Remarks,
       n.IsActive, n.IsLooseEntry,
       CASE WHEN o.HasTheory = 1 OR n.TheoryMarks IS NOT NULL OR n.TheoryStatus <> 0 THEN 1 ELSE 0 END,
       CASE WHEN o.HasPractical = 1 OR n.PracticalMarks IS NOT NULL OR n.PracticalStatus <> 0 THEN 1 ELSE 0 END,
       n.IsExtra, 1, n.IsSupplementary,
       n.GradingSchemeId, n.TheoryStatus, n.PracticalStatus, n.InternalStatus, n.MarkStatus,
       n.LegacyId, n.LegacyGradePoint, n.LegacyRemark, n.LegacyThreshold, n.InternalMarksDeviated, n.LedgerRowIndex,
       N'FWUEMIS import', COALESCE(n.CreatedDate, SYSUTCDATETIME())
FROM #new n
JOIN dbo.SubjectOfferings o ON o.Id = n.OfferingId;
DECLARE @inserted int = @@ROWCOUNT;

INSERT INTO legacy.MarksMap (LegacyId, NewId, MatchedBy, RunId)
SELECT i.LegacyId, i.ResultId, N'inserted', @runId FROM #ins i;

UPDATE legacy.ImportRun
SET FinishedAt = SYSUTCDATETIME(), RowsAffected = @existing + @inserted,
    Notes = CONCAT('Legacy rows on twin forms mapped to existing result rows: ', @existing, '; inserted: ', @inserted,
                   '; ambiguous (left unmapped): ', @ambiguous, '; no offering (left unmapped): ', @noOffering,
                   '; result rows with a column filled: ', @rowsFilled, '; differences recorded: ', @differences,
                   '; matched rows on confirmed forms (empty columns filled only): ', @confirmedTouched)
WHERE RunId = @runId;

IF OBJECT_ID('tempdb..#src') IS NOT NULL DROP TABLE #src;
IF OBJECT_ID('tempdb..#res') IS NOT NULL DROP TABLE #res;
IF OBJECT_ID('tempdb..#match') IS NOT NULL DROP TABLE #match;
IF OBJECT_ID('tempdb..#ins') IS NOT NULL DROP TABLE #ins;
IF OBJECT_ID('tempdb..#new') IS NOT NULL DROP TABLE #new;
COMMIT;

SELECT 'Marks on twin forms' AS What, @existing AS MappedExisting, @inserted AS Inserted, @ambiguous AS Ambiguous,
       @noOffering AS NoOffering, @rowsFilled AS ResultRowsFilled, @differences AS DifferencesThisRun,
       @confirmedTouched AS OnConfirmedForms,
       (SELECT COUNT(*) FROM legacy.MarksMap) AS MarksMapRows;
SELECT 'Columns filled this run' AS What, @fTheory AS TheoryMarks, @fTheoryConfirm AS TheoryConfirm, @fPractical AS PracticalMarks,
       @fPracticalConfirm AS PracticalConfirm, @fInternal AS InternalMarks, @fGrade AS GradeLetter, @fGradeTheory AS GradeLetterTheory,
       @fGradePractical AS GradeLetterPractical, @fGradeInternal AS GradeLetterInternal, @fLegacyId AS LegacyMarksId,
       @fGradePoint AS LegacyGradePoint, @fRemark AS LegacyRemark, @fThreshold AS LegacyThreshold, @fDeviated AS InternalMarksDeviated,
       @fLedger AS LedgerRowIndex, @fRemarks AS Remarks;
SELECT 'Differences by column' AS What, ColumnName, COUNT(*) AS Rows_ FROM legacy.MarksDifference GROUP BY ColumnName ORDER BY ColumnName;
