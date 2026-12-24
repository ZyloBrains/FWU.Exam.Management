-- Phase 5, step 5.2: the subject marks of the exam forms that did not come from the workbook
-- import, that is the forms mapped by id (placeholders) or inserted by 04f. The workbook forms
-- already carry their marks and are handled by 05b. One transaction per FWUEMIS academic year.
-- Reads:  legacy.vLegacyMarks and legacy.ExamRegistrationMap (04a), legacy.SubjectDetailMap (05a),
--         legacy.ExamRegistration (the year), dbo.ExamRegistrations, dbo.ExamSchedules,
--         dbo.SemesterInstances, dbo.SubjectOfferings, dbo.SubjectCatalogs, dbo.GradingSchemePrograms,
--         dbo.ExamSubjectResults.
-- Writes: dbo.ExamSubjectResults (inserts; on a row that already exists for the form and subject
--         code, fills empty columns only), legacy.MarksMap (one row per legacy marks row handled:
--         'inserted' or 'existing'), legacy.ImportRun (one row per year).
-- Never:  replaces a value already on a result row; inserts on a form whose result is confirmed
--         (counted, not written); deletes anything; touches the workbook forms ('twin' in the map).
-- Re-run: a legacy marks row already in legacy.MarksMap is skipped, so a second run writes nothing;
--         a run interrupted between years resumes with the years not yet committed.
-- Run in the application database after 05a; production after Phase 0 staged legacy.*.
--
-- Offering: the offering the form's own schedule already uses for the subject code, when there is
-- exactly one; otherwise the default from legacy.SubjectDetailMap. Grading scheme: the program's
-- scheme for the schedule's academic year, else the program-wide one (newest id), else none, as
-- marks entry resolves it. Where two legacy rows of one form share a subject code (5 cases) only
-- the first by legacy id is inserted; the other is mapped to the same row ('duplicate code') and counted.
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID('tempdb..#forms') IS NOT NULL DROP TABLE #forms;
IF OBJECT_ID('tempdb..#schedOffering') IS NOT NULL DROP TABLE #schedOffering;
IF OBJECT_ID('tempdb..#scheme') IS NOT NULL DROP TABLE #scheme;
IF OBJECT_ID('tempdb..#summary') IS NOT NULL DROP TABLE #summary;
IF OBJECT_ID('tempdb..#rows') IS NOT NULL DROP TABLE #rows;

IF OBJECT_ID('legacy.MarksMap') IS NULL
    CREATE TABLE legacy.MarksMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('legacy.MarksMap') AND name = 'IX_legacy_MarksMap_NewId')
    CREATE INDEX IX_legacy_MarksMap_NewId ON legacy.MarksMap (NewId);

-- The forms this script serves: mapped other than by twin, with what the insert needs.
SELECT m.LegacyId, m.NewId, e.TenantId, e.ExamScheduleId, s.ExamTypeId, s.ProgramId, si.AcademicYearId,
       e.IsSupplementary, e.IsResultConfirmed, ler.AcademicYearID AS LegacyYear
INTO #forms
FROM legacy.ExamRegistrationMap m
JOIN dbo.ExamRegistrations e ON e.Id = m.NewId
JOIN dbo.ExamSchedules s ON s.Id = e.ExamScheduleId
JOIN dbo.SemesterInstances si ON si.Id = s.SemesterInstanceId
JOIN legacy.ExamRegistration ler ON ler.ExamRegistrationID = m.LegacyId
WHERE m.MatchedBy <> 'twin';
CREATE UNIQUE INDEX IX_forms ON #forms (LegacyId) INCLUDE (NewId, LegacyYear);
CREATE INDEX IX_forms_new ON #forms (NewId);

-- The one offering a schedule already uses for a subject code, where it is one.
SELECT r.ExamScheduleId, UPPER(LTRIM(RTRIM(c.SubjectCode))) AS Code, MIN(r.SubjectOfferingId) AS OfferingId
INTO #schedOffering
FROM dbo.ExamSubjectResults r
JOIN dbo.SubjectOfferings o ON o.Id = r.SubjectOfferingId
JOIN dbo.SubjectCatalogs c ON c.Id = o.SubjectCatalogId
WHERE r.ExamScheduleId IS NOT NULL
GROUP BY r.ExamScheduleId, UPPER(LTRIM(RTRIM(c.SubjectCode)))
HAVING COUNT(DISTINCT r.SubjectOfferingId) = 1;
CREATE UNIQUE INDEX IX_schedOffering ON #schedOffering (ExamScheduleId, Code);

-- Grading scheme per program and academic year (the year's own row wins, then program-wide).
SELECT ProgramId, AcademicYearId, MAX(GradingSchemeId) AS GradingSchemeId
INTO #scheme
FROM dbo.GradingSchemePrograms WHERE IsActive = 1
GROUP BY ProgramId, AcademicYearId;
CREATE INDEX IX_scheme ON #scheme (ProgramId, AcademicYearId);

CREATE TABLE #summary (LegacyYear int, Inserted int, Existing int, ConfirmedSkipped int, NoOffering int, DuplicateCode int, Seconds int);

DECLARE @yr int = (SELECT MIN(LegacyYear) FROM #forms);
WHILE @yr IS NOT NULL
BEGIN
    DECLARE @started datetime2 = SYSUTCDATETIME();
    BEGIN TRANSACTION;

    INSERT INTO legacy.ImportRun (Phase, Script, StartedAt) VALUES ('5', CONCAT('05c year ', @yr), @started);
    DECLARE @runId int = SCOPE_IDENTITY();

    IF OBJECT_ID('tempdb..#rows') IS NOT NULL DROP TABLE #rows;
    SELECT v.LegacyId, v.NewFormId, f.TenantId, f.ExamScheduleId, f.ExamTypeId, f.IsSupplementary, f.IsResultConfirmed,
           v.SubjectCode, COALESCE(so.OfferingId, v.DefaultOfferingId) AS OfferingId,
           v.TheoryMarks, v.TheoryConfirm, v.PracticalMarks, v.PracticalConfirm, v.InternalMarks, v.InternalConfirm,
           v.TheoryStatus, v.PracticalStatus, v.InternalStatus, v.MarkStatus,
           LEFT(v.GradeLetter, 3) AS GradeLetter, LEFT(v.GradeLetterTheory, 5) AS GradeLetterTheory, LEFT(v.GradeLetterPractical, 5) AS GradeLetterPractical,
           LEFT(v.GradeLetterInternal, 10) AS GradeLetterInternal,
           v.LegacyGradePoint, LEFT(v.LegacyRemark, 6) AS LegacyRemark, v.LegacyThreshold, v.InternalMarksDeviated, v.LedgerRowIndex,
           v.Remarks, v.IsActive, v.IsLooseEntry, v.IsExtra, v.CreatedDate,
           sch.GradingSchemeId,
           (SELECT TOP 1 r.Id FROM dbo.ExamSubjectResults r
             JOIN dbo.SubjectOfferings o ON o.Id = r.SubjectOfferingId
             JOIN dbo.SubjectCatalogs c ON c.Id = o.SubjectCatalogId
            WHERE r.ExamRegistrationId = v.NewFormId AND UPPER(LTRIM(RTRIM(c.SubjectCode))) = v.SubjectCode
            ORDER BY r.IsActive DESC, r.Id) AS ExistingId,
           ROW_NUMBER() OVER (PARTITION BY v.NewFormId, v.SubjectCode ORDER BY v.LegacyId) AS CodeRn
    INTO #rows
    FROM legacy.vLegacyMarks v
    JOIN #forms f ON f.LegacyId = v.LegacyFormId
    LEFT JOIN #schedOffering so ON so.ExamScheduleId = f.ExamScheduleId AND so.Code = v.SubjectCode
    OUTER APPLY (SELECT TOP 1 GradingSchemeId FROM #scheme s WHERE s.ProgramId = f.ProgramId AND (s.AcademicYearId = f.AcademicYearId OR s.AcademicYearId IS NULL)
                 ORDER BY CASE WHEN s.AcademicYearId IS NULL THEN 1 ELSE 0 END) sch
    WHERE f.LegacyYear = @yr
      AND NOT EXISTS (SELECT 1 FROM legacy.MarksMap mm WHERE mm.LegacyId = v.LegacyId);
    CREATE INDEX IX_rows_existing ON #rows (ExistingId) WHERE ExistingId IS NOT NULL;

    -- Existing rows: fill empty columns, record the match.
    UPDATE r SET
        r.ObtainedMarksTheory = COALESCE(r.ObtainedMarksTheory, x.TheoryMarks),
        r.ObtainedMarksTheoryConfirm = COALESCE(r.ObtainedMarksTheoryConfirm, x.TheoryConfirm),
        r.ObtainedMarksPractical = COALESCE(r.ObtainedMarksPractical, x.PracticalMarks),
        r.ObtainedMarksPracticalConfirm = COALESCE(r.ObtainedMarksPracticalConfirm, x.PracticalConfirm),
        r.ObtainedMarksTheoryInternal = COALESCE(r.ObtainedMarksTheoryInternal, x.InternalMarks),
        r.GradeLetter = COALESCE(r.GradeLetter, x.GradeLetter),
        r.GradeLetterTheory = COALESCE(r.GradeLetterTheory, x.GradeLetterTheory),
        r.GradeLetterPractical = COALESCE(r.GradeLetterPractical, x.GradeLetterPractical),
        r.GradeLetterInternal = COALESCE(r.GradeLetterInternal, x.GradeLetterInternal),
        r.LegacyExamSubjectMarksId = COALESCE(r.LegacyExamSubjectMarksId, x.LegacyId),
        r.LegacyGradePoint = COALESCE(r.LegacyGradePoint, x.LegacyGradePoint),
        r.LegacyRemark = COALESCE(r.LegacyRemark, x.LegacyRemark),
        r.LegacyThreshold = COALESCE(r.LegacyThreshold, x.LegacyThreshold),
        r.InternalMarksDeviated = COALESCE(r.InternalMarksDeviated, x.InternalMarksDeviated),
        r.LedgerRowIndex = COALESCE(r.LedgerRowIndex, x.LedgerRowIndex),
        r.Remarks = COALESCE(r.Remarks, x.Remarks)
    FROM dbo.ExamSubjectResults r
    JOIN #rows x ON x.ExistingId = r.Id AND x.CodeRn = 1;

    INSERT INTO legacy.MarksMap (LegacyId, NewId, MatchedBy, RunId)
    SELECT x.LegacyId, x.ExistingId, 'existing', @runId FROM #rows x WHERE x.ExistingId IS NOT NULL AND x.CodeRn = 1;
    DECLARE @existing int = @@ROWCOUNT;

    -- New rows, with the legacy id captured for the map.
    MERGE dbo.ExamSubjectResults AS tgt
    USING (SELECT * FROM #rows x WHERE x.ExistingId IS NULL AND x.CodeRn = 1 AND x.OfferingId IS NOT NULL AND x.IsResultConfirmed = 0) AS src
       ON 1 = 0
    WHEN NOT MATCHED THEN
        INSERT (TenantId, ExamRegistrationId, ExamTypeId, SubjectOfferingId, ExamScheduleId,
                ObtainedMarksTheory, ObtainedMarksTheoryConfirm, ObtainedMarksPractical, ObtainedMarksPracticalConfirm, ObtainedMarksTheoryInternal,
                TheoryMarkStatus, PracticalMarkStatus, InternalMarkStatus, MarkStatus,
                GradeLetter, GradeLetterTheory, GradeLetterPractical, GradeLetterInternal,
                ObtainedMarks, Remarks, IsActive, IsLooseEntry, IsTheoryRegistered, IsPracticalRegistered, IsExtra, IsSubmitted, IsSupplementary,
                GradingSchemeId, LegacyExamSubjectMarksId, LegacyGradePoint, LegacyRemark, LegacyThreshold, InternalMarksDeviated, LedgerRowIndex,
                CreatedBy, CreatedDate)
        VALUES (src.TenantId, src.NewFormId, src.ExamTypeId, src.OfferingId, src.ExamScheduleId,
                src.TheoryMarks, src.TheoryConfirm, src.PracticalMarks, src.PracticalConfirm, src.InternalMarks,
                src.TheoryStatus, src.PracticalStatus, src.InternalStatus, src.MarkStatus,
                src.GradeLetter, src.GradeLetterTheory, src.GradeLetterPractical, src.GradeLetterInternal,
                CASE WHEN src.TheoryMarks IS NULL AND src.PracticalMarks IS NULL AND src.InternalMarks IS NULL THEN NULL
                     ELSE ISNULL(src.TheoryMarks, 0) + ISNULL(src.PracticalMarks, 0) + ISNULL(src.InternalMarks, 0) END,
                src.Remarks, src.IsActive, src.IsLooseEntry,
                (SELECT o.HasTheory FROM dbo.SubjectOfferings o WHERE o.Id = src.OfferingId),
                (SELECT o.HasPractical FROM dbo.SubjectOfferings o WHERE o.Id = src.OfferingId),
                src.IsExtra, 1, src.IsSupplementary,
                src.GradingSchemeId, src.LegacyId, src.LegacyGradePoint, src.LegacyRemark, src.LegacyThreshold, src.InternalMarksDeviated, src.LedgerRowIndex,
                'FWUEMIS import', ISNULL(src.CreatedDate, SYSUTCDATETIME()))
    OUTPUT src.LegacyId, inserted.Id, 'inserted', @runId INTO legacy.MarksMap (LegacyId, NewId, MatchedBy, RunId);
    DECLARE @inserted int = @@ROWCOUNT;

    -- A second legacy row of the same form and subject code points at the row its sibling got.
    INSERT INTO legacy.MarksMap (LegacyId, NewId, MatchedBy, RunId)
    SELECT x.LegacyId, mm.NewId, 'duplicate code', @runId
    FROM #rows x
    JOIN #rows first ON first.NewFormId = x.NewFormId AND first.SubjectCode = x.SubjectCode AND first.CodeRn = 1
    JOIN legacy.MarksMap mm ON mm.LegacyId = first.LegacyId
    WHERE x.CodeRn > 1 AND NOT EXISTS (SELECT 1 FROM legacy.MarksMap y WHERE y.LegacyId = x.LegacyId);

    DECLARE @confirmedSkipped int = (SELECT COUNT(*) FROM #rows x WHERE x.ExistingId IS NULL AND x.CodeRn = 1 AND x.OfferingId IS NOT NULL AND x.IsResultConfirmed = 1);
    DECLARE @noOffering int = (SELECT COUNT(*) FROM #rows x WHERE x.ExistingId IS NULL AND x.CodeRn = 1 AND x.OfferingId IS NULL);
    DECLARE @dupCode int = (SELECT COUNT(*) FROM #rows x WHERE x.CodeRn > 1);

    UPDATE legacy.ImportRun SET FinishedAt = SYSUTCDATETIME(), RowsAffected = @inserted + @existing,
        Notes = CONCAT('Year ', @yr, ': result rows inserted: ', @inserted, '; existing rows matched and filled: ', @existing,
                       '; skipped: result confirmed ', @confirmedSkipped, ', no offering ', @noOffering, ', duplicate subject code on the form ', @dupCode)
    WHERE RunId = @runId;

    INSERT INTO #summary VALUES (@yr, @inserted, @existing, @confirmedSkipped, @noOffering, @dupCode, DATEDIFF(second, @started, SYSUTCDATETIME()));
    COMMIT;

    SET @yr = (SELECT MIN(LegacyYear) FROM #forms WHERE LegacyYear > @yr);
END;

SELECT 'Per year' AS What, LegacyYear, Inserted, Existing, ConfirmedSkipped, NoOffering, DuplicateCode, Seconds FROM #summary ORDER BY LegacyYear;
SELECT 'Totals' AS What, SUM(Inserted) AS Inserted, SUM(Existing) AS Existing, SUM(ConfirmedSkipped) AS ConfirmedSkipped, SUM(NoOffering) AS NoOffering, SUM(DuplicateCode) AS DuplicateCode,
       (SELECT COUNT(*) FROM legacy.MarksMap) AS MapRows,
       (SELECT COUNT(*) FROM legacy.vLegacyMarks v JOIN #forms f ON f.LegacyId = v.LegacyFormId WHERE NOT EXISTS (SELECT 1 FROM legacy.MarksMap mm WHERE mm.LegacyId = v.LegacyId)) AS StillUnmappedOnTheseForms
FROM #summary;
SELECT 'Mapped non-twin forms whose active result rows differ from their legacy rows' AS What, COUNT(*) AS Forms
FROM (SELECT f.NewId,
             (SELECT COUNT(*) FROM legacy.vLegacyMarks v WHERE v.LegacyFormId = f.LegacyId AND v.IsActive = 1) AS LegacyRows,
             (SELECT COUNT(*) FROM dbo.ExamSubjectResults r WHERE r.ExamRegistrationId = f.NewId AND r.IsActive = 1) AS NewRows
      FROM #forms f) x
WHERE x.LegacyRows <> x.NewRows;

IF OBJECT_ID('tempdb..#forms') IS NOT NULL DROP TABLE #forms;
IF OBJECT_ID('tempdb..#schedOffering') IS NOT NULL DROP TABLE #schedOffering;
IF OBJECT_ID('tempdb..#scheme') IS NOT NULL DROP TABLE #scheme;
IF OBJECT_ID('tempdb..#summary') IS NOT NULL DROP TABLE #summary;
IF OBJECT_ID('tempdb..#rows') IS NOT NULL DROP TABLE #rows;
