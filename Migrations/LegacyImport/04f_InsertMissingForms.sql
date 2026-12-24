-- Phase 4, step 4.5b: the legacy exam forms that have no application form at all (no twin
-- from the workbook import, no placeholder from the first import), inserted into the
-- per-program, per-college schedule the workbook import uses; semester instances and schedules
-- are created only where none exists, exactly as 04e does.
-- Reads:  legacy.ExamRegistrationMap, legacy.vExamRegistrationKey (both from 04a),
--         legacy.ExamRegistration (field values), dbo.Semesters, dbo.AcademicYears,
--         dbo.Programs, dbo.Colleges, dbo.ExamTypes.
-- Writes: dbo.ExamRegistrations (inserts only; the FWUEMIS id is kept with IDENTITY_INSERT
--         when free, else a new id), dbo.SemesterInstances and dbo.ExamSchedules (inserts only),
--         legacy.ExamRegistrationMap (MatchedBy 'inserted'), legacy.ImportRun.
-- Never:  updates or deletes an existing form; sets IsResultConfirmed; takes a SymbolNumber
--         another form already carries (the symbol then stays in ExamRollNumber only).
-- Re-run: a legacy form in the map is skipped, so a second run inserts nothing.
-- Run in the application database after 04a to 04e; production after Phase 0 staged legacy.*.
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
IF OBJECT_ID('tempdb..#target') IS NOT NULL DROP TABLE #target;
IF OBJECT_ID('tempdb..#newSchedule') IS NOT NULL DROP TABLE #newSchedule;
IF OBJECT_ID('tempdb..#out') IS NOT NULL DROP TABLE #out;
IF OBJECT_ID('tempdb..#symbol') IS NOT NULL DROP TABLE #symbol;

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt) VALUES ('4', '04f_InsertMissingForms', @started);
DECLARE @runId int = SCOPE_IDENTITY();

-- ---------------------------------------------------------------------------
-- The legacy forms with no application form.
-- ---------------------------------------------------------------------------
SELECT k.LegacyId, k.TenantId, k.StudentRegistrationId, k.ProgramId, k.Sym, k.NewAcademicYearId, k.ExamTypeId, k.SemesterNumber,
       k.LegacyExamScheduleId, k.CollegeId, k.Year, k.Part, k.IsActive,
       CASE WHEN EXISTS (SELECT 1 FROM dbo.ExamRegistrations e WHERE e.Id = k.LegacyId) THEN 0 ELSE 1 END AS IdFree,
       CAST(NULL AS int) AS SemesterInstanceId, CAST(NULL AS int) AS ScheduleId
INTO #target
FROM legacy.vExamRegistrationKey k
WHERE NOT EXISTS (SELECT 1 FROM legacy.ExamRegistrationMap m WHERE m.LegacyId = k.LegacyId);

DECLARE @candidates int = (SELECT COUNT(*) FROM #target);
DECLARE @noSymbol int = (SELECT COUNT(*) FROM #target WHERE Sym IS NULL);
DECLARE @incomplete int = (SELECT COUNT(*) FROM #target WHERE Sym IS NOT NULL
                           AND (NewAcademicYearId IS NULL OR SemesterNumber IS NULL OR CollegeId IS NULL OR ProgramId IS NULL
                                OR NOT EXISTS (SELECT 1 FROM dbo.Semesters s WHERE s.Number = SemesterNumber)
                                OR NOT EXISTS (SELECT 1 FROM dbo.Colleges c WHERE c.Id = CollegeId)
                                OR NOT EXISTS (SELECT 1 FROM dbo.Programs p WHERE p.Id = ProgramId)));

DELETE FROM #target
WHERE Sym IS NULL
   OR NewAcademicYearId IS NULL OR SemesterNumber IS NULL OR CollegeId IS NULL OR ProgramId IS NULL
   OR NOT EXISTS (SELECT 1 FROM dbo.Semesters s WHERE s.Number = SemesterNumber)
   OR NOT EXISTS (SELECT 1 FROM dbo.Colleges c WHERE c.Id = CollegeId)
   OR NOT EXISTS (SELECT 1 FROM dbo.Programs p WHERE p.Id = ProgramId);

-- ---------------------------------------------------------------------------
-- Semester instances and schedules, as in 04e.
-- ---------------------------------------------------------------------------
INSERT INTO dbo.SemesterInstances (TenantId, SemesterId, AcademicYearId, ProgramId, StartDate, EndDate, Remark)
SELECT t.TenantId, s.Id, t.NewAcademicYearId, t.ProgramId,
       DATEFROMPARTS(COALESCE(TRY_CONVERT(int, ay.AcademicYearName), 2000), CASE WHEN t.SemesterNumber % 2 = 1 THEN 1 ELSE 7 END, 1),
       DATEADD(month, 6, DATEFROMPARTS(COALESCE(TRY_CONVERT(int, ay.AcademicYearName), 2000), CASE WHEN t.SemesterNumber % 2 = 1 THEN 1 ELSE 7 END, 1)),
       'Created for legacy FWUEMIS import (Phase 4)'
FROM (SELECT DISTINCT TenantId, ProgramId, SemesterNumber, NewAcademicYearId FROM #target) t
JOIN dbo.Semesters s ON s.Number = t.SemesterNumber
JOIN dbo.AcademicYears ay ON ay.Id = t.NewAcademicYearId
WHERE NOT EXISTS (SELECT 1 FROM dbo.SemesterInstances si WHERE si.SemesterId = s.Id AND si.AcademicYearId = t.NewAcademicYearId AND si.ProgramId = t.ProgramId);
DECLARE @semInstances int = @@ROWCOUNT;

UPDATE t SET SemesterInstanceId = si.Id
FROM #target t
JOIN dbo.Semesters s ON s.Number = t.SemesterNumber
JOIN dbo.SemesterInstances si ON si.SemesterId = s.Id AND si.AcademicYearId = t.NewAcademicYearId AND si.ProgramId = t.ProgramId;

SELECT t.TenantId, t.CollegeId, t.ProgramId, t.SemesterInstanceId, t.ExamTypeId, p.LevelId,
       LEFT(CONCAT(p.ShortName, ' Sem ', t.SemesterNumber, ' ', et.Name, ' ', ay.AcademicYearName, ' (', c.Code, ')'), 100) AS Name_,
       LEFT(CONCAT(p.ShortName, '-S', t.SemesterNumber, '-',
                   CASE t.ExamTypeId WHEN 1 THEN 'REG' WHEN 2 THEN 'PAR' WHEN 3 THEN 'SUP' WHEN 4 THEN 'CHC' WHEN 5 THEN 'SPC' ELSE UPPER(LEFT(et.Name, 3)) END,
                   '-', ay.AcademicYearName, '-', c.Code), 100) AS Code_
INTO #newSchedule
FROM (SELECT DISTINCT TenantId, ProgramId, SemesterNumber, SemesterInstanceId, ExamTypeId, CollegeId FROM #target WHERE SemesterInstanceId IS NOT NULL) t
JOIN dbo.Programs p ON p.Id = t.ProgramId
JOIN dbo.ExamTypes et ON et.Id = t.ExamTypeId
JOIN dbo.Colleges c ON c.Id = t.CollegeId
JOIN dbo.SemesterInstances si ON si.Id = t.SemesterInstanceId
JOIN dbo.AcademicYears ay ON ay.Id = si.AcademicYearId
WHERE NOT EXISTS (SELECT 1 FROM dbo.ExamSchedules x WHERE x.ProgramId = t.ProgramId AND x.SemesterInstanceId = t.SemesterInstanceId
                                                      AND x.ExamTypeId = t.ExamTypeId AND x.CollegeId = t.CollegeId);

UPDATE n SET Code_ = LEFT(CONCAT(n.Code_, '-P', n.ProgramId), 100), Name_ = LEFT(CONCAT(n.Name_, ' [P', n.ProgramId, ']'), 100)
FROM #newSchedule n
WHERE EXISTS (SELECT 1 FROM dbo.ExamSchedules x WHERE x.ExamScheduleCode = n.Code_)
   OR EXISTS (SELECT 1 FROM #newSchedule o WHERE o.Code_ = n.Code_ AND o.ProgramId <> n.ProgramId);

INSERT INTO dbo.ExamSchedules (TenantId, CollegeId, ExamScheduleName, ExamScheduleCode, ProgramId, SemesterInstanceId, ExamTypeId, LevelId,
                               StartTime, EndTime, IsActive, MinElectiveSubjects, Remarks)
SELECT TenantId, CollegeId, Name_, Code_, ProgramId, SemesterInstanceId, ExamTypeId, LevelId,
       '10:00', '13:00', 0, 0, 'Created for legacy FWUEMIS import (Phase 4)'
FROM #newSchedule;
DECLARE @schedules int = @@ROWCOUNT;

UPDATE t SET ScheduleId = x.Id
FROM #target t
CROSS APPLY (SELECT MIN(s.Id) AS Id FROM dbo.ExamSchedules s
             WHERE s.ProgramId = t.ProgramId AND s.SemesterInstanceId = t.SemesterInstanceId
               AND s.ExamTypeId = t.ExamTypeId AND s.CollegeId = t.CollegeId) x
WHERE t.SemesterInstanceId IS NOT NULL;

DECLARE @unresolved int = (SELECT COUNT(*) FROM #target WHERE ScheduleId IS NULL);
DELETE FROM #target WHERE ScheduleId IS NULL;

-- ---------------------------------------------------------------------------
-- The forms. SymbolNumber is unique across the table (filtered index), so a
-- symbol another form carries, or that two new forms share, goes into
-- ExamRollNumber only; ExamRollNumber always holds the symbol, as the
-- workbook forms do.
-- ---------------------------------------------------------------------------
CREATE TABLE #out (NewId int NOT NULL, LegacyId int NOT NULL);

;WITH ranked AS (
    SELECT t.LegacyId, ROW_NUMBER() OVER (PARTITION BY t.Sym ORDER BY t.LegacyId) AS rn,
           CASE WHEN EXISTS (SELECT 1 FROM dbo.ExamRegistrations e WHERE e.SymbolNumber = t.Sym) THEN 1 ELSE 0 END AS taken
    FROM #target t)
SELECT LegacyId, CASE WHEN rn = 1 AND taken = 0 THEN 1 ELSE 0 END AS SymbolFree INTO #symbol FROM ranked;

SET IDENTITY_INSERT dbo.ExamRegistrations ON;
INSERT INTO dbo.ExamRegistrations
    (Id, TenantId, AcademicYearId, CollegeId, ExamScheduleId, ProgramsId, StudentRegistrationId, Status, IsActive, IsSupplementary, IsResultConfirmed,
     SymbolNumber, ExamRollNumber, FeeEnclosed, AttendancePercentage, RegistrationDate, VerifiedDate, Sgpa, Remarks,
     LegacyExamRegistrationId, LegacyExamScheduleId, LegacyYear, LegacyPart, LegacyResultStatus, LegacyDivision, IsBack, IsWithHeld)
OUTPUT inserted.Id, inserted.LegacyExamRegistrationId INTO #out (NewId, LegacyId)
SELECT t.LegacyId, t.TenantId, t.NewAcademicYearId, t.CollegeId, t.ScheduleId, t.ProgramId, t.StudentRegistrationId, 2, COALESCE(t.IsActive, 1),
       CASE WHEN t.ExamTypeId = 3 THEN 1 ELSE 0 END, 0,
       CASE WHEN sy.SymbolFree = 1 THEN LEFT(t.Sym, 50) END, LEFT(t.Sym, 20),
       er.FeeEnclosed, CASE WHEN er.AttendancePercentage BETWEEN 0 AND 100 THEN er.AttendancePercentage END, er.RegistrationDate, er.VerifiedDate,
       NULLIF(LTRIM(RTRIM(er.SGPA)), ''), NULLIF(LEFT(LTRIM(RTRIM(er.Remarks)), 255), ''),
       t.LegacyId, t.LegacyExamScheduleId, LEFT(t.Year, 10), LEFT(t.Part, 10), NULLIF(LEFT(LTRIM(RTRIM(er.ResultStatus)), 20), ''),
       NULLIF(LEFT(LTRIM(RTRIM(er.Division)), 50), ''), COALESCE(er.IsBack, 0), COALESCE(er.IsWithHeld, 0)
FROM #target t
JOIN #symbol sy ON sy.LegacyId = t.LegacyId
JOIN legacy.ExamRegistration er ON er.ExamRegistrationID = t.LegacyId
WHERE t.IdFree = 1;
DECLARE @withLegacyId int = @@ROWCOUNT;
SET IDENTITY_INSERT dbo.ExamRegistrations OFF;

INSERT INTO dbo.ExamRegistrations
    (TenantId, AcademicYearId, CollegeId, ExamScheduleId, ProgramsId, StudentRegistrationId, Status, IsActive, IsSupplementary, IsResultConfirmed,
     SymbolNumber, ExamRollNumber, FeeEnclosed, AttendancePercentage, RegistrationDate, VerifiedDate, Sgpa, Remarks,
     LegacyExamRegistrationId, LegacyExamScheduleId, LegacyYear, LegacyPart, LegacyResultStatus, LegacyDivision, IsBack, IsWithHeld)
OUTPUT inserted.Id, inserted.LegacyExamRegistrationId INTO #out (NewId, LegacyId)
SELECT t.TenantId, t.NewAcademicYearId, t.CollegeId, t.ScheduleId, t.ProgramId, t.StudentRegistrationId, 2, COALESCE(t.IsActive, 1),
       CASE WHEN t.ExamTypeId = 3 THEN 1 ELSE 0 END, 0,
       CASE WHEN sy.SymbolFree = 1 THEN LEFT(t.Sym, 50) END, LEFT(t.Sym, 20),
       er.FeeEnclosed, CASE WHEN er.AttendancePercentage BETWEEN 0 AND 100 THEN er.AttendancePercentage END, er.RegistrationDate, er.VerifiedDate,
       NULLIF(LTRIM(RTRIM(er.SGPA)), ''), NULLIF(LEFT(LTRIM(RTRIM(er.Remarks)), 255), ''),
       t.LegacyId, t.LegacyExamScheduleId, LEFT(t.Year, 10), LEFT(t.Part, 10), NULLIF(LEFT(LTRIM(RTRIM(er.ResultStatus)), 20), ''),
       NULLIF(LEFT(LTRIM(RTRIM(er.Division)), 50), ''), COALESCE(er.IsBack, 0), COALESCE(er.IsWithHeld, 0)
FROM #target t
JOIN #symbol sy ON sy.LegacyId = t.LegacyId
JOIN legacy.ExamRegistration er ON er.ExamRegistrationID = t.LegacyId
WHERE t.IdFree = 0;
DECLARE @withNewId int = @@ROWCOUNT;

INSERT INTO legacy.ExamRegistrationMap (LegacyId, NewId, MatchedBy, RunId)
SELECT o.LegacyId, o.NewId, 'inserted', @runId FROM #out o
WHERE NOT EXISTS (SELECT 1 FROM legacy.ExamRegistrationMap m WHERE m.LegacyId = o.LegacyId);

DECLARE @symbolInRollOnly int = (SELECT COUNT(*) FROM #symbol WHERE SymbolFree = 0);
DECLARE @noStudent int = (SELECT COUNT(*) FROM #target WHERE StudentRegistrationId IS NULL);

UPDATE legacy.ImportRun SET FinishedAt = SYSUTCDATETIME(), RowsAffected = @withLegacyId + @withNewId + @semInstances + @schedules,
       Notes = CONCAT('Forms inserted with the legacy id: ', @withLegacyId, '; with a new id: ', @withNewId,
                      '; semester instances created: ', @semInstances, '; schedules created: ', @schedules,
                      '; skipped: no symbol ', @noSymbol, ', incomplete key ', @incomplete, ', no schedule resolved ', @unresolved,
                      '; inserted forms whose symbol is in ExamRollNumber only (SymbolNumber taken): ', @symbolInRollOnly,
                      '; inserted forms without a student: ', @noStudent, '; candidates: ', @candidates)
WHERE RunId = @runId;

IF OBJECT_ID('tempdb..#target') IS NOT NULL DROP TABLE #target;
IF OBJECT_ID('tempdb..#newSchedule') IS NOT NULL DROP TABLE #newSchedule;
IF OBJECT_ID('tempdb..#out') IS NOT NULL DROP TABLE #out;
IF OBJECT_ID('tempdb..#symbol') IS NOT NULL DROP TABLE #symbol;
IF OBJECT_ID('tempdb..#symbol') IS NOT NULL DROP TABLE #symbol;
COMMIT;

SELECT 'Missing forms inserted' AS What, @withLegacyId AS InsertedWithLegacyId, @withNewId AS InsertedWithNewId, @semInstances AS SemesterInstancesCreated,
       @schedules AS SchedulesCreated, @noSymbol AS SkippedNoSymbol, @incomplete AS SkippedIncompleteKey, @unresolved AS SkippedNoSchedule,
       @symbolInRollOnly AS SymbolInRollNumberOnly, @noStudent AS WithoutStudent, @candidates AS Candidates;
