-- Phase 5, step 5.5: two repairs that let publishing see the imported marks.
-- (1) The placeholder forms the first FWUEMIS import created carry workflow Status 0 (no such
--     value) or 1 (Pending). Publishing, the comparison and the result backfill read only
--     cleared forms (CollegeVerified 2, AdminVerified 3, Registered 4), so 82,373 legacy forms
--     with marks would stay invisible. FWUEMIS has no verification flag at all (IsVerifiedByCollege
--     is NULL on every row) and every form there was accepted by the office, so a legacy-mapped
--     active form in Status 0 or 1 becomes Registered (4), the value the workbook forms carry.
-- (2) The P1 migration gave every existing subject result MarkStatus Normal, including rows whose
--     grade letter is a token (Abs, Exp, NQ, WH) with no theory mark. Such a row is given the
--     token's status on the theory component and overall, so grading and publishing treat it as
--     the token says instead of as a blank.
-- Reads:  dbo.ExamRegistrations, dbo.ExamSubjectResults.
-- Writes: dbo.ExamRegistrations.Status (0 or 1 -> 4 on legacy-mapped active forms only),
--         dbo.ExamSubjectResults.TheoryMarkStatus and MarkStatus (Normal -> the token's status
--         where GradeLetter is a token, the theory mark is NULL and every component status is
--         Normal), legacy.ImportRun.
-- Never:  touches a form made in the application (LegacyExamRegistrationId NULL), a form in any
--         other status, a result row with a numeric theory mark, a row with any status already set,
--         or a confirmed form; deletes nothing.
-- Re-run: both updates have nothing left to do on a second run.
-- Run in the application database after 04d (legacy ids on the forms) and before 05f (the
-- comparison and backfill).
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();

UPDATE e SET e.Status = 4
FROM dbo.ExamRegistrations e
WHERE e.IsActive = 1 AND e.LegacyExamRegistrationId IS NOT NULL AND e.Status IN (0, 1) AND e.IsResultConfirmed = 0;
DECLARE @forms int = @@ROWCOUNT;

UPDATE r SET
    r.TheoryMarkStatus = t.Status,
    r.MarkStatus = t.Status
FROM dbo.ExamSubjectResults r
CROSS APPLY (SELECT CASE UPPER(LTRIM(RTRIM(r.GradeLetter)))
                        WHEN 'ABS' THEN 1 WHEN 'AB' THEN 1 WHEN 'EXP' THEN 2 WHEN 'NQ' THEN 3 WHEN 'WH' THEN 4 END AS Status) t
JOIN dbo.ExamRegistrations e ON e.Id = r.ExamRegistrationId
WHERE t.Status IS NOT NULL
  AND r.ObtainedMarksTheory IS NULL
  AND r.TheoryMarkStatus = 0 AND r.PracticalMarkStatus = 0 AND r.InternalMarkStatus = 0 AND r.MarkStatus = 0
  AND e.IsResultConfirmed = 0;
DECLARE @rows int = @@ROWCOUNT;

DECLARE @stillPending int = (SELECT COUNT(*) FROM dbo.ExamRegistrations WHERE IsActive = 1 AND LegacyExamRegistrationId IS NOT NULL AND Status IN (0, 1));
DECLARE @tokenNormal int = (SELECT COUNT(*) FROM dbo.ExamSubjectResults r WHERE r.IsActive = 1 AND r.MarkStatus = 0 AND UPPER(LTRIM(RTRIM(r.GradeLetter))) IN ('ABS','AB','EXP','NQ','WH'));

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('5', '05e_LegacyFormStatusAndTokenStatuses', @started, SYSUTCDATETIME(), @forms + @rows,
        CONCAT('Legacy forms set to Registered: ', @forms, '; legacy forms still in status 0 or 1 (confirmed): ', @stillPending,
               '; result rows given the status of their token grade: ', @rows, '; token-graded rows still Normal (numeric mark or another status present): ', @tokenNormal));
COMMIT;

SELECT 'Legacy form status and token statuses' AS What, @forms AS FormsSetRegistered, @stillPending AS FormsStillPending,
       @rows AS RowsGivenTokenStatus, @tokenNormal AS TokenRowsStillNormal;
