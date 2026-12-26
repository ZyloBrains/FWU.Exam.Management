-- Phase 6, step 6.5: the FWUEMIS marks correction log. One completed RetotalRequests row per
-- ExamSubjectAndMarksCorrection (248 rows, September 2023 to October 2026), so the office's
-- corrections to published marks stay on record where the application keeps its own: since
-- 24 December 2026 an approved re-total writes the marks and recomputes the result, and the
-- request row is the audit trail (the G1-G3-retotal-portal-fees write-up (removed from the repo 27 Dec 2026; in git history)).
-- Reads:  legacy.ExamSubjectAndMarksCorrection, legacy.ExamSubjectAndMarksRegistration,
--         legacy.[User], legacy.MarksMap, dbo.ExamSubjectResults, dbo.ExamRegistrations.
-- Writes: dbo.RetotalRequests (inserts only), legacy.MarksCorrectionMap, legacy.ImportRun.
-- Never:  changes a mark or a grade. The imported marks rows (Phase 5) already carry the values
--         FWUEMIS held after its corrections, so the request records history and applies nothing.
-- Re-run: a legacy correction already in the map is skipped, so the second run inserts nothing.
--
-- How a row is resolved
--   Marks row:  legacy.MarksMap (ExamSubjectAndMarksRegistrationID -> ExamSubjectResults.Id); the
--               form and student come from that row. A correction whose marks row is not mapped,
--               or whose form has no student link, cannot be placed and is skipped.
--   Office:     the marks row's TenantId.
--   Status:     Completed (5): FWUEMIS applied the correction when it was saved.
--   Marks:      the correction's base columns (ObtainedMarks, InternalMarks, PracticalMarks,
--               GradeLetter) hold the values before the correction and the *New columns the values
--               after it (verified against the current FWUEMIS marks row: 190 of 193 corrected
--               theory marks equal the row's mark today). The request keeps the theory pair in
--               OriginalObtainedMarks and RetotalledObtainedMarks (the retotalled value falls back
--               to the original when the correction changed another component), the grade before
--               in OriginalGradeLetter and the grade as the marks row stands today in
--               RetotalledGradeLetter, and every component change in AdminRemarks.
--   Dates:      RequestedDate and ReviewedDate are the correction's CreatedDate (VerifiedDate where
--               FWUEMIS has one; it never does). Reviewed by the FWUEMIS user who saved it.
--   Fee:        none; FWUEMIS corrections were office actions, not student requests.
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
IF OBJECT_ID('tempdb..#corr') IS NOT NULL DROP TABLE #corr;

IF OBJECT_ID('legacy.ImportRun') IS NULL
    CREATE TABLE legacy.ImportRun (
        RunId int IDENTITY(1,1) PRIMARY KEY,
        Phase nvarchar(20) NOT NULL,
        Script nvarchar(100) NOT NULL,
        StartedAt datetime2 NOT NULL,
        FinishedAt datetime2 NULL,
        RowsAffected int NULL,
        Notes nvarchar(max) NULL);

IF OBJECT_ID('legacy.MarksCorrectionMap') IS NULL
    CREATE TABLE legacy.MarksCorrectionMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NOT NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());

IF OBJECT_ID('legacy.MarksMap') IS NULL
    THROW 50000, N'legacy.MarksMap is missing: run Phase 5 (05a to 05c) first.', 1;
IF OBJECT_ID('legacy.ExamSubjectAndMarksCorrection') IS NULL
    THROW 50000, N'legacy.ExamSubjectAndMarksCorrection is missing: run Load-LegacyStaging.ps1 first.', 1;

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt) VALUES ('6', '06c_MarksCorrections', @started);
DECLARE @runId int = SCOPE_IDENTITY();

-- ---------------------------------------------------------------------------
-- 1. Resolve every correction that is not imported yet.
-- ---------------------------------------------------------------------------
SELECT c.ExamSubjectAndMarksCorrectionID AS LegacyId,
       r.Id AS ExamSubjectResultId, r.TenantId, e.Id AS ExamRegistrationId, e.StudentRegistrationId,
       c.CreatedDate,
       NULLIF(LTRIM(RTRIM(c.Remarks)), '') AS Remarks,
       NULLIF(LTRIM(RTRIM(c.GradeLetter)), N'') AS GradeBefore,
       NULLIF(LTRIM(RTRIM(lr.GradeLetter)), N'') AS GradeNow,
       r.GradeLetter AS AppGradeNow,
       NULLIF(LTRIM(RTRIM(c.ObtainedMarks)), N'') AS TheoryBefore,
       NULLIF(LTRIM(RTRIM(c.ObtainedMarksNew)), N'') AS TheoryAfter,
       NULLIF(LTRIM(RTRIM(c.InternalMarks)), N'') AS InternalBefore,
       NULLIF(LTRIM(RTRIM(c.InternalMarksNew)), N'') AS InternalAfter,
       NULLIF(LTRIM(RTRIM(c.PracticalMarks)), N'') AS PracticalBefore,
       NULLIF(LTRIM(RTRIM(c.PracticalMarksNew)), N'') AS PracticalAfter,
       NULLIF(LTRIM(RTRIM(c.EntryMarks)), N'') AS EntryMarks,
       NULLIF(LTRIM(RTRIM(c.GradePoint)), N'') AS GradePointBefore,
       COALESCE(LTRIM(RTRIM(u.UserName)), CONCAT(N'FWUEMIS user ', c.CreatedBy)) AS CreatedByUsername,
       CASE WHEN c.VerifiedBy IS NULL THEN NULL ELSE COALESCE(LTRIM(RTRIM(v.UserName)), CONCAT(N'FWUEMIS user ', c.VerifiedBy)) END AS VerifiedByUsername,
       c.VerifiedDate,
       ISNULL(c.IsActive, 1) AS IsActive,
       CASE WHEN m.NewId IS NULL THEN N'marks row not mapped'
            WHEN r.Id IS NULL THEN N'marks row missing in the application'
            WHEN e.Id IS NULL THEN N'form missing in the application'
            WHEN e.StudentRegistrationId IS NULL THEN N'form has no student link'
            END AS SkipReason
INTO #corr
FROM legacy.ExamSubjectAndMarksCorrection c
LEFT JOIN legacy.ExamSubjectAndMarksRegistration lr ON lr.ExamSubjectAndMarksRegistrationID = c.ExamSubjectAndMarksRegistrationID
LEFT JOIN legacy.MarksMap m ON m.LegacyId = c.ExamSubjectAndMarksRegistrationID
LEFT JOIN dbo.ExamSubjectResults r ON r.Id = m.NewId
LEFT JOIN dbo.ExamRegistrations e ON e.Id = r.ExamRegistrationId
LEFT JOIN legacy.[User] u ON u.UserID = c.CreatedBy
LEFT JOIN legacy.[User] v ON v.UserID = c.VerifiedBy
WHERE NOT EXISTS (SELECT 1 FROM legacy.MarksCorrectionMap x WHERE x.LegacyId = c.ExamSubjectAndMarksCorrectionID);

-- ---------------------------------------------------------------------------
-- 2. Insert, and record every new row in the map (MERGE so the OUTPUT can name the legacy id).
-- ---------------------------------------------------------------------------
DECLARE @map TABLE (LegacyId int NOT NULL, NewId int NOT NULL);

MERGE INTO dbo.RetotalRequests AS t
USING (SELECT * FROM #corr WHERE SkipReason IS NULL) AS s ON 1 = 0
WHEN NOT MATCHED THEN
    INSERT (TenantId, ExamSubjectResultId, StudentRegistrationId, ExamRegistrationId, RequestedDate, Reason, Status,
            OriginalGradeLetter, OriginalObtainedMarks, RetotalledGradeLetter, RetotalledObtainedMarks,
            ReviewedByUsername, ReviewedDate, AdminRemarks, FeeAmount, FeePaid, IsActive)
    VALUES (s.TenantId, s.ExamSubjectResultId, s.StudentRegistrationId, s.ExamRegistrationId, s.CreatedDate,
            CONCAT(N'FWUEMIS marks correction', CASE WHEN s.Remarks IS NULL THEN N'' ELSE N': ' + s.Remarks END),
            5,
            s.GradeBefore,
            TRY_CONVERT(real, s.TheoryBefore),
            COALESCE(s.GradeNow, s.AppGradeNow),
            COALESCE(TRY_CONVERT(real, s.TheoryAfter), TRY_CONVERT(real, s.TheoryBefore)),
            LEFT(s.CreatedByUsername, 100),
            COALESCE(s.VerifiedDate, s.CreatedDate),
            CONCAT_WS(N'; ',
                CONCAT(N'FWUEMIS correction #', s.LegacyId, N' saved by ', s.CreatedByUsername, N' on ', CONVERT(nvarchar(10), s.CreatedDate, 120)),
                CASE WHEN s.TheoryAfter IS NOT NULL THEN CONCAT(N'theory ', ISNULL(s.TheoryBefore, N'-'), N' -> ', s.TheoryAfter) END,
                CASE WHEN s.InternalAfter IS NOT NULL THEN CONCAT(N'internal ', ISNULL(s.InternalBefore, N'-'), N' -> ', s.InternalAfter) END,
                CASE WHEN s.PracticalAfter IS NOT NULL THEN CONCAT(N'practical ', ISNULL(s.PracticalBefore, N'-'), N' -> ', s.PracticalAfter) END,
                CASE WHEN s.GradeBefore IS NOT NULL OR s.GradeNow IS NOT NULL THEN CONCAT(N'grade ', ISNULL(s.GradeBefore, N'-'), N' -> ', ISNULL(s.GradeNow, N'-'), N' (as the marks row stands now)') END,
                CASE WHEN s.GradePointBefore IS NOT NULL THEN CONCAT(N'grade point before ', s.GradePointBefore) END,
                CASE WHEN s.EntryMarks IS NOT NULL THEN CONCAT(N'entry marks ', s.EntryMarks) END,
                CASE WHEN s.VerifiedByUsername IS NOT NULL THEN CONCAT(N'verified by ', s.VerifiedByUsername) END,
                N'imported from FWUEMIS; the marks were already corrected there and are not changed by this request'),
            NULL, 0, s.IsActive)
OUTPUT s.LegacyId, inserted.Id INTO @map (LegacyId, NewId);
DECLARE @inserted int = @@ROWCOUNT;

INSERT INTO legacy.MarksCorrectionMap (LegacyId, NewId, MatchedBy, RunId)
SELECT m.LegacyId, m.NewId, N'inserted', @runId FROM @map m;

-- ---------------------------------------------------------------------------
-- 3. Counts.
-- ---------------------------------------------------------------------------
DECLARE @theory int = (SELECT COUNT(*) FROM #corr WHERE SkipReason IS NULL AND TheoryAfter IS NOT NULL);
DECLARE @internal int = (SELECT COUNT(*) FROM #corr WHERE SkipReason IS NULL AND InternalAfter IS NOT NULL);
DECLARE @practical int = (SELECT COUNT(*) FROM #corr WHERE SkipReason IS NULL AND PracticalAfter IS NOT NULL);
DECLARE @theoryMatchesNow int = (SELECT COUNT(*) FROM #corr c JOIN legacy.ExamSubjectAndMarksCorrection lc ON lc.ExamSubjectAndMarksCorrectionID = c.LegacyId
                                 JOIN legacy.ExamSubjectAndMarksRegistration lr ON lr.ExamSubjectAndMarksRegistrationID = lc.ExamSubjectAndMarksRegistrationID
                                 WHERE c.SkipReason IS NULL AND c.TheoryAfter IS NOT NULL AND LTRIM(RTRIM(lr.ObtainedMarks)) = c.TheoryAfter);
DECLARE @inactive int = (SELECT COUNT(*) FROM #corr WHERE SkipReason IS NULL AND IsActive = 0);
DECLARE @noUser int = (SELECT COUNT(*) FROM #corr WHERE SkipReason IS NULL AND CreatedByUsername LIKE N'FWUEMIS user %');
DECLARE @skipped int = (SELECT COUNT(*) FROM #corr WHERE SkipReason IS NOT NULL);
DECLARE @skipReasons nvarchar(max) = (SELECT STRING_AGG(CONCAT(SkipReason, N' ', n), N', ') FROM (SELECT SkipReason, COUNT(*) AS n FROM #corr WHERE SkipReason IS NOT NULL GROUP BY SkipReason) x);
DECLARE @unmapped int = (SELECT COUNT(*) FROM legacy.ExamSubjectAndMarksCorrection c WHERE NOT EXISTS (SELECT 1 FROM legacy.MarksCorrectionMap m WHERE m.LegacyId = c.ExamSubjectAndMarksCorrectionID));

UPDATE legacy.ImportRun SET FinishedAt = SYSUTCDATETIME(), RowsAffected = @inserted,
       Notes = CONCAT('Corrections inserted as completed retotal requests: ', @inserted,
                      ' (theory corrected: ', @theory, ', of which equal to the FWUEMIS mark today: ', @theoryMatchesNow,
                      '; internal corrected: ', @internal, '; practical corrected: ', @practical, ')',
                      '; inactive in FWUEMIS: ', @inactive, '; saved by a user FWUEMIS has no row for: ', @noUser,
                      '; skipped: ', @skipped, CASE WHEN @skipReasons IS NULL THEN '' ELSE ' (' + @skipReasons + ')' END,
                      '; legacy corrections still unmapped: ', @unmapped)
WHERE RunId = @runId;

IF OBJECT_ID('tempdb..#corr') IS NOT NULL DROP TABLE #corr;
COMMIT;

SELECT 'Marks corrections' AS What, @inserted AS InsertedThisRun, @theory AS TheoryCorrected, @theoryMatchesNow AS TheoryEqualsRowToday,
       @internal AS InternalCorrected, @practical AS PracticalCorrected, @inactive AS InactiveInFwuemis,
       @skipped AS Skipped, @unmapped AS LegacyStillUnmapped,
       (SELECT COUNT(*) FROM dbo.RetotalRequests) AS RetotalRequestRows, (SELECT COUNT(*) FROM legacy.MarksCorrectionMap) AS MapRows;
