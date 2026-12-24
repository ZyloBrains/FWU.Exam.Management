-- Phase 5, step 5.6: the grading scheme on the imported subject result rows. 05b and 05c stamp
-- GradingSchemeId from GradingSchemePrograms as they insert; on a database that received the FWU
-- schemes afterwards (production got them on 24 December 2026, after the Phase 5 import) the
-- imported rows carry NULL. This fills them the same way: the scheme assigned to the schedule's
-- program for the schedule's academic year, else the program-wide assignment. Marks entry pins
-- the scheme on every row it saves; this makes the imported rows match.
-- Reads:  dbo.ExamSubjectResults, dbo.ExamRegistrations, dbo.ExamSchedules, dbo.SemesterInstances,
--         dbo.GradingSchemePrograms.
-- Writes: dbo.ExamSubjectResults.GradingSchemeId where NULL on rows the import created or tied
--         (LegacyExamSubjectMarksId set), legacy.ImportRun.
-- Never:  changes a scheme already on a row; touches rows the import did not map; touches a form
--         whose result is confirmed; deletes anything.
-- Re-run: a row with a scheme is skipped, so the second run changes nothing.
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();

UPDATE r SET r.GradingSchemeId = x.SchemeId
FROM dbo.ExamSubjectResults r
JOIN dbo.ExamRegistrations e ON e.Id = r.ExamRegistrationId
JOIN dbo.ExamSchedules s ON s.Id = e.ExamScheduleId
JOIN dbo.SemesterInstances si ON si.Id = s.SemesterInstanceId
CROSS APPLY (SELECT TOP 1 g.GradingSchemeId AS SchemeId
             FROM dbo.GradingSchemePrograms g
             WHERE g.ProgramId = s.ProgramId AND g.IsActive = 1
               AND (g.AcademicYearId IS NULL OR g.AcademicYearId = si.AcademicYearId)
             ORDER BY CASE WHEN g.AcademicYearId IS NULL THEN 1 ELSE 0 END, g.GradingSchemeId DESC) x
WHERE r.LegacyExamSubjectMarksId IS NOT NULL AND r.GradingSchemeId IS NULL AND e.IsResultConfirmed = 0;
DECLARE @stamped int = @@ROWCOUNT;
DECLARE @stillNull int = (SELECT COUNT(*) FROM dbo.ExamSubjectResults WHERE LegacyExamSubjectMarksId IS NOT NULL AND GradingSchemeId IS NULL);

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('5', '05f_StampGradingSchemes', @started, SYSUTCDATETIME(), @stamped,
        CONCAT('Imported result rows given their grading scheme: ', @stamped, '; imported rows still without one (program and year have no assignment): ', @stillNull));
COMMIT;
SELECT 'Grading scheme on imported rows' AS What, @stamped AS Stamped, @stillNull AS StillWithoutScheme;
