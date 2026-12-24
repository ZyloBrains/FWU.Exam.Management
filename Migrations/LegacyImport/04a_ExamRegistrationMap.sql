-- Phase 4, step 4.1: the exam form map, legacy.ExamRegistrationMap, one row per FWUEMIS exam
-- form that has a counterpart here, and the key view the other Phase 4 scripts read.
-- Reads:  legacy.ExamRegistration, legacy.StudentAdmission, legacy.StudentRegistration,
--         legacy.Faculty, legacy.AcademicYearMap, dbo.ExamRegistrations, dbo.ExamSchedules,
--         dbo.SemesterInstances, dbo.Semesters.
-- Writes: legacy.vExamRegistrationKey (view, created or replaced), legacy.ExamRegistrationMap
--         (rows it lacks only), legacy.ImportRun.
-- Never:  touches an application row.
-- Re-run: a legacy form already in the map is skipped; the view is re-created identically.
-- Run in the application database after 00_CreateLegacyMaps.sql and Phase 3.
--
-- How a legacy form finds its counterpart. The earlier imports left two kinds of form here:
--   * placeholders: forms whose Id IS the FWUEMIS ExamRegistrationID (the first FWUEMIS import
--     kept the id), symbol in ExamRollNumber, parked in generic schedules; most carry no marks;
--   * workbook forms: forms the Excel result import created in per-program, per-college
--     schedules, with the marks, under their own ids.
-- A legacy form is mapped to its workbook form when exactly one active form of the same office
-- and program carries the same symbol, academic year, exam type and semester ('twin'); otherwise
-- to the form with its own id when that form carries the same symbol or none ('id'); otherwise
-- it stays unmapped and 04f inserts it. Placeholders are not twin candidates. Program is part of
-- the key because symbols repeat across programs within a year: every candidate in another
-- program (9,621 on the December 2026 copy) named a different student in ResultRecords. Where
-- the workbook form's published result names a student by registration number, that number must
-- be the legacy student's; a conflict is reported, not mapped.
-- Semester from FWUEMIS Year/Part: 2 * (Year - 1) + Part for semester programs; for the yearly
-- BBS (program 7, whose forms are Year I to IV, Part I) the year number itself. Both rules were
-- read off the workbook forms that already carry the same symbol, year and exam type.
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
CREATE OR ALTER VIEW legacy.vExamRegistrationKey AS
SELECT
    er.ExamRegistrationID                                       AS LegacyId,
    CASE WHEN f.FacultyCode = 'L091' THEN 2 ELSE 1 END          AS TenantId,
    sa.StudentRegistrationID                                    AS StudentRegistrationId,
    er.StudentAdmissionID                                       AS LegacyAdmissionId,
    sa.ProgramID                                                AS ProgramId,
    NULLIF(LTRIM(RTRIM(er.ExamRollNo)), '')                     AS Sym,
    ay.NewId                                                    AS NewAcademicYearId,
    er.ExamTypeID                                               AS ExamTypeId,
    CASE
        WHEN sa.ProgramID = 7 THEN
            CASE er.Year WHEN 'I' THEN 1 WHEN 'II' THEN 2 WHEN 'III' THEN 3 WHEN 'IV' THEN 4 WHEN 'V' THEN 5 END
        ELSE
            CASE er.Year WHEN 'I' THEN 0 WHEN 'II' THEN 2 WHEN 'III' THEN 4 WHEN 'IV' THEN 6 WHEN 'V' THEN 8 END
          + CASE er.Part WHEN 'I' THEN 1 WHEN 'II' THEN 2 END
    END                                                         AS SemesterNumber,
    er.ExamScheduleID                                           AS LegacyExamScheduleId,
    er.CollegeID                                                AS CollegeId,
    er.Year                                                     AS Year,
    er.Part                                                     AS Part,
    er.IsActive                                                 AS IsActive
FROM legacy.ExamRegistration er
JOIN legacy.StudentAdmission sa ON sa.StudentAdmissionID = er.StudentAdmissionID
JOIN legacy.StudentRegistration sr ON sr.StudentRegistrationID = sa.StudentRegistrationID
LEFT JOIN legacy.Faculty f ON f.FacultyID = sr.FacultyID
LEFT JOIN legacy.AcademicYearMap ay ON ay.LegacyId = er.AcademicYearID
                                   AND ay.TenantId = CASE WHEN f.FacultyCode = 'L091' THEN 2 ELSE 1 END;
GO
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
IF OBJECT_ID('tempdb..#keys') IS NOT NULL DROP TABLE #keys;
IF OBJECT_ID('tempdb..#forms') IS NOT NULL DROP TABLE #forms;
IF OBJECT_ID('tempdb..#twin') IS NOT NULL DROP TABLE #twin;
IF OBJECT_ID('tempdb..#cand') IS NOT NULL DROP TABLE #cand;
IF OBJECT_ID('tempdb..#published') IS NOT NULL DROP TABLE #published;

IF OBJECT_ID('legacy.ImportRun') IS NULL
    CREATE TABLE legacy.ImportRun (
        RunId int IDENTITY(1,1) PRIMARY KEY, Phase nvarchar(20) NOT NULL, Script nvarchar(100) NOT NULL,
        StartedAt datetime2 NOT NULL, FinishedAt datetime2 NULL, RowsAffected int NULL, Notes nvarchar(max) NULL);
IF OBJECT_ID('legacy.ExamRegistrationMap') IS NULL
    CREATE TABLE legacy.ExamRegistrationMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('legacy.ExamRegistrationMap') AND name = 'IX_legacy_ExamRegistrationMap_NewId')
    CREATE INDEX IX_legacy_ExamRegistrationMap_NewId ON legacy.ExamRegistrationMap (NewId);

-- The legacy forms not yet mapped, with their key (the view read once).
SELECT k.LegacyId, k.TenantId, k.Sym, k.NewAcademicYearId, k.ExamTypeId, k.SemesterNumber, k.ProgramId, k.StudentRegistrationId,
       sr.RegistrationNo
INTO #keys
FROM legacy.vExamRegistrationKey k
JOIN legacy.StudentRegistration sr ON sr.StudentRegistrationID = k.StudentRegistrationId
WHERE NOT EXISTS (SELECT 1 FROM legacy.ExamRegistrationMap m WHERE m.LegacyId = k.LegacyId);
CREATE UNIQUE CLUSTERED INDEX IX_keys_id ON #keys (LegacyId);
CREATE INDEX IX_keys ON #keys (Sym, NewAcademicYearId, ExamTypeId, SemesterNumber, TenantId, ProgramId);

-- The active application forms with their key; a form whose id is a legacy id is a placeholder.
SELECT e.Id, e.TenantId, e.ExamScheduleId AS ScheduleId, COALESCE(NULLIF(e.SymbolNumber, ''), NULLIF(e.ExamRollNumber, '')) AS Sym,
       si.AcademicYearId, s.ExamTypeId, sem.Number AS SemesterNumber, s.ProgramId,
       CASE WHEN er.ExamRegistrationID IS NOT NULL THEN 1 ELSE 0 END AS IsPlaceholder
INTO #forms
FROM dbo.ExamRegistrations e
JOIN dbo.ExamSchedules s ON s.Id = e.ExamScheduleId
JOIN dbo.SemesterInstances si ON si.Id = s.SemesterInstanceId
JOIN dbo.Semesters sem ON sem.Id = si.SemesterId
LEFT JOIN legacy.ExamRegistration er ON er.ExamRegistrationID = e.Id
WHERE e.IsActive = 1;
CREATE UNIQUE CLUSTERED INDEX IX_forms_id ON #forms (Id);
CREATE INDEX IX_forms ON #forms (Sym, AcademicYearId, ExamTypeId, SemesterNumber, TenantId, ProgramId) INCLUDE (ScheduleId, IsPlaceholder);

-- Published results by schedule and symbol, to check whom a candidate form belongs to.
SELECT r.ExamScheduleId, r.SymbolNumber, MIN(r.RegistrationNumber) AS RegistrationNumber, COUNT(DISTINCT r.RegistrationNumber) AS Students
INTO #published
FROM dbo.ResultRecords r
WHERE r.SymbolNumber IS NOT NULL AND r.RegistrationNumber IS NOT NULL
GROUP BY r.ExamScheduleId, r.SymbolNumber;
CREATE UNIQUE CLUSTERED INDEX IX_published ON #published (ExamScheduleId, SymbolNumber);

-- Twin candidates: same office, program, symbol, academic year, exam type and semester;
-- placeholders excluded.
SELECT k.LegacyId, f.Id AS FormId, f.ScheduleId, k.Sym, k.RegistrationNo
INTO #cand
FROM #keys k
JOIN #forms f ON f.Sym = k.Sym AND f.AcademicYearId = k.NewAcademicYearId AND f.ExamTypeId = k.ExamTypeId
             AND f.SemesterNumber = k.SemesterNumber AND f.TenantId = k.TenantId AND f.ProgramId = k.ProgramId
             AND f.IsPlaceholder = 0
WHERE k.Sym IS NOT NULL AND k.NewAcademicYearId IS NOT NULL AND k.SemesterNumber IS NOT NULL;
CREATE INDEX IX_cand_legacy ON #cand (LegacyId);
CREATE INDEX IX_cand_form ON #cand (FormId);

-- One candidate per legacy form, one legacy form per candidate, and no published result for the
-- candidate that names another student by registration number.
SELECT c.LegacyId, c.FormId,
       CASE WHEN p.RegistrationNumber IS NOT NULL AND (p.Students > 1 OR p.RegistrationNumber <> c.RegistrationNo) THEN 1 ELSE 0 END AS StudentConflict,
       CASE WHEN fc.Claims > 1 THEN 1 ELSE 0 END AS FormClaimedTwice
INTO #twin
FROM #cand c
JOIN (SELECT LegacyId, COUNT(*) AS Candidates FROM #cand GROUP BY LegacyId) lc ON lc.LegacyId = c.LegacyId AND lc.Candidates = 1
JOIN (SELECT FormId, COUNT(*) AS Claims FROM #cand GROUP BY FormId) fc ON fc.FormId = c.FormId
LEFT JOIN #published p ON p.ExamScheduleId = c.ScheduleId AND p.SymbolNumber = c.Sym;

INSERT INTO legacy.ExamRegistrationMap (LegacyId, NewId, MatchedBy)
SELECT t.LegacyId, t.FormId, 'twin'
FROM #twin t WHERE t.StudentConflict = 0 AND t.FormClaimedTwice = 0;
DECLARE @twins int = @@ROWCOUNT;
DECLARE @conflicts int = (SELECT COUNT(*) FROM #twin WHERE StudentConflict = 1);
DECLARE @claimedTwice int = (SELECT COUNT(*) FROM #twin WHERE StudentConflict = 0 AND FormClaimedTwice = 1);
DECLARE @ambiguous int = (SELECT COUNT(*) FROM (SELECT LegacyId FROM #cand GROUP BY LegacyId HAVING COUNT(*) > 1) a);

-- By id: the form with the legacy id, carrying the same symbol or none; any office (the first
-- import parked some forms in the Engineering office).
INSERT INTO legacy.ExamRegistrationMap (LegacyId, NewId, MatchedBy)
SELECT k.LegacyId, e.Id,
       CASE WHEN e.TenantId = k.TenantId THEN 'id' ELSE 'id, other tenant' END
FROM #keys k
JOIN dbo.ExamRegistrations e ON e.Id = k.LegacyId
WHERE NOT EXISTS (SELECT 1 FROM legacy.ExamRegistrationMap m WHERE m.LegacyId = k.LegacyId)
  AND (COALESCE(NULLIF(e.SymbolNumber, ''), NULLIF(e.ExamRollNumber, '')) = k.Sym
       OR COALESCE(NULLIF(e.SymbolNumber, ''), NULLIF(e.ExamRollNumber, '')) IS NULL);
DECLARE @byId int = @@ROWCOUNT;

UPDATE legacy.ExamRegistrationMap SET RunId = (SELECT ISNULL(MAX(RunId), 0) + 1 FROM legacy.ImportRun) WHERE RunId IS NULL;

DECLARE @unmapped int = (SELECT COUNT(*) FROM legacy.vExamRegistrationKey k WHERE NOT EXISTS (SELECT 1 FROM legacy.ExamRegistrationMap m WHERE m.LegacyId = k.LegacyId));

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('4', '04a_ExamRegistrationMap', @started, SYSUTCDATETIME(), @twins + @byId,
        CONCAT('Mapped to a workbook form (twin): ', @twins, '; mapped to the form with the same id: ', @byId,
               '; legacy forms with more than one twin candidate: ', @ambiguous, '; twin candidates whose published result names another student: ', @conflicts,
               '; candidate forms claimed by more than one legacy form: ', @claimedTwice, '; legacy forms still unmapped: ', @unmapped,
               '; map rows: ', (SELECT COUNT(*) FROM legacy.ExamRegistrationMap)));
COMMIT;

-- Result sets ------------------------------------------------------------------------------------
SELECT 'ExamRegistrationMap' AS What, (SELECT COUNT(*) FROM legacy.ExamRegistrationMap) AS MapRows, @twins AS TwinsThisRun, @byId AS ByIdThisRun,
       @ambiguous AS AmbiguousTwins, @conflicts AS StudentConflicts, @claimedTwice AS FormsClaimedTwice, @unmapped AS StillUnmapped;
SELECT m.MatchedBy, COUNT(*) AS Rows_ FROM legacy.ExamRegistrationMap m GROUP BY m.MatchedBy ORDER BY m.MatchedBy;

SELECT 'Unmapped legacy forms' AS What,
       SUM(CASE WHEN k.Sym IS NULL THEN 1 ELSE 0 END) AS NoSymbol,
       SUM(CASE WHEN k.Sym IS NOT NULL AND e.Id IS NULL AND c.Candidates IS NULL THEN 1 ELSE 0 END) AS NoTwinNoPlaceholder,
       SUM(CASE WHEN k.Sym IS NOT NULL AND e.Id IS NOT NULL AND c.Candidates IS NULL THEN 1 ELSE 0 END) AS PlaceholderSymbolDiffers,
       SUM(CASE WHEN c.Candidates > 1 THEN 1 ELSE 0 END) AS MoreThanOneTwin,
       SUM(CASE WHEN t.StudentConflict = 1 THEN 1 ELSE 0 END) AS TwinNamesAnotherStudent,
       SUM(CASE WHEN t.StudentConflict = 0 AND t.FormClaimedTwice = 1 THEN 1 ELSE 0 END) AS TwinClaimedByAnotherLegacyForm,
       COUNT(*) AS Total
FROM #keys k
LEFT JOIN dbo.ExamRegistrations e ON e.Id = k.LegacyId
LEFT JOIN (SELECT LegacyId, COUNT(*) AS Candidates FROM #cand GROUP BY LegacyId) c ON c.LegacyId = k.LegacyId
LEFT JOIN #twin t ON t.LegacyId = k.LegacyId
WHERE NOT EXISTS (SELECT 1 FROM legacy.ExamRegistrationMap m WHERE m.LegacyId = k.LegacyId);

SELECT TOP 10 'Ambiguous twin key' AS What, k.TenantId, k.ProgramId, k.NewAcademicYearId, k.ExamTypeId, k.SemesterNumber, c.Candidates
FROM (SELECT LegacyId, COUNT(*) AS Candidates FROM #cand GROUP BY LegacyId HAVING COUNT(*) > 1) c JOIN #keys k ON k.LegacyId = c.LegacyId
ORDER BY c.Candidates DESC, k.LegacyId;

SELECT 'Twin and placeholder both exist' AS What, COUNT(*) AS Forms, SUM(x.HasSubjects) AS PlaceholderHasSubjects
FROM legacy.ExamRegistrationMap m
JOIN dbo.ExamRegistrations e ON e.Id = m.LegacyId AND e.Id <> m.NewId
OUTER APPLY (SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.ExamSubjectResults r WHERE r.ExamRegistrationId = e.Id) THEN 1 ELSE 0 END AS HasSubjects) x
WHERE m.MatchedBy LIKE 'twin%';

IF OBJECT_ID('tempdb..#keys') IS NOT NULL DROP TABLE #keys;
IF OBJECT_ID('tempdb..#forms') IS NOT NULL DROP TABLE #forms;
IF OBJECT_ID('tempdb..#twin') IS NOT NULL DROP TABLE #twin;
IF OBJECT_ID('tempdb..#cand') IS NOT NULL DROP TABLE #cand;
IF OBJECT_ID('tempdb..#published') IS NOT NULL DROP TABLE #published;
