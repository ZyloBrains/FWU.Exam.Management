-- Phase 6, steps 6.1 and 6.2: the certificate issue register. One IssuedDocuments row per FWUEMIS
-- PrintedDocument (transcript, provisional, migration, original), with its return folded in from
-- PrintedDocumentReturn (the application keeps the return on the document, not in a table).
-- Reads:  legacy.PrintedDocument, legacy.PrintedDocumentReturn, legacy.StudentAdmission,
--         legacy.[User], legacy.StudentRegistrationMap, legacy.StudentAdmissionMap,
--         dbo.StudentRegistrations, dbo.StudentAdmissions, dbo.Programs, dbo.IssuedDocuments.
-- Writes: dbo.IssuedDocuments (inserts only), legacy.PrintedDocumentMap, legacy.ImportRun.
-- Never:  updates or deletes a document; touches students, admissions or forms.
-- Re-run: a legacy document already in the map, or already carried by a row's
--         LegacyPrintedDocumentId, is skipped, so the second run inserts nothing.
--
-- How a row is resolved
--   Student:   the legacy admission's StudentRegistrationID through legacy.StudentRegistrationMap
--              (the map through the admission alone fails for a student's second admission, which
--              no registration row points at). A document whose admission does not exist in FWUEMIS
--              itself (19 rows: admission ids 10101010 and 0) has no student and is not imported.
--   Admission: legacy.StudentAdmissionMap. Program: the document's ProgramCode where it names a
--              program (what was printed), else the admission's program (ids are aligned).
--   Office:    the student's TenantId.
--   Type:      DocumentTypeName; 5 rows with no type cannot be placed and are not imported.
--   Issue no:  the application keeps one issue number per type within an office (unique index).
--              FWUEMIS did not: every Original carries 0, a few Transcripts share a number or carry
--              0, and 122 Migration numbers are shared by two or three documents. A document keeps
--              its FWUEMIS number when it is above 0, no other document of the same office and type
--              carries it (the lowest PrintedDocumentID wins a shared number), and no application
--              row holds it yet. The rest are renumbered after the highest number of their office
--              and type, in printed-date order; the FWUEMIS number is kept in Remarks and the map
--              says 'renumbered'. The office reviews these (the Phase6-certificates write-up (removed from the repo 27 Dec 2026; in git history)).
--   Dates:     PrintedDate (never null) is the issue date; it is also the print date when IsPrinted.
--              ReprintedDate (text, M/d/yyyy) gives one reprint: the application counts reprints,
--              FWUEMIS kept only the last date, so the count is 1 where a date exists.
--   Remark:    FWUEMIS put three things in Remark: the BS issue date as a date string
--              ('Oct  8 2075 12:00AM', '6/19/2080'), which becomes IssuedDateBs (yyyy-MM-dd); a
--              division name (Distinction, First, Second, Pass), which becomes Division; anything
--              else (grade letters such as B+) stays in Remarks.
--   CGPA:      as printed. 927 transcripts carry a percentage (up to 80.60) in the CGPA column;
--              it is kept as it stood, since the register records what the certificate said.
--   Return:    a PrintedDocumentReturn row, or the IsReturned flag, marks the document returned
--              with the return's date, user and remark (257 return rows, one per document).
--   Users:     PrintedBy and ReturnedBy through legacy.[User].UserName; the 5,304 documents printed
--              by user id 1, which FWUEMIS has no user row for, get 'FWUEMIS user 1'.
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
IF OBJECT_ID('tempdb..#docs') IS NOT NULL DROP TABLE #docs;

IF OBJECT_ID('legacy.ImportRun') IS NULL
    CREATE TABLE legacy.ImportRun (
        RunId int IDENTITY(1,1) PRIMARY KEY,
        Phase nvarchar(20) NOT NULL,
        Script nvarchar(100) NOT NULL,
        StartedAt datetime2 NOT NULL,
        FinishedAt datetime2 NULL,
        RowsAffected int NULL,
        Notes nvarchar(max) NULL);

IF OBJECT_ID('legacy.PrintedDocumentMap') IS NULL
    CREATE TABLE legacy.PrintedDocumentMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NOT NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());

IF OBJECT_ID('legacy.StudentRegistrationMap') IS NULL OR OBJECT_ID('legacy.StudentAdmissionMap') IS NULL
    THROW 50000, N'The student maps are missing: run 00, 03a and 03b first.', 1;
IF OBJECT_ID('dbo.IssuedDocuments') IS NULL
    THROW 50000, N'dbo.IssuedDocuments is missing: apply migration 20261223202645_AddIssuedDocuments first.', 1;

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt) VALUES ('6', '06a_IssuedDocuments', @started);
DECLARE @runId int = SCOPE_IDENTITY();

-- ---------------------------------------------------------------------------
-- 1. Resolve every legacy document that is not imported yet.
-- ---------------------------------------------------------------------------
;WITH src AS (
    SELECT pd.PrintedDocumentID,
           CASE LTRIM(RTRIM(pd.DocumentTypeName))
                WHEN N'Transcript' THEN 1 WHEN N'Provisional' THEN 2 WHEN N'Migration' THEN 3 WHEN N'Original' THEN 4 END AS DocumentType,
           TRY_CONVERT(int, NULLIF(LTRIM(RTRIM(pd.IssueNo)), N'')) AS LegacyIssueNo,
           NULLIF(LTRIM(RTRIM(pd.DocumentNo)), N'') AS DocumentNo,
           NULLIF(LTRIM(RTRIM(pd.DocumentNo2)), N'') AS DocumentNo2,
           NULLIF(LTRIM(RTRIM(pd.DocumentNo3)), N'') AS DocumentNo3,
           sr.Id AS StudentRegistrationId, sr.TenantId,
           am.NewId AS StudentAdmissionId,
           COALESCE(pc.Id, la.ProgramID) AS ProgramId,
           CASE WHEN pc.Id IS NOT NULL AND pc.Id <> la.ProgramID THEN 1 ELSE 0 END AS ProgramFromCode,
           LEFT(NULLIF(LTRIM(RTRIM(pd.EndYear)), N''), 20) AS CompletionYear,
           TRY_CONVERT(decimal(4,2), NULLIF(LTRIM(RTRIM(pd.CGPA)), N'')) AS Cgpa,
           CASE WHEN NULLIF(LTRIM(RTRIM(pd.CGPA)), N'') IS NOT NULL AND TRY_CONVERT(decimal(4,2), LTRIM(RTRIM(pd.CGPA))) IS NULL THEN 1 ELSE 0 END AS CgpaUnparsed,
           pd.PrepareDate, pd.PrintedDate,
           ISNULL(pd.IsPrinted, 0) AS IsPrinted,
           TRY_CONVERT(datetime2, NULLIF(LTRIM(RTRIM(pd.ReprintedDate)), N''), 101) AS LastReprintedDate,
           CASE WHEN NULLIF(LTRIM(RTRIM(pd.ReprintedDate)), N'') IS NOT NULL THEN 1 ELSE 0 END AS HasReprint,
           NULLIF(LTRIM(RTRIM(pd.Remark)), N'') AS Remark,
           COALESCE(LTRIM(RTRIM(u.UserName)), CONCAT(N'FWUEMIS user ', pd.PrintedBy)) AS IssuedByUsername,
           CASE WHEN r.PrintedDocumentID IS NOT NULL OR pd.IsReturned = 1 THEN 1 ELSE 0 END AS IsReturned,
           r.ReturnedDate,
           CASE WHEN r.PrintedDocumentID IS NULL THEN NULL ELSE COALESCE(LTRIM(RTRIM(ru.UserName)), CONCAT(N'FWUEMIS user ', r.ReturnedBy)) END AS ReturnedByUsername,
           NULLIF(LTRIM(RTRIM(r.Remark)), N'') AS ReturnRemarks,
           CASE WHEN la.StudentAdmissionID IS NULL THEN N'admission missing in FWUEMIS'
                WHEN sr.Id IS NULL THEN N'student not mapped'
                WHEN LTRIM(RTRIM(pd.DocumentTypeName)) NOT IN (N'Transcript', N'Provisional', N'Migration', N'Original') THEN N'no document type'
                END AS SkipReason
    FROM legacy.PrintedDocument pd
    LEFT JOIN legacy.StudentAdmission la ON la.StudentAdmissionID = pd.StudentAdmissionID
    LEFT JOIN legacy.StudentRegistrationMap rm ON rm.LegacyId = la.StudentRegistrationID
    LEFT JOIN dbo.StudentRegistrations sr ON sr.Id = rm.NewId
    LEFT JOIN legacy.StudentAdmissionMap am ON am.LegacyId = pd.StudentAdmissionID
    LEFT JOIN dbo.Programs pc ON pc.ProgramCode = NULLIF(LTRIM(RTRIM(pd.ProgramCode)), N'')
    LEFT JOIN legacy.[User] u ON u.UserID = pd.PrintedBy
    LEFT JOIN (SELECT PrintedDocumentID, MIN(ReturnedDate) AS ReturnedDate,
                      MIN(ReturnedBy) AS ReturnedBy, MAX(Remark) AS Remark
               FROM legacy.PrintedDocumentReturn GROUP BY PrintedDocumentID) r ON r.PrintedDocumentID = pd.PrintedDocumentID
    LEFT JOIN legacy.[User] ru ON ru.UserID = r.ReturnedBy
    WHERE NOT EXISTS (SELECT 1 FROM legacy.PrintedDocumentMap m WHERE m.LegacyId = pd.PrintedDocumentID)
      AND NOT EXISTS (SELECT 1 FROM dbo.IssuedDocuments d WHERE d.LegacyPrintedDocumentId = pd.PrintedDocumentID)
)
SELECT s.*,
       -- The Remark as a BS date ('Oct  8 2075 12:00AM' or '6/19/2080'), as a division name, or as free text.
       CASE WHEN s.Remark LIKE N'[A-Z][a-z][a-z] % 20[0-9][0-9] %' THEN TRY_CONVERT(datetime2, s.Remark, 100)
            WHEN s.Remark LIKE N'%/%/20[0-9][0-9]' THEN TRY_CONVERT(datetime2, s.Remark, 101) END AS RemarkAsBsDate,
       CASE WHEN s.Remark IN (N'Distinction', N'First', N'Second', N'Pass', N'First Division', N'Second Division', N'Third Division') THEN s.Remark END AS RemarkAsDivision,
       CAST(NULL AS int) AS IssueNumber,
       CAST(NULL AS nvarchar(50)) AS MatchedBy
INTO #docs
FROM src s;

-- ---------------------------------------------------------------------------
-- 2. Issue numbers. A document keeps its FWUEMIS number when it is above 0, unique within its
--    office and type in this run (lowest PrintedDocumentID wins) and free in the application.
-- ---------------------------------------------------------------------------
UPDATE d SET IssueNumber = d.LegacyIssueNo, MatchedBy = N'issue no'
FROM #docs d
WHERE d.SkipReason IS NULL AND d.LegacyIssueNo > 0
  AND d.PrintedDocumentID = (SELECT MIN(o.PrintedDocumentID) FROM #docs o
                              WHERE o.SkipReason IS NULL AND o.TenantId = d.TenantId AND o.DocumentType = d.DocumentType AND o.LegacyIssueNo = d.LegacyIssueNo)
  AND NOT EXISTS (SELECT 1 FROM dbo.IssuedDocuments x WHERE x.TenantId = d.TenantId AND x.DocumentType = d.DocumentType AND x.IssueNumber = d.LegacyIssueNo);

-- The rest continue after the highest number the office and type hold, in printed-date order.
;WITH base AS (
    SELECT t.TenantId, t.DocumentType,
           (SELECT ISNULL(MAX(v), 0) FROM (VALUES
                ((SELECT MAX(IssueNumber) FROM dbo.IssuedDocuments x WHERE x.TenantId = t.TenantId AND x.DocumentType = t.DocumentType)),
                ((SELECT MAX(IssueNumber) FROM #docs k WHERE k.TenantId = t.TenantId AND k.DocumentType = t.DocumentType AND k.MatchedBy = N'issue no'))) AS m(v)) AS MaxNo
    FROM (SELECT DISTINCT TenantId, DocumentType FROM #docs WHERE SkipReason IS NULL) t
),
renum AS (
    SELECT d.PrintedDocumentID,
           b.MaxNo + ROW_NUMBER() OVER (PARTITION BY d.TenantId, d.DocumentType ORDER BY d.PrintedDate, d.PrintedDocumentID) AS NewNo
    FROM #docs d
    JOIN base b ON b.TenantId = d.TenantId AND b.DocumentType = d.DocumentType
    WHERE d.SkipReason IS NULL AND d.MatchedBy IS NULL
)
UPDATE d SET IssueNumber = r.NewNo, MatchedBy = N'renumbered'
FROM #docs d JOIN renum r ON r.PrintedDocumentID = d.PrintedDocumentID;

-- ---------------------------------------------------------------------------
-- 3. Insert, and record every new row in the map.
-- ---------------------------------------------------------------------------
DECLARE @map TABLE (LegacyId int NOT NULL, NewId int NOT NULL);

INSERT INTO dbo.IssuedDocuments
    (TenantId, DocumentType, IssueNumber, DocumentNumber, DocumentNumber2, DocumentNumber3,
     StudentRegistrationId, StudentAdmissionId, ProgramId, CompletionYear, Cgpa, Division, DivisionNepali,
     PreparedDate, IssuedDate, IssuedDateBs, IssuedByUsername, IsPrinted, PrintedDate,
     ReprintCount, LastReprintedDate, IsReturned, ReturnedDate, ReturnedByUsername, ReturnRemarks,
     IsActive, CancelledDate, CancelledByUsername, Remarks, LegacyPrintedDocumentId)
OUTPUT inserted.LegacyPrintedDocumentId, inserted.Id INTO @map (LegacyId, NewId)
SELECT d.TenantId, d.DocumentType, d.IssueNumber, LEFT(d.DocumentNo, 100), LEFT(d.DocumentNo2, 100), LEFT(d.DocumentNo3, 100),
       d.StudentRegistrationId, d.StudentAdmissionId, d.ProgramId, d.CompletionYear, d.Cgpa, d.RemarkAsDivision, NULL,
       d.PrepareDate, d.PrintedDate,
       CASE WHEN d.RemarkAsBsDate IS NOT NULL THEN FORMAT(d.RemarkAsBsDate, 'yyyy-MM-dd') END,
       LEFT(d.IssuedByUsername, 100), d.IsPrinted, CASE WHEN d.IsPrinted = 1 THEN d.PrintedDate END,
       d.HasReprint, d.LastReprintedDate, d.IsReturned, d.ReturnedDate, LEFT(d.ReturnedByUsername, 100), LEFT(d.ReturnRemarks, 310),
       1, NULL, NULL,
       LEFT(CONCAT_WS(N'; ',
            CASE WHEN d.RemarkAsBsDate IS NULL AND d.RemarkAsDivision IS NULL THEN d.Remark END,
            CASE WHEN d.MatchedBy = N'renumbered' THEN CONCAT(N'FWUEMIS issue no ', ISNULL(CAST(d.LegacyIssueNo AS nvarchar(20)), N'(none)'),
                 CASE WHEN d.LegacyIssueNo > 0 THEN N', shared with another document; renumbered by the import' ELSE N'; numbered by the import' END) END),
            310),
       d.PrintedDocumentID
FROM #docs d
WHERE d.SkipReason IS NULL
ORDER BY d.TenantId, d.DocumentType, d.IssueNumber;
DECLARE @inserted int = @@ROWCOUNT;

INSERT INTO legacy.PrintedDocumentMap (LegacyId, NewId, MatchedBy, RunId)
SELECT m.LegacyId, m.NewId, d.MatchedBy, @runId
FROM @map m JOIN #docs d ON d.PrintedDocumentID = m.LegacyId;

-- ---------------------------------------------------------------------------
-- 4. Counts.
-- ---------------------------------------------------------------------------
DECLARE @keptNo int = (SELECT COUNT(*) FROM #docs WHERE SkipReason IS NULL AND MatchedBy = N'issue no');
DECLARE @renumbered int = (SELECT COUNT(*) FROM #docs WHERE SkipReason IS NULL AND MatchedBy = N'renumbered');
DECLARE @renumberedZero int = (SELECT COUNT(*) FROM #docs WHERE SkipReason IS NULL AND MatchedBy = N'renumbered' AND ISNULL(LegacyIssueNo, 0) = 0);
DECLARE @renumberedShared int = @renumbered - @renumberedZero;
DECLARE @skipAdmission int = (SELECT COUNT(*) FROM #docs WHERE SkipReason = N'admission missing in FWUEMIS');
DECLARE @skipStudent int = (SELECT COUNT(*) FROM #docs WHERE SkipReason = N'student not mapped');
DECLARE @skipType int = (SELECT COUNT(*) FROM #docs WHERE SkipReason = N'no document type');
DECLARE @returned int = (SELECT COUNT(*) FROM #docs WHERE SkipReason IS NULL AND IsReturned = 1);
DECLARE @reprinted int = (SELECT COUNT(*) FROM #docs WHERE SkipReason IS NULL AND HasReprint = 1);
DECLARE @bsDates int = (SELECT COUNT(*) FROM #docs WHERE SkipReason IS NULL AND RemarkAsBsDate IS NOT NULL);
DECLARE @divisions int = (SELECT COUNT(*) FROM #docs WHERE SkipReason IS NULL AND RemarkAsDivision IS NOT NULL);
DECLARE @programFromCode int = (SELECT COUNT(*) FROM #docs WHERE SkipReason IS NULL AND ProgramFromCode = 1);
DECLARE @cgpaOver4 int = (SELECT COUNT(*) FROM #docs WHERE SkipReason IS NULL AND Cgpa > 4);
DECLARE @cgpaUnparsed int = (SELECT COUNT(*) FROM #docs WHERE SkipReason IS NULL AND CgpaUnparsed = 1);
DECLARE @noUser int = (SELECT COUNT(*) FROM #docs WHERE SkipReason IS NULL AND IssuedByUsername LIKE N'FWUEMIS user %');
DECLARE @unmapped int = (SELECT COUNT(*) FROM legacy.PrintedDocument pd WHERE NOT EXISTS (SELECT 1 FROM legacy.PrintedDocumentMap m WHERE m.LegacyId = pd.PrintedDocumentID));

UPDATE legacy.ImportRun SET FinishedAt = SYSUTCDATETIME(), RowsAffected = @inserted,
       Notes = CONCAT('Documents inserted: ', @inserted, ' (FWUEMIS issue number kept: ', @keptNo, '; renumbered: ', @renumbered,
                      ', of which unnumbered in FWUEMIS: ', @renumberedZero, ', shared number: ', @renumberedShared, ')',
                      '; returned: ', @returned, '; with a reprint: ', @reprinted,
                      '; BS issue date from the remark: ', @bsDates, '; division from the remark: ', @divisions,
                      '; program taken from the printed code where it differs from the admission: ', @programFromCode,
                      '; CGPA above 4 kept as printed: ', @cgpaOver4, '; CGPA text not numeric (left empty): ', @cgpaUnparsed,
                      '; printed by a user FWUEMIS has no row for: ', @noUser,
                      '; skipped: admission missing in FWUEMIS ', @skipAdmission, ', student not mapped ', @skipStudent, ', no document type ', @skipType,
                      '; legacy documents still unmapped: ', @unmapped)
WHERE RunId = @runId;

IF OBJECT_ID('tempdb..#docs') IS NOT NULL DROP TABLE #docs;
COMMIT;

SELECT 'Issued documents' AS What, @inserted AS InsertedThisRun, @keptNo AS IssueNoKept, @renumbered AS Renumbered, @renumberedZero AS RenumberedFromZero,
       @returned AS Returned, @reprinted AS Reprinted, @bsDates AS BsDates, @divisions AS Divisions,
       @skipAdmission AS SkippedNoAdmission, @skipStudent AS SkippedNoStudent, @skipType AS SkippedNoType, @unmapped AS LegacyStillUnmapped,
       (SELECT COUNT(*) FROM dbo.IssuedDocuments) AS IssuedDocumentsRows, (SELECT COUNT(*) FROM legacy.PrintedDocumentMap) AS MapRows;
SELECT d.TenantId, d.DocumentType, COUNT(*) AS Rows_, MIN(d.IssueNumber) AS MinNo, MAX(d.IssueNumber) AS MaxNo,
       SUM(CASE WHEN m.MatchedBy = N'renumbered' THEN 1 ELSE 0 END) AS Renumbered
FROM dbo.IssuedDocuments d LEFT JOIN legacy.PrintedDocumentMap m ON m.NewId = d.Id
GROUP BY d.TenantId, d.DocumentType ORDER BY d.TenantId, d.DocumentType;
