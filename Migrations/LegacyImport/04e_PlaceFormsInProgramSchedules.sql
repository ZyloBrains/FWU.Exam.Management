-- Phase 4, step 4.5a: move the placeholder exam forms (the forms the first FWUEMIS import
-- created with the legacy id, in 155 level-wide schedules of the wrong program) into the
-- per-program, per-college schedule the workbook import uses, creating the semester instance
-- and the schedule only where none exists.
-- Reads:  legacy.ExamRegistrationMap (MatchedBy 'id'), legacy.vExamRegistrationKey (both from
--         04a), dbo.Semesters, dbo.AcademicYears, dbo.Programs, dbo.Colleges, dbo.ExamTypes.
-- Writes: dbo.SemesterInstances and dbo.ExamSchedules (inserts only, where the key has none),
--         dbo.ExamRegistrations.ExamScheduleId, AcademicYearId and ProgramsId of the moved
--         forms, legacy.ExamRegistrationMove (one row per moved form), legacy.ImportRun.
-- Never:  moves a form that has subject results, a form whose tenant differs from its student's
--         office, or a form whose key is incomplete; deletes nothing; touches no other column.
-- Re-run: a form in legacy.ExamRegistrationMove, or already in its target schedule, is skipped;
--         semester instances and schedules are matched by key before anything is inserted.
-- Run in the application database after 04a (and 04b to 04d); production after Phase 0 staged legacy.*.
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
IF OBJECT_ID('tempdb..#target') IS NOT NULL DROP TABLE #target;
IF OBJECT_ID('tempdb..#newSchedule') IS NOT NULL DROP TABLE #newSchedule;

IF OBJECT_ID('legacy.ExamRegistrationMove') IS NULL
    CREATE TABLE legacy.ExamRegistrationMove (
        FormId int NOT NULL PRIMARY KEY,
        OldScheduleId int NOT NULL,
        NewScheduleId int NOT NULL,
        RunId int NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt) VALUES ('4', '04e_PlaceFormsInProgramSchedules', @started);
DECLARE @runId int = SCOPE_IDENTITY();

-- ---------------------------------------------------------------------------
-- The placeholders and where each belongs.
-- ---------------------------------------------------------------------------
SELECT m.LegacyId, e.Id AS FormId, e.ExamScheduleId AS OldScheduleId, e.TenantId AS FormTenantId,
       k.TenantId, k.ProgramId, k.SemesterNumber, k.NewAcademicYearId, k.ExamTypeId, k.CollegeId,
       CASE WHEN EXISTS (SELECT 1 FROM dbo.ExamSubjectResults r WHERE r.ExamRegistrationId = e.Id) THEN 1 ELSE 0 END AS HasSubjects,
       CAST(NULL AS int) AS SemesterInstanceId, CAST(NULL AS int) AS NewScheduleId
INTO #target
FROM legacy.ExamRegistrationMap m
JOIN dbo.ExamRegistrations e ON e.Id = m.NewId
JOIN legacy.vExamRegistrationKey k ON k.LegacyId = m.LegacyId
WHERE m.MatchedBy = 'id'
  AND NOT EXISTS (SELECT 1 FROM legacy.ExamRegistrationMove mv WHERE mv.FormId = e.Id);

DECLARE @withSubjects int = (SELECT COUNT(*) FROM #target WHERE HasSubjects = 1);
DECLARE @tenantDiffers int = (SELECT COUNT(*) FROM #target WHERE HasSubjects = 0 AND FormTenantId <> TenantId);
DECLARE @incomplete int = (SELECT COUNT(*) FROM #target WHERE HasSubjects = 0 AND FormTenantId = TenantId
                           AND (NewAcademicYearId IS NULL OR SemesterNumber IS NULL OR CollegeId IS NULL OR ProgramId IS NULL
                                OR NOT EXISTS (SELECT 1 FROM dbo.Semesters s WHERE s.Number = SemesterNumber)
                                OR NOT EXISTS (SELECT 1 FROM dbo.Colleges c WHERE c.Id = CollegeId)
                                OR NOT EXISTS (SELECT 1 FROM dbo.Programs p WHERE p.Id = ProgramId)));

DELETE FROM #target
WHERE HasSubjects = 1 OR FormTenantId <> TenantId
   OR NewAcademicYearId IS NULL OR SemesterNumber IS NULL OR CollegeId IS NULL OR ProgramId IS NULL
   OR NOT EXISTS (SELECT 1 FROM dbo.Semesters s WHERE s.Number = SemesterNumber)
   OR NOT EXISTS (SELECT 1 FROM dbo.Colleges c WHERE c.Id = CollegeId)
   OR NOT EXISTS (SELECT 1 FROM dbo.Programs p WHERE p.Id = ProgramId);

-- ---------------------------------------------------------------------------
-- Semester instances: one per (program, semester, academic year), as the
-- workbook import made them. The unique index is on exactly that key.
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

-- ---------------------------------------------------------------------------
-- Schedules: one per (program, semester instance, exam type, college), named
-- and coded like the workbook import's ("BBS Sem 3 Regular 2024 (SCH016)",
-- "BBS-S3-REG-2024-SCH016"), inactive, 10:00 to 13:00.
-- ---------------------------------------------------------------------------
IF OBJECT_ID('tempdb..#newSchedule') IS NOT NULL DROP TABLE #newSchedule;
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

-- Two programs can share a short name (BBS semester and BBS yearly): a code that another
-- schedule already carries, or that two new schedules would share, gets the program id.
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

UPDATE t SET NewScheduleId = x.Id
FROM #target t
CROSS APPLY (SELECT MIN(s.Id) AS Id FROM dbo.ExamSchedules s
             WHERE s.ProgramId = t.ProgramId AND s.SemesterInstanceId = t.SemesterInstanceId
               AND s.ExamTypeId = t.ExamTypeId AND s.CollegeId = t.CollegeId) x
WHERE t.SemesterInstanceId IS NOT NULL;

DECLARE @alreadyPlaced int = (SELECT COUNT(*) FROM #target WHERE NewScheduleId = OldScheduleId);

-- ---------------------------------------------------------------------------
-- The move.
-- ---------------------------------------------------------------------------
INSERT INTO legacy.ExamRegistrationMove (FormId, OldScheduleId, NewScheduleId, RunId)
SELECT FormId, OldScheduleId, NewScheduleId, @runId
FROM #target WHERE NewScheduleId IS NOT NULL AND NewScheduleId <> OldScheduleId;
DECLARE @moved int = @@ROWCOUNT;

UPDATE e SET e.ExamScheduleId = t.NewScheduleId,
             e.AcademicYearId = t.NewAcademicYearId,
             e.ProgramsId = t.ProgramId
FROM dbo.ExamRegistrations e
JOIN #target t ON t.FormId = e.Id
WHERE t.NewScheduleId IS NOT NULL AND t.NewScheduleId <> t.OldScheduleId;

DECLARE @unresolved int = (SELECT COUNT(*) FROM #target WHERE NewScheduleId IS NULL);
DECLARE @collegeCodeDiffers int = (SELECT COUNT(*) FROM legacy.College lc JOIN dbo.Colleges c ON c.Id = lc.CollegeID WHERE LTRIM(RTRIM(c.Code)) <> LTRIM(RTRIM(lc.CollegeCode)));

UPDATE legacy.ImportRun SET FinishedAt = SYSUTCDATETIME(), RowsAffected = @moved + @semInstances + @schedules,
       Notes = CONCAT('Forms moved: ', @moved, '; already in their schedule: ', @alreadyPlaced, '; semester instances created: ', @semInstances,
                      '; schedules created: ', @schedules, '; skipped: with subject results ', @withSubjects, ', tenant differs ', @tenantDiffers,
                      ', incomplete key ', @incomplete, ', no schedule resolved ', @unresolved,
                      '; legacy colleges whose code differs from the application''s: ', @collegeCodeDiffers)
WHERE RunId = @runId;

IF OBJECT_ID('tempdb..#target') IS NOT NULL DROP TABLE #target;
IF OBJECT_ID('tempdb..#newSchedule') IS NOT NULL DROP TABLE #newSchedule;
COMMIT;

SELECT 'Placeholder forms placed' AS What, @moved AS FormsMoved, @alreadyPlaced AS AlreadyPlaced, @semInstances AS SemesterInstancesCreated, @schedules AS SchedulesCreated,
       @withSubjects AS SkippedWithSubjects, @tenantDiffers AS SkippedTenantDiffers, @incomplete AS SkippedIncompleteKey, @unresolved AS SkippedNoSchedule,
       @collegeCodeDiffers AS LegacyCollegesWithOtherCode;
