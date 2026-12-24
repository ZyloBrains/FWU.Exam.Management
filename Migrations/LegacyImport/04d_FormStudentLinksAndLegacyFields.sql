-- Phase 4, steps 4.3 and 4.4: the student link on every mapped exam form, and the FWUEMIS
-- fields the form keeps as history (legacy ids, year and part, result status, division, back
-- paper, withheld, SGPA, fee, attendance, registration date, remarks).
-- Reads:  legacy.ExamRegistrationMap, legacy.vExamRegistrationKey, legacy.ExamRegistration,
--         dbo.StudentRegistrations, dbo.ExamSchedules.
-- Writes: dbo.ExamRegistrations (fills empty columns only), legacy.ImportRun.
-- Never:  replaces a value already on the form; sets IsBack or IsWithHeld back to 0; changes
--         AcademicYearId (differences are counted); sets IsResultConfirmed or its date (the
--         confirmation lock would stop the Phase 5 marks import; the office confirms after it);
--         inserts or deletes a form. A form that several legacy forms map to takes the legacy
--         ids of the lowest legacy id; the rest are counted, not written.
-- Re-run: every write is "where empty", so the second run changes nothing.
-- Run in the application database after 04a_ExamRegistrationMap.sql (which fills the map and
-- creates the view) and after the migration AddLegacyExamFormFields.
SET QUOTED_IDENTIFIER ON; -- the filtered indexes on ExamRegistrations require it
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
IF OBJECT_ID('tempdb..#src') IS NOT NULL DROP TABLE #src;

IF OBJECT_ID('legacy.ImportRun') IS NULL
    CREATE TABLE legacy.ImportRun (
        RunId int IDENTITY(1,1) PRIMARY KEY,
        Phase nvarchar(20) NOT NULL,
        Script nvarchar(100) NOT NULL,
        StartedAt datetime2 NOT NULL,
        FinishedAt datetime2 NULL,
        RowsAffected int NULL,
        Notes nvarchar(max) NULL);

IF OBJECT_ID('legacy.ExamRegistrationMap') IS NULL OR OBJECT_ID('legacy.vExamRegistrationKey') IS NULL
    THROW 50000, N'04a_ExamRegistrationMap.sql has not run: the map or the key view is missing.', 1;

-- One source row per application form: the lowest legacy id when several legacy forms map
-- to the same form (duplicates FWUEMIS itself carries).
;WITH ranked AS (
    SELECT m.NewId, m.LegacyId,
           ROW_NUMBER() OVER (PARTITION BY m.NewId ORDER BY m.LegacyId) AS rn
    FROM legacy.ExamRegistrationMap m)
SELECT r.NewId, r.LegacyId,
       k.StudentRegistrationId, k.NewAcademicYearId,
       er.ExamScheduleID AS LegacyExamScheduleId,
       NULLIF(LEFT(LTRIM(RTRIM(er.Year)), 10), '') AS LegacyYear,
       NULLIF(LEFT(LTRIM(RTRIM(er.Part)), 10), '') AS LegacyPart,
       NULLIF(LEFT(LTRIM(RTRIM(er.ResultStatus)), 20), '') AS LegacyResultStatus,
       NULLIF(LEFT(LTRIM(RTRIM(er.Division)), 50), '') AS LegacyDivision,
       COALESCE(er.IsBack, 0) AS IsBack, COALESCE(er.IsWithHeld, 0) AS IsWithHeld,
       NULLIF(LEFT(LTRIM(RTRIM(er.SGPA)), 50), '') AS Sgpa,
       er.FeeEnclosed, er.AttendancePercentage, er.RegistrationDate,
       NULLIF(LEFT(LTRIM(RTRIM(er.Remarks)), 255), '') AS Remarks,
       COALESCE(er.IsResultConfirm, 0) AS IsResultConfirm,
       e.StudentRegistrationId AS FormStudentId, e.ProgramsId AS FormProgramId, e.AcademicYearId AS FormYearId,
       e.LegacyExamRegistrationId AS FormLegacyId, e.LegacyExamScheduleId AS FormLegacySchedule,
       e.LegacyYear AS FormYear, e.LegacyPart AS FormPart, e.LegacyResultStatus AS FormResultStatus,
       e.LegacyDivision AS FormDivision, e.IsBack AS FormIsBack, e.IsWithHeld AS FormIsWithHeld,
       e.Sgpa AS FormSgpa, e.FeeEnclosed AS FormFee, e.AttendancePercentage AS FormAttendance,
       e.RegistrationDate AS FormRegDate, e.Remarks AS FormRemarks,
       s.ProgramId AS ScheduleProgramId,
       CASE WHEN EXISTS (SELECT 1 FROM dbo.StudentRegistrations x WHERE x.Id = k.StudentRegistrationId) THEN 1 ELSE 0 END AS StudentExists
INTO #src
FROM ranked r
JOIN legacy.ExamRegistration er ON er.ExamRegistrationID = r.LegacyId
JOIN legacy.vExamRegistrationKey k ON k.LegacyId = r.LegacyId
JOIN dbo.ExamRegistrations e ON e.Id = r.NewId
JOIN dbo.ExamSchedules s ON s.Id = e.ExamScheduleId
WHERE r.rn = 1;

CREATE UNIQUE INDEX IX_src_NewId ON #src (NewId);

-- What the run will fill, counted before the update.
DECLARE @students int = (SELECT COUNT(*) FROM #src WHERE FormStudentId IS NULL AND StudentRegistrationId IS NOT NULL AND StudentExists = 1);
DECLARE @studentMissing int = (SELECT COUNT(*) FROM #src WHERE FormStudentId IS NULL AND (StudentRegistrationId IS NULL OR StudentExists = 0));
DECLARE @programs int = (SELECT COUNT(*) FROM #src WHERE FormProgramId IS NULL AND ScheduleProgramId IS NOT NULL);
DECLARE @legacyIds int = (SELECT COUNT(*) FROM #src WHERE FormLegacyId IS NULL);
DECLARE @legacyIdDiffers int = (SELECT COUNT(*) FROM #src WHERE FormLegacyId IS NOT NULL AND FormLegacyId <> LegacyId);
DECLARE @legacySchedules int = (SELECT COUNT(*) FROM #src WHERE FormLegacySchedule IS NULL AND LegacyExamScheduleId IS NOT NULL);
DECLARE @years int = (SELECT COUNT(*) FROM #src WHERE FormYear IS NULL AND LegacyYear IS NOT NULL);
DECLARE @parts int = (SELECT COUNT(*) FROM #src WHERE FormPart IS NULL AND LegacyPart IS NOT NULL);
DECLARE @resultStatus int = (SELECT COUNT(*) FROM #src WHERE FormResultStatus IS NULL AND LegacyResultStatus IS NOT NULL);
DECLARE @divisions int = (SELECT COUNT(*) FROM #src WHERE FormDivision IS NULL AND LegacyDivision IS NOT NULL);
DECLARE @backs int = (SELECT COUNT(*) FROM #src WHERE FormIsBack = 0 AND IsBack = 1);
DECLARE @withhelds int = (SELECT COUNT(*) FROM #src WHERE FormIsWithHeld = 0 AND IsWithHeld = 1);
DECLARE @sgpas int = (SELECT COUNT(*) FROM #src WHERE FormSgpa IS NULL AND Sgpa IS NOT NULL);
DECLARE @fees int = (SELECT COUNT(*) FROM #src WHERE FormFee IS NULL AND FeeEnclosed IS NOT NULL);
DECLARE @attendances int = (SELECT COUNT(*) FROM #src WHERE FormAttendance IS NULL AND AttendancePercentage IS NOT NULL AND AttendancePercentage BETWEEN 0 AND 100);
DECLARE @regDates int = (SELECT COUNT(*) FROM #src WHERE FormRegDate IS NULL AND RegistrationDate IS NOT NULL);
DECLARE @remarks int = (SELECT COUNT(*) FROM #src WHERE FormRemarks IS NULL AND Remarks IS NOT NULL);
DECLARE @yearDiffers int = (SELECT COUNT(*) FROM #src WHERE NewAcademicYearId IS NOT NULL AND FormYearId <> NewAcademicYearId);
DECLARE @confirmedDeferred int = (SELECT COUNT(*) FROM #src WHERE IsResultConfirm = 1);
DECLARE @mappedForms int = (SELECT COUNT(*) FROM #src);
DECLARE @extraLegacyRows int = (SELECT COUNT(*) FROM legacy.ExamRegistrationMap) - @mappedForms;

UPDATE e SET
    e.StudentRegistrationId = CASE WHEN e.StudentRegistrationId IS NULL AND s.StudentExists = 1 THEN s.StudentRegistrationId ELSE e.StudentRegistrationId END,
    e.ProgramsId = COALESCE(e.ProgramsId, s.ScheduleProgramId),
    e.LegacyExamRegistrationId = COALESCE(e.LegacyExamRegistrationId, s.LegacyId),
    e.LegacyExamScheduleId = COALESCE(e.LegacyExamScheduleId, s.LegacyExamScheduleId),
    e.LegacyYear = COALESCE(e.LegacyYear, s.LegacyYear),
    e.LegacyPart = COALESCE(e.LegacyPart, s.LegacyPart),
    e.LegacyResultStatus = COALESCE(e.LegacyResultStatus, s.LegacyResultStatus),
    e.LegacyDivision = COALESCE(e.LegacyDivision, s.LegacyDivision),
    e.IsBack = CASE WHEN s.IsBack = 1 THEN 1 ELSE e.IsBack END,
    e.IsWithHeld = CASE WHEN s.IsWithHeld = 1 THEN 1 ELSE e.IsWithHeld END,
    e.Sgpa = COALESCE(e.Sgpa, s.Sgpa),
    e.FeeEnclosed = COALESCE(e.FeeEnclosed, s.FeeEnclosed),
    e.AttendancePercentage = COALESCE(e.AttendancePercentage, CASE WHEN s.AttendancePercentage BETWEEN 0 AND 100 THEN s.AttendancePercentage END),
    e.RegistrationDate = COALESCE(e.RegistrationDate, s.RegistrationDate),
    e.Remarks = COALESCE(e.Remarks, s.Remarks)
FROM dbo.ExamRegistrations e
JOIN #src s ON s.NewId = e.Id
WHERE (e.StudentRegistrationId IS NULL AND s.StudentExists = 1 AND s.StudentRegistrationId IS NOT NULL)
   OR (e.ProgramsId IS NULL AND s.ScheduleProgramId IS NOT NULL)
   OR e.LegacyExamRegistrationId IS NULL
   OR (e.LegacyExamScheduleId IS NULL AND s.LegacyExamScheduleId IS NOT NULL)
   OR (e.LegacyYear IS NULL AND s.LegacyYear IS NOT NULL)
   OR (e.LegacyPart IS NULL AND s.LegacyPart IS NOT NULL)
   OR (e.LegacyResultStatus IS NULL AND s.LegacyResultStatus IS NOT NULL)
   OR (e.LegacyDivision IS NULL AND s.LegacyDivision IS NOT NULL)
   OR (e.IsBack = 0 AND s.IsBack = 1)
   OR (e.IsWithHeld = 0 AND s.IsWithHeld = 1)
   OR (e.Sgpa IS NULL AND s.Sgpa IS NOT NULL)
   OR (e.FeeEnclosed IS NULL AND s.FeeEnclosed IS NOT NULL)
   OR (e.AttendancePercentage IS NULL AND s.AttendancePercentage BETWEEN 0 AND 100)
   OR (e.RegistrationDate IS NULL AND s.RegistrationDate IS NOT NULL)
   OR (e.Remarks IS NULL AND s.Remarks IS NOT NULL);

DECLARE @formsTouched int = @@ROWCOUNT;

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('4', '04d_FormStudentLinksAndLegacyFields', @started, SYSUTCDATETIME(), @formsTouched,
        CONCAT('Forms touched: ', @formsTouched, ' of ', @mappedForms, ' mapped; students linked: ', @students,
               '; mapped forms whose legacy student is missing here: ', @studentMissing,
               '; program set from the schedule: ', @programs,
               '; legacy form id set: ', @legacyIds, ' (forms already carrying a different legacy id: ', @legacyIdDiffers,
               '; extra legacy rows mapping to an already-taken form: ', @extraLegacyRows, ')',
               '; legacy schedule id: ', @legacySchedules, '; year: ', @years, '; part: ', @parts,
               '; result status: ', @resultStatus, '; division: ', @divisions,
               '; back paper flagged: ', @backs, '; withheld flagged: ', @withhelds,
               '; SGPA: ', @sgpas, '; fee: ', @fees, '; attendance: ', @attendances,
               '; registration date: ', @regDates, '; remarks: ', @remarks,
               '; forms whose AcademicYearId differs from the legacy year (left as is): ', @yearDiffers,
               '; legacy forms confirmed in FWUEMIS, confirmation deferred to after Phase 5: ', @confirmedDeferred));

IF OBJECT_ID('tempdb..#src') IS NOT NULL DROP TABLE #src;
COMMIT;

SELECT 'ExamRegistrations links and legacy fields' AS What, @mappedForms AS MappedForms, @formsTouched AS FormsTouched,
       @students AS StudentsLinked, @studentMissing AS LegacyStudentMissing, @programs AS ProgramSet,
       @legacyIds AS LegacyFormIdSet, @legacyIdDiffers AS LegacyFormIdDiffers, @extraLegacyRows AS ExtraLegacyRowsOnTakenForms,
       @legacySchedules AS LegacyScheduleId, @years AS LegacyYear, @parts AS LegacyPart, @resultStatus AS ResultStatus,
       @divisions AS Division, @backs AS BackFlagged, @withhelds AS WithheldFlagged, @sgpas AS Sgpa, @fees AS Fee,
       @attendances AS Attendance, @regDates AS RegistrationDate, @remarks AS Remarks,
       @yearDiffers AS AcademicYearDiffers, @confirmedDeferred AS ConfirmationDeferred,
       (SELECT COUNT(*) FROM dbo.ExamRegistrations WHERE IsActive = 1 AND StudentRegistrationId IS NULL) AS ActiveFormsStillWithoutStudent;
