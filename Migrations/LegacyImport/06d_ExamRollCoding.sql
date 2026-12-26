-- Phase 6, step 6.4: the anonymised-marking register. One ExamRollCodings row per FWUEMIS
-- ExamRollNoCoding row: the code number written on an answer sheet in place of the symbol, the
-- mark the examiner gave against the code, the symbol the office decoded it to, and the form and
-- marks row that symbol resolves to.
-- Reads:  legacy.ExamRollNoCoding, legacy.SubjectDetail, legacy.ExamRegistration,
--         legacy.StudentAdmission, legacy.ExamSubjectAndMarksRegistration, legacy.[User],
--         legacy.SubjectDetailMap, legacy.ExamRegistrationMap, legacy.MarksMap, legacy.AcademicYearMap,
--         dbo.ExamRegistrations, dbo.ExamSubjectResults, dbo.SubjectOfferings, dbo.ExamRollCodings.
-- Writes: dbo.ExamRollCodings (inserts only), legacy.ExamRollNoCodingMap, legacy.ImportRun.
-- Never:  updates or deletes a coding row; touches forms, marks or subjects.
-- Re-run: a legacy row already in the map, or already carried by a row's LegacyExamRollNoCodingId,
--         is skipped, so the second run inserts nothing.
--
-- How a row is resolved
--   Subject:   SubjectDetailID through legacy.SubjectDetailMap to the offering; when the decoded
--              symbol leads to a marks row, that row's offering is used instead, so the coding row
--              and the result row agree (Engineering results sit on other offerings than the map).
--   Form:      the way FWUEMIS's own views do it, without the exam type: the decoded symbol among
--              the forms of the same FWUEMIS academic year, year and part whose admission is in the
--              subject's program. A form of the same exam type wins over one of another type (the
--              office coded 11,868 sheets as Regular whose forms are Partial), an active form over an
--              inactive one. The form's map row gives the application form; the marks row of that
--              form for the subject, through legacy.MarksMap, gives the application result row.
--   Office:    the form's tenant; without a form, the offering's.
--   Year:      legacy.AcademicYearMap for that tenant. Exam type ids are the same in both systems.
--   Marks:     EntryMark is the mark as entered, OM the mark scaled to the subject's theory full
--              marks (45,883 sheets out of 100 scaled to 60); both kept, as decimals.
--   Users:     CreatedBy (coded by) and CreatedByTab1 (mark entered by) through legacy.[User].
--   Skipped:   a subject with no offering, or an academic year with no map row for the office.
--              A row with no decoded symbol, or a symbol no form carries, is still imported: the
--              code and mark are the register; the form and result links stay empty.
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
IF OBJECT_ID('tempdb..#src') IS NOT NULL DROP TABLE #src;
IF OBJECT_ID('tempdb..#sym') IS NOT NULL DROP TABLE #sym;
IF OBJECT_ID('tempdb..#forms') IS NOT NULL DROP TABLE #forms;
IF OBJECT_ID('tempdb..#rc') IS NOT NULL DROP TABLE #rc;

IF OBJECT_ID('legacy.ImportRun') IS NULL
    CREATE TABLE legacy.ImportRun (
        RunId int IDENTITY(1,1) PRIMARY KEY,
        Phase nvarchar(20) NOT NULL,
        Script nvarchar(100) NOT NULL,
        StartedAt datetime2 NOT NULL,
        FinishedAt datetime2 NULL,
        RowsAffected int NULL,
        Notes nvarchar(max) NULL);

IF OBJECT_ID('legacy.ExamRollNoCodingMap') IS NULL
BEGIN
    CREATE TABLE legacy.ExamRollNoCodingMap (LegacyId int NOT NULL CONSTRAINT PK_legacy_ExamRollNoCodingMap PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NULL, RunId int NULL,
        CreatedAt datetime2 NOT NULL CONSTRAINT DF_legacy_ExamRollNoCodingMap_CreatedAt DEFAULT SYSUTCDATETIME());
    CREATE INDEX IX_legacy_ExamRollNoCodingMap_NewId ON legacy.ExamRollNoCodingMap (NewId);
END;

IF OBJECT_ID('legacy.ExamRollNoCoding') IS NULL
    THROW 50000, N'legacy.ExamRollNoCoding is missing: load the staging tables first (Load-LegacyStaging.ps1).', 1;
IF OBJECT_ID('legacy.SubjectDetailMap') IS NULL OR OBJECT_ID('legacy.ExamRegistrationMap') IS NULL OR OBJECT_ID('legacy.MarksMap') IS NULL OR OBJECT_ID('legacy.AcademicYearMap') IS NULL
    THROW 50000, N'The subject, form, marks or academic year map is missing: run 00, Phase 4 and 05a first.', 1;
IF OBJECT_ID('dbo.ExamRollCodings') IS NULL
    THROW 50000, N'dbo.ExamRollCodings is missing: apply migration 20261226091926_AddExamRollCodings first.', 1;

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt) VALUES ('6', '06d_ExamRollCoding', @started);
DECLARE @runId int = SCOPE_IDENTITY();

-- ---------------------------------------------------------------------------
-- 1. Every legacy row not imported yet, with its subject's program and offering.
-- ---------------------------------------------------------------------------
SELECT c.ExamRollNoCodingID, c.AcademicYearID, c.Year, c.Part, c.ExamTypeID, c.SubjectDetailID,
       c.CodeRollNo, TRY_CONVERT(int, NULLIF(LTRIM(RTRIM(c.DcodeRollNo)), '')) AS DecodedSym,
       NULLIF(LTRIM(RTRIM(c.DcodeRollNo)), '') AS DecodedSymText,
       TRY_CONVERT(decimal(6,2), NULLIF(LTRIM(RTRIM(c.EntryMark)), '')) AS EnteredMark,
       TRY_CONVERT(decimal(6,2), NULLIF(LTRIM(RTRIM(c.OM)), '')) AS ObtainedMark,
       ISNULL(c.IsVerified, 0) AS IsVerified,
       c.CreatedBy, c.CreatedDate, c.CreatedByTab1, c.CreatedDateTab1,
       sd.ProgramID AS LegacyProgramId, sm.NewId AS OfferingFromSubject
INTO #src
FROM legacy.ExamRollNoCoding c
LEFT JOIN legacy.SubjectDetail sd ON sd.SubjectDetailID = c.SubjectDetailID
LEFT JOIN legacy.SubjectDetailMap sm ON sm.LegacyId = c.SubjectDetailID
WHERE NOT EXISTS (SELECT 1 FROM legacy.ExamRollNoCodingMap m WHERE m.LegacyId = c.ExamRollNoCodingID)
  AND NOT EXISTS (SELECT 1 FROM dbo.ExamRollCodings x WHERE x.LegacyExamRollNoCodingId = c.ExamRollNoCodingID);
CREATE UNIQUE CLUSTERED INDEX IX_src ON #src (ExamRollNoCodingID);

-- ---------------------------------------------------------------------------
-- 2. The form the decoded symbol belongs to: same academic year, year and part, the subject's
--    program; the same exam type first, then an active form, then the lowest id.
-- ---------------------------------------------------------------------------
SELECT er.ExamRegistrationID, er.AcademicYearID, er.Year, er.Part, er.ExamTypeID, er.IsActive, sa.ProgramID,
       TRY_CONVERT(int, LTRIM(RTRIM(er.ExamRollNo))) AS Sym
INTO #sym
FROM legacy.ExamRegistration er
JOIN legacy.StudentAdmission sa ON sa.StudentAdmissionID = er.StudentAdmissionID
WHERE TRY_CONVERT(int, LTRIM(RTRIM(er.ExamRollNo))) IS NOT NULL;
CREATE CLUSTERED INDEX IX_sym ON #sym (AcademicYearID, Year, Part, Sym, ProgramID);

SELECT s.ExamRollNoCodingID, f.ExamRegistrationID, f.ExamTypeID,
       ROW_NUMBER() OVER (PARTITION BY s.ExamRollNoCodingID
                          ORDER BY CASE WHEN f.ExamTypeID = s.ExamTypeID THEN 0 ELSE 1 END, f.IsActive DESC, f.ExamRegistrationID) AS rn,
       COUNT(*) OVER (PARTITION BY s.ExamRollNoCodingID) AS Candidates
INTO #forms
FROM #src s
JOIN #sym f ON f.AcademicYearID = s.AcademicYearID AND f.Year = s.Year AND f.Part = s.Part
           AND f.Sym = s.DecodedSym AND f.ProgramID = s.LegacyProgramId
WHERE s.DecodedSym IS NOT NULL;
CREATE UNIQUE CLUSTERED INDEX IX_forms ON #forms (ExamRollNoCodingID, rn);

-- ---------------------------------------------------------------------------
-- 3. Resolve the application ids.
-- ---------------------------------------------------------------------------
SELECT s.*,
       f.ExamRegistrationID AS LegacyFormId, f.ExamTypeID AS FormExamTypeId, ISNULL(f.Candidates, 0) AS Candidates,
       rm.NewId AS ExamRegistrationId,
       mk.LegacyMarksId, mm.NewId AS ExamSubjectResultId,
       r.SubjectOfferingId AS OfferingFromResult, r.ObtainedMarksTheory AS ResultTheoryMark,
       COALESCE(r.SubjectOfferingId, s.OfferingFromSubject) AS SubjectOfferingId,
       COALESCE(r.ExamScheduleId, fr.ExamScheduleId) AS ExamScheduleId,
       COALESCE(fr.TenantId, o.TenantId) AS TenantId,
       CAST(NULL AS int) AS NewAcademicYearId,
       COALESCE(NULLIF(LTRIM(RTRIM(u.UserName)), ''), CONCAT('FWUEMIS user ', s.CreatedBy)) AS CodedByUsername,
       CASE WHEN s.CreatedByTab1 IS NOT NULL THEN COALESCE(NULLIF(LTRIM(RTRIM(u1.UserName)), ''), CONCAT('FWUEMIS user ', s.CreatedByTab1)) END AS MarkEnteredByUsername,
       CASE WHEN f.ExamRegistrationID IS NULL THEN N'no form'
            WHEN f.ExamTypeID = s.ExamTypeID THEN N'form, same exam type'
            ELSE N'form, other exam type' END AS MatchedBy,
       CAST(NULL AS nvarchar(50)) AS SkipReason
INTO #rc
FROM #src s
LEFT JOIN #forms f ON f.ExamRollNoCodingID = s.ExamRollNoCodingID AND f.rn = 1
LEFT JOIN legacy.ExamRegistrationMap rm ON rm.LegacyId = f.ExamRegistrationID
LEFT JOIN dbo.ExamRegistrations fr ON fr.Id = rm.NewId
OUTER APPLY (SELECT TOP 1 m.ExamSubjectAndMarksRegistrationID AS LegacyMarksId
             FROM legacy.ExamSubjectAndMarksRegistration m
             WHERE m.ExamRegistrationID = f.ExamRegistrationID AND m.SubjectDetailID = s.SubjectDetailID
             ORDER BY m.IsActive DESC, m.ExamSubjectAndMarksRegistrationID) mk
LEFT JOIN legacy.MarksMap mm ON mm.LegacyId = mk.LegacyMarksId
LEFT JOIN dbo.ExamSubjectResults r ON r.Id = mm.NewId
LEFT JOIN dbo.SubjectOfferings o ON o.Id = s.OfferingFromSubject
LEFT JOIN legacy.[User] u ON u.UserID = s.CreatedBy
LEFT JOIN legacy.[User] u1 ON u1.UserID = s.CreatedByTab1;

UPDATE x SET NewAcademicYearId = ay.NewId
FROM #rc x JOIN legacy.AcademicYearMap ay ON ay.LegacyId = x.AcademicYearID AND ay.TenantId = x.TenantId;

UPDATE #rc SET SkipReason = CASE WHEN SubjectOfferingId IS NULL OR TenantId IS NULL THEN N'subject not mapped'
                                 WHEN NewAcademicYearId IS NULL THEN N'academic year not mapped' END;

-- ---------------------------------------------------------------------------
-- 4. Insert, and record every new row in the map.
-- ---------------------------------------------------------------------------
DECLARE @map TABLE (LegacyId int NOT NULL, NewId int NOT NULL);

INSERT INTO dbo.ExamRollCodings
    (TenantId, AcademicYearId, ExamTypeId, SubjectOfferingId, ExamScheduleId, CodeRollNumber, DecodedSymbolNumber,
     ExamRegistrationId, ExamSubjectResultId, EnteredMark, ObtainedMark, IsVerified,
     CodedByUsername, CodedDate, MarkEnteredByUsername, MarkEnteredDate, LegacyYear, LegacyPart, LegacyExamRollNoCodingId)
OUTPUT inserted.LegacyExamRollNoCodingId, inserted.Id INTO @map (LegacyId, NewId)
SELECT x.TenantId, x.NewAcademicYearId, x.ExamTypeID, x.SubjectOfferingId, x.ExamScheduleId, x.CodeRollNo, LEFT(x.DecodedSymText, 20),
       x.ExamRegistrationId, x.ExamSubjectResultId, x.EnteredMark, x.ObtainedMark, x.IsVerified,
       LEFT(x.CodedByUsername, 100), x.CreatedDate, LEFT(x.MarkEnteredByUsername, 100), x.CreatedDateTab1, LEFT(x.Year, 5), LEFT(x.Part, 5), x.ExamRollNoCodingID
FROM #rc x
WHERE x.SkipReason IS NULL
ORDER BY x.ExamRollNoCodingID;
DECLARE @inserted int = @@ROWCOUNT;

INSERT INTO legacy.ExamRollNoCodingMap (LegacyId, NewId, MatchedBy, RunId)
SELECT m.LegacyId, m.NewId, x.MatchedBy, @runId
FROM @map m JOIN #rc x ON x.ExamRollNoCodingID = m.LegacyId;

-- ---------------------------------------------------------------------------
-- 5. Counts.
-- ---------------------------------------------------------------------------
DECLARE @sameType int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND MatchedBy = N'form, same exam type');
DECLARE @otherType int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND MatchedBy = N'form, other exam type');
DECLARE @noForm int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND MatchedBy = N'no form');
DECLARE @noSymbol int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND DecodedSym IS NULL);
DECLARE @formUnmapped int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND LegacyFormId IS NOT NULL AND ExamRegistrationId IS NULL);
DECLARE @withResult int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND ExamSubjectResultId IS NOT NULL);
DECLARE @formNoMarksRow int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND ExamRegistrationId IS NOT NULL AND LegacyMarksId IS NULL);
DECLARE @marksRowUnmapped int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND LegacyMarksId IS NOT NULL AND ExamSubjectResultId IS NULL);
DECLARE @offeringFromResult int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND OfferingFromResult IS NOT NULL AND OfferingFromResult <> ISNULL(OfferingFromSubject, 0));
DECLARE @markDiffers int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND ObtainedMark IS NOT NULL AND ResultTheoryMark IS NOT NULL AND ObtainedMark <> CAST(ResultTheoryMark AS decimal(6,2)));
DECLARE @scaled int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND EnteredMark IS NOT NULL AND ObtainedMark IS NOT NULL AND EnteredMark <> ObtainedMark);
DECLARE @withMark int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND ObtainedMark IS NOT NULL);
DECLARE @verified int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND IsVerified = 1);
DECLARE @ambiguous int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND Candidates > 1);
DECLARE @noUser int = (SELECT COUNT(*) FROM #rc WHERE SkipReason IS NULL AND (CodedByUsername LIKE N'FWUEMIS user %' OR MarkEnteredByUsername LIKE N'FWUEMIS user %'));
DECLARE @skipSubject int = (SELECT COUNT(*) FROM #rc WHERE SkipReason = N'subject not mapped');
DECLARE @skipYear int = (SELECT COUNT(*) FROM #rc WHERE SkipReason = N'academic year not mapped');
DECLARE @unmapped int = (SELECT COUNT(*) FROM legacy.ExamRollNoCoding c WHERE NOT EXISTS (SELECT 1 FROM legacy.ExamRollNoCodingMap m WHERE m.LegacyId = c.ExamRollNoCodingID));

UPDATE legacy.ImportRun SET FinishedAt = SYSUTCDATETIME(), RowsAffected = @inserted,
       Notes = CONCAT('Coding rows inserted: ', @inserted,
                      ' (form of the same exam type: ', @sameType, '; form of another exam type: ', @otherType, '; no form: ', @noForm,
                      ', of which no decoded symbol: ', @noSymbol, ')',
                      '; linked to a result row: ', @withResult, '; form found but not mapped: ', @formUnmapped,
                      '; form linked but no marks row for the subject: ', @formNoMarksRow, '; marks row found but not mapped: ', @marksRowUnmapped,
                      '; offering taken from the result row where it differs from the subject map: ', @offeringFromResult,
                      '; with a mark: ', @withMark, '; mark scaled (entered differs from obtained): ', @scaled,
                      '; obtained mark differs from the result row''s theory mark: ', @markDiffers,
                      '; verified: ', @verified, '; symbol matched more than one form (same type, then active, then lowest id taken): ', @ambiguous,
                      '; user FWUEMIS has no row for: ', @noUser,
                      '; skipped: subject not mapped ', @skipSubject, ', academic year not mapped ', @skipYear,
                      '; legacy rows still unmapped: ', @unmapped)
WHERE RunId = @runId;

IF OBJECT_ID('tempdb..#src') IS NOT NULL DROP TABLE #src;
IF OBJECT_ID('tempdb..#sym') IS NOT NULL DROP TABLE #sym;
IF OBJECT_ID('tempdb..#forms') IS NOT NULL DROP TABLE #forms;
IF OBJECT_ID('tempdb..#rc') IS NOT NULL DROP TABLE #rc;
COMMIT;

SELECT 'Roll coding' AS What, @inserted AS InsertedThisRun, @sameType AS FormSameType, @otherType AS FormOtherType, @noForm AS NoForm, @noSymbol AS NoSymbol,
       @withResult AS LinkedToResult, @formNoMarksRow AS FormNoMarksRow, @marksRowUnmapped AS MarksRowUnmapped, @offeringFromResult AS OfferingFromResult,
       @scaled AS Scaled, @markDiffers AS MarkDiffersFromResult, @verified AS Verified, @ambiguous AS Ambiguous,
       @skipSubject AS SkippedNoSubject, @skipYear AS SkippedNoYear, @unmapped AS LegacyStillUnmapped,
       (SELECT COUNT(*) FROM dbo.ExamRollCodings) AS ExamRollCodingsRows, (SELECT COUNT(*) FROM legacy.ExamRollNoCodingMap) AS MapRows;
SELECT c.TenantId, c.AcademicYearId, ay.AcademicYearName, c.ExamTypeId, COUNT(*) AS Rows_,
       SUM(CASE WHEN c.ExamSubjectResultId IS NOT NULL THEN 1 ELSE 0 END) AS WithResult,
       SUM(CASE WHEN c.ExamRegistrationId IS NULL THEN 1 ELSE 0 END) AS NoForm,
       SUM(CASE WHEN c.IsVerified = 1 THEN 1 ELSE 0 END) AS Verified
FROM dbo.ExamRollCodings c JOIN dbo.AcademicYears ay ON ay.Id = c.AcademicYearId
GROUP BY c.TenantId, c.AcademicYearId, ay.AcademicYearName, c.ExamTypeId ORDER BY c.TenantId, ay.AcademicYearName, c.ExamTypeId;
