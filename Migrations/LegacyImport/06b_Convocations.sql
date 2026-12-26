-- Phase 6, step 6.3: the convocation (grace) lists. One Convocations row per FWUEMIS GraceList
-- (9 ceremonies, 2018 to 2026) and one ConvocationGraduates row per GraceListDetail (7,846
-- graduates with their grace numbers), linked to the student, the admission and the transcript
-- the Phase 6 certificate import put in the register.
-- Reads:  legacy.GraceList, legacy.GraceListDetail, legacy.StudentAdmission,
--         legacy.StudentRegistrationMap, legacy.StudentAdmissionMap, dbo.StudentRegistrations,
--         dbo.IssuedDocuments, dbo.NepaliDates, dbo.Tenants.
-- Writes: dbo.Convocations and dbo.ConvocationGraduates (inserts only), legacy.ConvocationMap,
--         legacy.GraceListDetailMap, legacy.ImportRun.
-- Never:  updates or deletes a convocation or a graduate; touches students, documents or forms.
-- Re-run: a legacy list already in legacy.ConvocationMap, and a legacy graduate already in
--         legacy.GraceListDetailMap, are skipped, so the second run inserts nothing.
--
-- How a row is resolved
--   Office:      every FWUEMIS list belongs to the Office of the Controller of Examinations
--                (office code OCE, tenant 1): a convocation is the university's ceremony, and the
--                lists hold graduates of both offices (402 of the 7,846 are Engineering students).
--                The graduate rows take the convocation's office, not the student's, so the office
--                that runs the ceremony sees the whole list (roadmap decision 10, to be confirmed).
--   Convocation: Number = GraceListId (1 to 9); Name = the ordinal + ' Convocation' ("Six",
--                "Seven", "Eight" in FWUEMIS become Sixth, Seventh, Eighth); ConvocationDate = the
--                one date the list's rows carry ('January 13, 2018'); the BS date from
--                dbo.NepaliDates where the table has the day (it ends at 2024-04-12, so the 2025
--                and 2026 ceremonies get none). TranscriptsFrom/To stay empty: FWUEMIS did not
--                record the window it built the list from.
--   Graduate:    student = the legacy admission's StudentRegistrationID through
--                legacy.StudentRegistrationMap (as 06a); admission = legacy.StudentAdmissionMap;
--                transcript = the latest IssuedDocuments transcript of that admission (3 graduates
--                have two, 3 have none); program = the transcript's program where there is one,
--                else the admission's (ids are aligned). GraceNumber = the part of GraceNo before
--                the slash (the part after it is always the list number). RegNo, PassYear,
--                PassSymbolNo, Division, DivisionNepali, CGPA (1,965 are percentages, kept as
--                printed), PhdSubjectName and its Nepali text are carried as printed; the name is
--                the student's current name, since the list did not store one.
--   Users:       FWUEMIS kept no author on these rows; AddedByUsername is 'FWUEMIS import'.
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
IF OBJECT_ID('tempdb..#grads') IS NOT NULL DROP TABLE #grads;

IF OBJECT_ID('legacy.ImportRun') IS NULL
    CREATE TABLE legacy.ImportRun (
        RunId int IDENTITY(1,1) PRIMARY KEY,
        Phase nvarchar(20) NOT NULL,
        Script nvarchar(100) NOT NULL,
        StartedAt datetime2 NOT NULL,
        FinishedAt datetime2 NULL,
        RowsAffected int NULL,
        Notes nvarchar(max) NULL);

IF OBJECT_ID('legacy.ConvocationMap') IS NULL
    CREATE TABLE legacy.ConvocationMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NOT NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
IF OBJECT_ID('legacy.GraceListDetailMap') IS NULL
    CREATE TABLE legacy.GraceListDetailMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NOT NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());

IF OBJECT_ID('legacy.StudentRegistrationMap') IS NULL OR OBJECT_ID('legacy.StudentAdmissionMap') IS NULL
    THROW 50000, N'The student maps are missing: run 00, 03a and 03b first.', 1;
IF OBJECT_ID('dbo.Convocations') IS NULL OR OBJECT_ID('dbo.ConvocationGraduates') IS NULL
    THROW 50000, N'dbo.Convocations is missing: apply the AddConvocations migration first.', 1;
IF OBJECT_ID('legacy.GraceList') IS NULL OR OBJECT_ID('legacy.GraceListDetail') IS NULL
    THROW 50000, N'legacy.GraceList is missing: run Load-LegacyStaging.ps1 first.', 1;

DECLARE @tenantId int = (SELECT TOP 1 Id FROM dbo.Tenants WHERE OfficeCode = N'OCE');
IF @tenantId IS NULL SET @tenantId = 1;

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt) VALUES ('6', '06b_Convocations', @started);
DECLARE @runId int = SCOPE_IDENTITY();

-- ---------------------------------------------------------------------------
-- 1. Convocations: one per legacy list not yet mapped.
-- ---------------------------------------------------------------------------
DECLARE @convMap TABLE (LegacyId int NOT NULL, NewId int NOT NULL);

;WITH lists AS (
    SELECT g.GraceListId,
           CASE g.GraceListId
                WHEN 1 THEN N'First' WHEN 2 THEN N'Second' WHEN 3 THEN N'Third' WHEN 4 THEN N'Fourth' WHEN 5 THEN N'Fifth'
                WHEN 6 THEN N'Sixth' WHEN 7 THEN N'Seventh' WHEN 8 THEN N'Eighth' WHEN 9 THEN N'Ninth' WHEN 10 THEN N'Tenth'
                ELSE LTRIM(RTRIM(g.GraceListName)) END AS Ordinal,
           (SELECT MIN(TRY_CONVERT(date, NULLIF(LTRIM(RTRIM(d.ConvocationDate)), N''), 107))
            FROM legacy.GraceListDetail d WHERE d.GraceListId = g.GraceListId) AS ConvocationDate,
           -- The highest grace number FWUEMIS gave out on the list; the application never reissues a number below it.
           ISNULL((SELECT MAX(TRY_CONVERT(int, LEFT(LTRIM(RTRIM(d.GraceNo)), CHARINDEX('/', LTRIM(RTRIM(d.GraceNo)) + '/') - 1)))
                   FROM legacy.GraceListDetail d WHERE d.GraceListId = g.GraceListId), 0) AS LastGraceNumber
    FROM legacy.GraceList g
    WHERE NOT EXISTS (SELECT 1 FROM legacy.ConvocationMap m WHERE m.LegacyId = g.GraceListId)
      AND NOT EXISTS (SELECT 1 FROM dbo.Convocations c WHERE c.LegacyGraceListId = g.GraceListId)
      AND NOT EXISTS (SELECT 1 FROM dbo.Convocations c WHERE c.TenantId = @tenantId AND c.Number = g.GraceListId)
)
INSERT INTO dbo.Convocations (TenantId, Number, Name, ConvocationDate, ConvocationDateBs, TranscriptsFrom, TranscriptsTo,
                              Remarks, LastGraceNumber, IsActive, CreatedDate, CreatedByUsername, LegacyGraceListId)
OUTPUT inserted.LegacyGraceListId, inserted.Id INTO @convMap (LegacyId, NewId)
SELECT @tenantId, l.GraceListId, LEFT(l.Ordinal + N' Convocation', 100), l.ConvocationDate,
       (SELECT TOP 1 n.NepaliDateString FROM dbo.NepaliDates n WHERE CAST(n.GregorianDate AS date) = l.ConvocationDate),
       NULL, NULL,
       N'Imported from FWUEMIS GraceList ' + CAST(l.GraceListId AS nvarchar(10)),
       l.LastGraceNumber, 1, COALESCE(CAST(l.ConvocationDate AS datetime2), @started), N'FWUEMIS import', l.GraceListId
FROM lists l
ORDER BY l.GraceListId;
DECLARE @convInserted int = @@ROWCOUNT;

INSERT INTO legacy.ConvocationMap (LegacyId, NewId, MatchedBy, RunId)
SELECT LegacyId, NewId, N'inserted', @runId FROM @convMap;

-- A list that already had a convocation (by legacy id or by number) is mapped without an insert.
INSERT INTO legacy.ConvocationMap (LegacyId, NewId, MatchedBy, RunId)
SELECT g.GraceListId, c.Id, CASE WHEN c.LegacyGraceListId = g.GraceListId THEN N'legacy id' ELSE N'number' END, @runId
FROM legacy.GraceList g
JOIN dbo.Convocations c ON (c.LegacyGraceListId = g.GraceListId) OR (c.TenantId = @tenantId AND c.Number = g.GraceListId)
WHERE NOT EXISTS (SELECT 1 FROM legacy.ConvocationMap m WHERE m.LegacyId = g.GraceListId);

-- ---------------------------------------------------------------------------
-- 2. Graduates: resolve every legacy row not yet mapped.
-- ---------------------------------------------------------------------------
SELECT d.GraceListDetailId AS LegacyId,
       cm.NewId AS ConvocationId,
       TRY_CONVERT(int, LEFT(LTRIM(RTRIM(d.GraceNo)), CHARINDEX('/', LTRIM(RTRIM(d.GraceNo)) + '/') - 1)) AS GraceNumber,
       sr.Id AS StudentRegistrationId,
       am.NewId AS StudentAdmissionId,
       COALESCE(doc.ProgramId, la.ProgramID) AS ProgramId,
       doc.Id AS IssuedDocumentId,
       LEFT(NULLIF(LTRIM(RTRIM(d.RegNo)), N''), 50) AS RegistrationNumber,
       sr.RegistrationNumber AS CurrentRegistrationNumber,
       LEFT(LTRIM(RTRIM(CONCAT_WS(N' ', sr.FirstName, NULLIF(LTRIM(RTRIM(sr.MiddleName)), N''), sr.LastName))), 200) AS StudentName,
       LEFT(NULLIF(LTRIM(RTRIM(sr.NepaliName)), N''), 200) AS StudentNameNepali,
       LEFT(NULLIF(LTRIM(RTRIM(d.PassYear)), N''), 20) AS PassYear,
       LEFT(NULLIF(LTRIM(RTRIM(d.PassSymbolNo)), N''), 20) AS PassSymbolNumber,
       TRY_CONVERT(decimal(5,2), NULLIF(LTRIM(RTRIM(d.CGPA)), N'')) AS Cgpa,
       CASE WHEN NULLIF(LTRIM(RTRIM(d.CGPA)), N'') IS NOT NULL AND TRY_CONVERT(decimal(5,2), LTRIM(RTRIM(d.CGPA))) IS NULL THEN 1 ELSE 0 END AS CgpaUnparsed,
       LEFT(NULLIF(LTRIM(RTRIM(d.Division)), N''), 100) AS Division,
       LEFT(NULLIF(LTRIM(RTRIM(d.DivisionNepali)), N''), 100) AS DivisionNepali,
       LEFT(NULLIF(LTRIM(RTRIM(d.PhdSubjectName)), N''), 200) AS ThesisSubject,
       LEFT(NULLIF(LTRIM(RTRIM(d.PhdSubjectNameNepali)), N''), 200) AS ThesisSubjectNepali,
       COALESCE(CAST(TRY_CONVERT(date, NULLIF(LTRIM(RTRIM(d.ConvocationDate)), N''), 107) AS datetime2), @started) AS AddedDate,
       CAST(CASE WHEN cm.NewId IS NULL THEN N'list not mapped'
            WHEN la.StudentAdmissionID IS NULL THEN N'admission missing in FWUEMIS'
            WHEN sr.Id IS NULL THEN N'student not mapped'
            WHEN TRY_CONVERT(int, LEFT(LTRIM(RTRIM(d.GraceNo)), CHARINDEX('/', LTRIM(RTRIM(d.GraceNo)) + '/') - 1)) IS NULL THEN N'grace number not numeric'
            END AS nvarchar(50)) AS SkipReason
INTO #grads
FROM legacy.GraceListDetail d
LEFT JOIN legacy.ConvocationMap cm ON cm.LegacyId = d.GraceListId
LEFT JOIN legacy.StudentAdmission la ON la.StudentAdmissionID = d.StudentAdmissionId
LEFT JOIN legacy.StudentRegistrationMap rm ON rm.LegacyId = la.StudentRegistrationID
LEFT JOIN dbo.StudentRegistrations sr ON sr.Id = rm.NewId
LEFT JOIN legacy.StudentAdmissionMap am ON am.LegacyId = d.StudentAdmissionId
OUTER APPLY (SELECT TOP 1 i.Id, i.ProgramId
             FROM dbo.IssuedDocuments i
             WHERE i.DocumentType = 1 AND i.IsActive = 1
               AND ((am.NewId IS NOT NULL AND i.StudentAdmissionId = am.NewId) OR (am.NewId IS NULL AND i.StudentRegistrationId = sr.Id))
             ORDER BY i.IssuedDate DESC, i.Id DESC) doc
WHERE NOT EXISTS (SELECT 1 FROM legacy.GraceListDetailMap m WHERE m.LegacyId = d.GraceListDetailId)
  AND NOT EXISTS (SELECT 1 FROM dbo.ConvocationGraduates g WHERE g.LegacyGraceListDetailId = d.GraceListDetailId);

-- A grace number the convocation already holds (the unique index) cannot be inserted twice.
UPDATE g SET SkipReason = N'grace number already on the list'
FROM #grads g
WHERE g.SkipReason IS NULL
  AND (EXISTS (SELECT 1 FROM dbo.ConvocationGraduates x WHERE x.ConvocationId = g.ConvocationId AND x.GraceNumber = g.GraceNumber)
       OR g.LegacyId <> (SELECT MIN(o.LegacyId) FROM #grads o WHERE o.SkipReason IS NULL AND o.ConvocationId = g.ConvocationId AND o.GraceNumber = g.GraceNumber));

-- ---------------------------------------------------------------------------
-- 3. Insert, and record every new row in the map (MERGE so the OUTPUT can name the legacy id).
-- ---------------------------------------------------------------------------
DECLARE @map TABLE (LegacyId int NOT NULL, NewId int NOT NULL);

MERGE INTO dbo.ConvocationGraduates AS t
USING (SELECT * FROM #grads WHERE SkipReason IS NULL) AS s ON 1 = 0
WHEN NOT MATCHED THEN
    INSERT (TenantId, ConvocationId, GraceNumber, StudentRegistrationId, StudentAdmissionId, ProgramId, IssuedDocumentId,
            RegistrationNumber, StudentName, StudentNameNepali, PassYear, PassSymbolNumber, Cgpa, Division, DivisionNepali,
            ThesisSubject, ThesisSubjectNepali, AddedDate, AddedByUsername, Remarks, LegacyGraceListDetailId)
    VALUES (@tenantId, s.ConvocationId, s.GraceNumber, s.StudentRegistrationId, s.StudentAdmissionId, s.ProgramId, s.IssuedDocumentId,
            s.RegistrationNumber, s.StudentName, s.StudentNameNepali, s.PassYear, s.PassSymbolNumber, s.Cgpa, s.Division, s.DivisionNepali,
            s.ThesisSubject, s.ThesisSubjectNepali, s.AddedDate, N'FWUEMIS import',
            LEFT(CONCAT_WS(N'; ',
                CASE WHEN s.IssuedDocumentId IS NULL THEN N'no transcript in the register' END,
                CASE WHEN s.RegistrationNumber IS NOT NULL AND s.CurrentRegistrationNumber IS NOT NULL AND s.RegistrationNumber <> s.CurrentRegistrationNumber
                     THEN CONCAT(N'registration number on the list differs from the student''s (', s.CurrentRegistrationNumber, N')') END,
                CASE WHEN s.CgpaUnparsed = 1 THEN N'CGPA on the list was not numeric' END), 310),
            s.LegacyId)
OUTPUT s.LegacyId, inserted.Id INTO @map (LegacyId, NewId);
DECLARE @inserted int = @@ROWCOUNT;

INSERT INTO legacy.GraceListDetailMap (LegacyId, NewId, MatchedBy, RunId)
SELECT m.LegacyId, m.NewId, N'inserted', @runId FROM @map m;

-- ---------------------------------------------------------------------------
-- 4. Counts.
-- ---------------------------------------------------------------------------
DECLARE @withTranscript int = (SELECT COUNT(*) FROM #grads WHERE SkipReason IS NULL AND IssuedDocumentId IS NOT NULL);
DECLARE @engineering int = (SELECT COUNT(*) FROM #grads g JOIN dbo.StudentRegistrations sr ON sr.Id = g.StudentRegistrationId WHERE g.SkipReason IS NULL AND sr.TenantId <> @tenantId);
DECLARE @cgpaOver4 int = (SELECT COUNT(*) FROM #grads WHERE SkipReason IS NULL AND Cgpa > 4);
DECLARE @cgpaUnparsed int = (SELECT COUNT(*) FROM #grads WHERE SkipReason IS NULL AND CgpaUnparsed = 1);
DECLARE @noDivision int = (SELECT COUNT(*) FROM #grads WHERE SkipReason IS NULL AND Division IS NULL);
DECLARE @thesis int = (SELECT COUNT(*) FROM #grads WHERE SkipReason IS NULL AND ThesisSubject IS NOT NULL);
DECLARE @regDiffers int = (SELECT COUNT(*) FROM #grads WHERE SkipReason IS NULL AND RegistrationNumber IS NOT NULL AND CurrentRegistrationNumber IS NOT NULL AND RegistrationNumber <> CurrentRegistrationNumber);
DECLARE @skipped int = (SELECT COUNT(*) FROM #grads WHERE SkipReason IS NOT NULL);
DECLARE @skipReasons nvarchar(max) = (SELECT STRING_AGG(CONCAT(SkipReason, N' ', n), N', ') FROM (SELECT SkipReason, COUNT(*) AS n FROM #grads WHERE SkipReason IS NOT NULL GROUP BY SkipReason) x);
DECLARE @unmappedLists int = (SELECT COUNT(*) FROM legacy.GraceList g WHERE NOT EXISTS (SELECT 1 FROM legacy.ConvocationMap m WHERE m.LegacyId = g.GraceListId));
DECLARE @unmapped int = (SELECT COUNT(*) FROM legacy.GraceListDetail d WHERE NOT EXISTS (SELECT 1 FROM legacy.GraceListDetailMap m WHERE m.LegacyId = d.GraceListDetailId));

UPDATE legacy.ImportRun SET FinishedAt = SYSUTCDATETIME(), RowsAffected = @inserted,
       Notes = CONCAT('Convocations inserted: ', @convInserted, '; graduates inserted: ', @inserted,
                      ' (with a transcript in the register: ', @withTranscript, '; students of the other office: ', @engineering,
                      '; CGPA above 4 kept as printed: ', @cgpaOver4, '; CGPA text not numeric: ', @cgpaUnparsed,
                      '; without a division: ', @noDivision, '; with a thesis subject: ', @thesis,
                      '; registration number on the list differs from the student''s: ', @regDiffers, ')',
                      '; skipped: ', @skipped, CASE WHEN @skipReasons IS NULL THEN '' ELSE ' (' + @skipReasons + ')' END,
                      '; legacy lists still unmapped: ', @unmappedLists, '; legacy graduates still unmapped: ', @unmapped)
WHERE RunId = @runId;

IF OBJECT_ID('tempdb..#grads') IS NOT NULL DROP TABLE #grads;
COMMIT;

SELECT 'Convocations' AS What, @convInserted AS ConvocationsInserted, @inserted AS GraduatesInserted, @withTranscript AS WithTranscript,
       @engineering AS OtherOfficeStudents, @cgpaOver4 AS CgpaOver4, @cgpaUnparsed AS CgpaUnparsed, @noDivision AS NoDivision, @thesis AS WithThesis,
       @skipped AS Skipped, @unmappedLists AS LegacyListsUnmapped, @unmapped AS LegacyGraduatesUnmapped,
       (SELECT COUNT(*) FROM dbo.Convocations) AS ConvocationRows, (SELECT COUNT(*) FROM dbo.ConvocationGraduates) AS GraduateRows;
SELECT c.Number, c.Name, c.ConvocationDate, c.ConvocationDateBs, COUNT(g.Id) AS Graduates, MIN(g.GraceNumber) AS MinGrace, MAX(g.GraceNumber) AS MaxGrace,
       c.LastGraceNumber, SUM(CASE WHEN g.IssuedDocumentId IS NULL THEN 1 ELSE 0 END) AS WithoutTranscript
FROM dbo.Convocations c LEFT JOIN dbo.ConvocationGraduates g ON g.ConvocationId = c.Id
GROUP BY c.Number, c.Name, c.ConvocationDate, c.ConvocationDateBs, c.LastGraceNumber ORDER BY c.Number;
