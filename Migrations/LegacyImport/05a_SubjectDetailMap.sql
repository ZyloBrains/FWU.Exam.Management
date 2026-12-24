-- Phase 5, step 5.1: the subject map, legacy.SubjectDetailMap, one row per FWUEMIS subject
-- (SubjectDetail) naming the application subject offering its marks go to; the offerings and
-- catalog subjects that no existing row matches; and the view legacy.vLegacyMarks the marks
-- scripts (05b, 05c) read.
-- Reads:  legacy.SubjectDetail, legacy.SubjectType, legacy.ExamSubjectAndMarksRegistration,
--         legacy.ExamRegistrationMap, dbo.SubjectOfferings, dbo.SubjectCatalogs, dbo.Semesters,
--         dbo.SubjectTypes, dbo.Programs, dbo.Faculties, dbo.ExamSubjectResults.
-- Writes: legacy.vLegacyMarks (view, created or replaced), legacy.SubjectDetailMap (rows it
--         lacks only), dbo.SubjectCatalogs and dbo.SubjectOfferings (inserts only, where no
--         offering matches a legacy subject), legacy.ImportRun.
-- Never:  updates or deletes a catalog subject, an offering or a result row.
-- Re-run: a legacy subject already in the map is skipped; the view is re-created identically.
-- Run in the application database after Phase 4 (04a fills legacy.ExamRegistrationMap) and the
-- migration AddLegacyMarksFields; production after Phase 0 staged legacy.*.
--
-- How a legacy subject finds its offering. Key: program (ids are preserved), semester number
-- derived from Year and Part as Phase 4 derives it (2 * (Year - 1) + Part; the yearly BBS,
-- program 7, uses the year number), and subject code (trimmed, case-insensitive). The earlier
-- imports left the same offering many times over (21,777 offerings, groups of 6 to 20 identical
-- rows, 19,718 never used by a result), so among the candidates the active offering that the most
-- ExamSubjectResults rows use wins, then the active one with the lowest id, then any. The map
-- holds this default; 05c still prefers the offering a form's own schedule already uses for the
-- code, when there is exactly one.
--
-- Marks text to numbers and statuses (the view): a mark column holds a number ('07', '18.5') or a
-- token. Abs, Ab and Av (one row) are Absent (1); Exp is Expelled (2); NQ, and IsNQ = 1, are
-- Not Qualified (3); WH is Withheld (4); blank is no mark and status Normal (0). IsAbsent = 1 with
-- no numeric theory mark is Absent. The row's MarkStatus is the highest-precedence of its three
-- component statuses (the codes are ordered by precedence). Anything else non-numeric is reported.
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

CREATE OR ALTER VIEW legacy.vLegacyMarks AS
WITH src AS (
    SELECT s.*,
           UPPER(NULLIF(LTRIM(RTRIM(s.ObtainedMarks)), ''))  AS TheoryText,
           UPPER(NULLIF(LTRIM(RTRIM(s.PracticalMarks)), '')) AS PracticalText,
           UPPER(NULLIF(LTRIM(RTRIM(s.InternalMarks)), ''))  AS InternalText
    FROM legacy.ExamSubjectAndMarksRegistration s
), parsed AS (
    SELECT src.*,
           TRY_CONVERT(real, src.TheoryText)    AS TheoryNum,
           TRY_CONVERT(real, src.PracticalText) AS PracticalNum,
           TRY_CONVERT(real, src.InternalText)  AS InternalNum,
           CASE WHEN TRY_CONVERT(real, src.TheoryText) IS NOT NULL THEN 0
                WHEN src.TheoryText IN ('ABS', 'AB', 'AV') THEN 1
                WHEN src.TheoryText = 'EXP' THEN 2
                WHEN src.TheoryText = 'NQ' OR src.IsNQ = 1 THEN 3
                WHEN src.TheoryText = 'WH' THEN 4
                WHEN src.IsAbsent = 1 THEN 1
                ELSE 0 END AS TheoryStatus,
           CASE WHEN TRY_CONVERT(real, src.PracticalText) IS NOT NULL THEN 0
                WHEN src.PracticalText IN ('ABS', 'AB', 'AV') THEN 1
                WHEN src.PracticalText = 'EXP' THEN 2
                WHEN src.PracticalText = 'NQ' THEN 3
                WHEN src.PracticalText = 'WH' THEN 4
                ELSE 0 END AS PracticalStatus,
           CASE WHEN TRY_CONVERT(real, src.InternalText) IS NOT NULL THEN 0
                WHEN src.InternalText IN ('ABS', 'AB', 'AV') THEN 1
                WHEN src.InternalText = 'EXP' THEN 2
                WHEN src.InternalText = 'NQ' THEN 3
                WHEN src.InternalText = 'WH' THEN 4
                ELSE 0 END AS InternalStatus
    FROM src
)
SELECT p.ExamSubjectAndMarksRegistrationID AS LegacyId,
       p.ExamRegistrationID                AS LegacyFormId,
       m.NewId                             AS NewFormId,
       p.SubjectDetailID                   AS SubjectDetailId,
       UPPER(LTRIM(RTRIM(d.SubjectCode)))  AS SubjectCode,
       sm.NewId                            AS DefaultOfferingId,
       p.TheoryNum                          AS TheoryMarks,
       TRY_CONVERT(real, NULLIF(LTRIM(RTRIM(p.ObtainedMarksConfirm)), ''))  AS TheoryConfirm,
       p.PracticalNum                       AS PracticalMarks,
       TRY_CONVERT(real, NULLIF(LTRIM(RTRIM(p.PracticalMarksConfirm)), '')) AS PracticalConfirm,
       p.InternalNum                        AS InternalMarks,
       TRY_CONVERT(real, NULLIF(LTRIM(RTRIM(p.InternalMarksConfirm)), ''))  AS InternalConfirm,
       p.TheoryStatus, p.PracticalStatus, p.InternalStatus,
       CASE WHEN p.TheoryStatus >= p.PracticalStatus AND p.TheoryStatus >= p.InternalStatus THEN p.TheoryStatus
            WHEN p.PracticalStatus >= p.InternalStatus THEN p.PracticalStatus
            ELSE p.InternalStatus END       AS MarkStatus,
       NULLIF(LTRIM(RTRIM(p.GradeLetter)), '')    AS GradeLetter,
       NULLIF(LTRIM(RTRIM(p.ObtainedGrade)), '')  AS GradeLetterTheory,
       NULLIF(LTRIM(RTRIM(p.PracticalGrade)), '') AS GradeLetterPractical,
       NULLIF(LTRIM(RTRIM(p.InternalGrade)), '')  AS GradeLetterInternal,
       TRY_CONVERT(decimal(5,2), NULLIF(LTRIM(RTRIM(p.GradePoint)), '')) AS LegacyGradePoint,
       NULLIF(LTRIM(RTRIM(p.Rem)), '')            AS LegacyRemark,
       p.Threshold                                AS LegacyThreshold,
       TRY_CONVERT(real, NULLIF(LTRIM(RTRIM(p.InternalMarksDeviated)), '')) AS InternalMarksDeviated,
       p.LedgerRowIndex,
       NULLIF(LEFT(LTRIM(RTRIM(p.Remarks)), 255), '') AS Remarks,
       p.IsActive,
       p.IsLooseEntry,
       p.IsExtraElective                          AS IsExtra,
       p.CreatedDate,
       p.TheoryText, p.PracticalText, p.InternalText
FROM parsed p
JOIN legacy.SubjectDetail d ON d.SubjectDetailID = p.SubjectDetailID
LEFT JOIN legacy.ExamRegistrationMap m ON m.LegacyId = p.ExamRegistrationID
LEFT JOIN legacy.SubjectDetailMap sm ON sm.LegacyId = p.SubjectDetailID;
GO

SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();

IF OBJECT_ID('tempdb..#ls') IS NOT NULL DROP TABLE #ls;
IF OBJECT_ID('tempdb..#no') IS NOT NULL DROP TABLE #no;
IF OBJECT_ID('tempdb..#cand') IS NOT NULL DROP TABLE #cand;
IF OBJECT_ID('tempdb..#missing') IS NOT NULL DROP TABLE #missing;

IF OBJECT_ID('legacy.SubjectDetailMap') IS NULL
    CREATE TABLE legacy.SubjectDetailMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, SubjectCatalogId int NULL, MatchedBy nvarchar(50) NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
IF COL_LENGTH('legacy.SubjectDetailMap', 'SubjectCatalogId') IS NULL
    ALTER TABLE legacy.SubjectDetailMap ADD SubjectCatalogId int NULL;

-- Engineering programs belong to the Engineering office (tenant 2); everything else to tenant 1.
DECLARE @engineeringFaculty int = (SELECT TOP 1 FacultyID FROM legacy.Faculty WHERE FacultyCode = 'L091');

-- Legacy subjects with their semester number and the office that owns the program.
SELECT d.SubjectDetailID, d.ProgramID, UPPER(LTRIM(RTRIM(d.SubjectCode))) AS Code,
       CASE WHEN d.ProgramID = 7 THEN CASE d.Year WHEN 'I' THEN 1 WHEN 'II' THEN 2 WHEN 'III' THEN 3 WHEN 'IV' THEN 4 WHEN 'V' THEN 5 END
            ELSE CASE d.Year WHEN 'I' THEN 0 WHEN 'II' THEN 2 WHEN 'III' THEN 4 WHEN 'IV' THEN 6 WHEN 'V' THEN 8 END
               + CASE d.Part WHEN 'I' THEN 1 WHEN 'II' THEN 2 END END AS SemNo,
       d.SubjectName, d.SubjectShortName, d.CreditHour, d.SubjectTypeID,
       d.TheoryFullMark, d.TheoryPassMark, d.PracticalFullMark, d.PracticalPassMark,
       d.InternalFullMark, d.InternalPassMark, d.HasPractical, d.HasInternal, d.DisplayOrder, d.IsActive,
       CASE WHEN lp.FacultyID = @engineeringFaculty THEN 2 ELSE 1 END AS TenantId
INTO #ls
FROM legacy.SubjectDetail d
LEFT JOIN legacy.Program lp ON lp.ProgramID = d.ProgramID;
CREATE INDEX IX_ls ON #ls (ProgramID, SemNo, Code);

-- Application offerings keyed the same way, with how many result rows use each.
SELECT o.Id, o.ProgramId, s.Number AS SemNo, UPPER(LTRIM(RTRIM(c.SubjectCode))) AS Code, o.SubjectCatalogId, o.IsActive,
       ISNULL(u.Uses, 0) AS Uses
INTO #no
FROM dbo.SubjectOfferings o
JOIN dbo.SubjectCatalogs c ON c.Id = o.SubjectCatalogId
JOIN dbo.Semesters s ON s.Id = o.SemesterId
LEFT JOIN (SELECT SubjectOfferingId, COUNT(*) AS Uses FROM dbo.ExamSubjectResults GROUP BY SubjectOfferingId) u ON u.SubjectOfferingId = o.Id;
CREATE INDEX IX_no ON #no (ProgramId, SemNo, Code);

-- Candidates ranked: active and most used first, then lowest id.
SELECT l.SubjectDetailID, n.Id AS OfferingId, n.SubjectCatalogId, n.IsActive, n.Uses,
       ROW_NUMBER() OVER (PARTITION BY l.SubjectDetailID ORDER BY n.IsActive DESC, n.Uses DESC, n.Id) AS rn,
       COUNT(*) OVER (PARTITION BY l.SubjectDetailID) AS Candidates
INTO #cand
FROM #ls l
JOIN #no n ON n.ProgramId = l.ProgramID AND n.SemNo = l.SemNo AND n.Code = l.Code;

INSERT INTO legacy.SubjectDetailMap (LegacyId, NewId, SubjectCatalogId, MatchedBy)
SELECT c.SubjectDetailID, c.OfferingId, c.SubjectCatalogId,
       CASE WHEN c.Candidates = 1 THEN 'program+semester+code'
            WHEN c.Uses > 0 THEN 'program+semester+code; most used'
            WHEN c.IsActive = 1 THEN 'program+semester+code; lowest active id'
            ELSE 'program+semester+code; lowest id' END
FROM #cand c
WHERE c.rn = 1
  AND NOT EXISTS (SELECT 1 FROM legacy.SubjectDetailMap m WHERE m.LegacyId = c.SubjectDetailID);
DECLARE @matched int = @@ROWCOUNT;

-- Legacy subjects with no offering: create the catalog subject (by code) and the offering.
SELECT l.*, ROW_NUMBER() OVER (PARTITION BY l.Code ORDER BY l.IsActive DESC, l.SubjectDetailID) AS CodeRn
INTO #missing
FROM #ls l
WHERE l.SemNo IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM legacy.SubjectDetailMap m WHERE m.LegacyId = l.SubjectDetailID)
  AND NOT EXISTS (SELECT 1 FROM #cand c WHERE c.SubjectDetailID = l.SubjectDetailID);

DECLARE @defaultType int = (SELECT TOP 1 SubjectTypeId FROM dbo.SubjectCatalogs GROUP BY SubjectTypeId ORDER BY COUNT(*) DESC);

INSERT INTO dbo.SubjectCatalogs (SubjectCode, SubjectName, ShortName, CreditHours, SubjectTypeId, IsActive, TenantId, SubjectNameNepali)
SELECT LEFT(m.Code, 60), LEFT(LTRIM(RTRIM(m.SubjectName)), 300), NULLIF(LEFT(LTRIM(RTRIM(m.SubjectShortName)), 100), ''),
       ISNULL(m.CreditHour, 0),
       COALESCE((SELECT TOP 1 t.Id FROM dbo.SubjectTypes t JOIN legacy.SubjectType lt ON lt.SubjectTypeName = t.Name WHERE lt.SubjectTypeID = m.SubjectTypeID ORDER BY t.Id), @defaultType),
       1, m.TenantId, NULL
FROM #missing m
WHERE m.CodeRn = 1
  AND NOT EXISTS (SELECT 1 FROM dbo.SubjectCatalogs c WHERE UPPER(LTRIM(RTRIM(c.SubjectCode))) = m.Code);
DECLARE @catalogs int = @@ROWCOUNT;

INSERT INTO dbo.SubjectOfferings (TenantId, SubjectCatalogId, ProgramId, SemesterId, IsCompulsory, DisplayOrder, HasTheory, HasPractical, HasInternal,
                                  TheoryFullMarks, TheoryPassMarks, PracticalFullMarks, PracticalPassMarks, InternalTheoryFullMarks, InternalTheoryPassMarks, CurriculumVersionId, IsActive)
SELECT m.TenantId, c.Id, m.ProgramID, s.Id, 1, ISNULL(m.DisplayOrder, 0),
       CASE WHEN ISNULL(m.TheoryFullMark, 0) > 0 THEN 1 ELSE 0 END,
       CASE WHEN m.HasPractical = 1 OR ISNULL(m.PracticalFullMark, 0) > 0 THEN 1 ELSE 0 END,
       CASE WHEN m.HasInternal = 1 OR ISNULL(m.InternalFullMark, 0) > 0 THEN 1 ELSE 0 END,
       NULLIF(m.TheoryFullMark, 0), NULLIF(m.TheoryPassMark, 0), NULLIF(m.PracticalFullMark, 0), NULLIF(m.PracticalPassMark, 0),
       NULLIF(m.InternalFullMark, 0), NULLIF(m.InternalPassMark, 0), NULL, 1
FROM #missing m
JOIN dbo.Semesters s ON s.Number = m.SemNo
CROSS APPLY (SELECT TOP 1 c.Id FROM dbo.SubjectCatalogs c WHERE UPPER(LTRIM(RTRIM(c.SubjectCode))) = m.Code ORDER BY c.Id) c
WHERE NOT EXISTS (SELECT 1 FROM dbo.SubjectOfferings o WHERE o.ProgramId = m.ProgramID AND o.SemesterId = s.Id AND o.SubjectCatalogId = c.Id);
DECLARE @offerings int = @@ROWCOUNT;

INSERT INTO legacy.SubjectDetailMap (LegacyId, NewId, SubjectCatalogId, MatchedBy)
SELECT m.SubjectDetailID, o.Id, o.SubjectCatalogId, 'inserted'
FROM #missing m
JOIN dbo.Semesters s ON s.Number = m.SemNo
CROSS APPLY (SELECT TOP 1 c.Id FROM dbo.SubjectCatalogs c WHERE UPPER(LTRIM(RTRIM(c.SubjectCode))) = m.Code ORDER BY c.Id) c
CROSS APPLY (SELECT TOP 1 o.Id, o.SubjectCatalogId FROM dbo.SubjectOfferings o WHERE o.ProgramId = m.ProgramID AND o.SemesterId = s.Id AND o.SubjectCatalogId = c.Id ORDER BY o.Id) o
WHERE NOT EXISTS (SELECT 1 FROM legacy.SubjectDetailMap x WHERE x.LegacyId = m.SubjectDetailID);
DECLARE @inserted int = @@ROWCOUNT;

DECLARE @unmapped int = (SELECT COUNT(*) FROM legacy.SubjectDetail d WHERE NOT EXISTS (SELECT 1 FROM legacy.SubjectDetailMap m WHERE m.LegacyId = d.SubjectDetailID));
DECLARE @mapRows int = (SELECT COUNT(*) FROM legacy.SubjectDetailMap);

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('5', '05a_SubjectDetailMap', @started, SYSUTCDATETIME(), @matched + @inserted,
        CONCAT('Subjects mapped to an existing offering: ', @matched, '; catalog subjects inserted: ', @catalogs,
               '; offerings inserted: ', @offerings, '; subjects mapped to an inserted offering: ', @inserted,
               '; legacy subjects still unmapped: ', @unmapped, '; map rows: ', @mapRows));
COMMIT;

SELECT 'SubjectDetailMap' AS What, @mapRows AS MapRows, @matched AS MatchedThisRun, @catalogs AS CatalogsInserted, @offerings AS OfferingsInserted,
       @inserted AS MappedToInsertedThisRun, @unmapped AS StillUnmapped;
SELECT m.MatchedBy, COUNT(*) AS Rows_ FROM legacy.SubjectDetailMap m GROUP BY m.MatchedBy ORDER BY m.MatchedBy;
SELECT 'Fan-out: offerings per legacy subject' AS What,
       CASE WHEN Candidates = 1 THEN '1' WHEN Candidates <= 5 THEN '2-5' WHEN Candidates <= 20 THEN '6-20' ELSE '>20' END AS Band,
       COUNT(*) AS LegacySubjects
FROM (SELECT DISTINCT SubjectDetailID, Candidates FROM #cand) x
GROUP BY CASE WHEN Candidates = 1 THEN '1' WHEN Candidates <= 5 THEN '2-5' WHEN Candidates <= 20 THEN '6-20' ELSE '>20' END
ORDER BY Band;
SELECT 'Unmapped legacy subjects' AS What, d.SubjectDetailID, d.ProgramID, d.Year, d.Part, LEFT(d.SubjectCode, 20) AS Code
FROM legacy.SubjectDetail d WHERE NOT EXISTS (SELECT 1 FROM legacy.SubjectDetailMap m WHERE m.LegacyId = d.SubjectDetailID);
SELECT 'Marks text that is neither numeric nor a known token' AS What, Col, Txt, COUNT(*) AS Rows_
FROM (SELECT 'theory' AS Col, TheoryText AS Txt FROM legacy.vLegacyMarks WHERE TheoryMarks IS NULL AND TheoryText IS NOT NULL
      UNION ALL SELECT 'practical', PracticalText FROM legacy.vLegacyMarks WHERE PracticalMarks IS NULL AND PracticalText IS NOT NULL
      UNION ALL SELECT 'internal', InternalText FROM legacy.vLegacyMarks WHERE InternalMarks IS NULL AND InternalText IS NOT NULL) t
WHERE Txt NOT IN ('ABS', 'AB', 'EXP', 'NQ', 'WH')
GROUP BY Col, Txt;
SELECT 'Marks rows by subject map' AS What,
       SUM(CASE WHEN v.DefaultOfferingId IS NULL THEN 1 ELSE 0 END) AS NoOffering,
       SUM(CASE WHEN v.NewFormId IS NULL THEN 1 ELSE 0 END) AS FormUnmapped,
       COUNT(*) AS Total
FROM legacy.vLegacyMarks v;

IF OBJECT_ID('tempdb..#ls') IS NOT NULL DROP TABLE #ls;
IF OBJECT_ID('tempdb..#no') IS NOT NULL DROP TABLE #no;
IF OBJECT_ID('tempdb..#cand') IS NOT NULL DROP TABLE #cand;
IF OBJECT_ID('tempdb..#missing') IS NOT NULL DROP TABLE #missing;
