-- Phase 5, step 5.3: the provenance of the FWUEMIS marks import on the Result Import page. One
-- ExamResultImportBatches row per office and FWUEMIS academic year that has marks rows in
-- legacy.MarksMap, named "FWUEMIS database import, academic year <name>". No
-- ExamResultImportRows are written: 1.1 million of them would double the table, and
-- legacy.MarksMap (one row per FWUEMIS marks row, with the application result id and how it was
-- matched) is the row-level trail.
-- Reads:  legacy.MarksMap, legacy.ExamSubjectAndMarksRegistration, legacy.ExamRegistration,
--         legacy.AcademicYear, legacy.ExamRegistrationMap, dbo.ExamRegistrations.
-- Writes: dbo.ExamResultImportBatches (inserts only), legacy.ImportRun.
-- Never:  updates or deletes a batch; touches results, forms or rows.
-- Re-run: a batch whose BatchReference exists is skipped, so the second run inserts nothing
--         (a later run after more marks are mapped adds only the years that had no batch yet;
--         counts of an existing batch are not refreshed: they describe the run that made it).
-- Run in the application database after 05b and 05c (which fill legacy.MarksMap).
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
IF OBJECT_ID('tempdb..#years') IS NOT NULL DROP TABLE #years;

IF OBJECT_ID('legacy.ImportRun') IS NULL
    CREATE TABLE legacy.ImportRun (
        RunId int IDENTITY(1,1) PRIMARY KEY,
        Phase nvarchar(20) NOT NULL,
        Script nvarchar(100) NOT NULL,
        StartedAt datetime2 NOT NULL,
        FinishedAt datetime2 NULL,
        RowsAffected int NULL,
        Notes nvarchar(max) NULL);

IF OBJECT_ID('legacy.MarksMap') IS NULL OR OBJECT_ID('legacy.ExamRegistrationMap') IS NULL
    THROW 50000, N'The marks map or the exam form map is missing: run 04a, 05a and 05b/05c first.', 1;

-- Marks rows mapped, by office (the application form's tenant) and FWUEMIS academic year.
SELECT e.TenantId, ay.AcademicYearID AS LegacyYearId, LTRIM(RTRIM(ay.AcademicYearName)) AS YearName,
       COUNT(*) AS MarksRows,
       SUM(CASE WHEN mm.MatchedBy = N'inserted' THEN 1 ELSE 0 END) AS InsertedRows
INTO #years
FROM legacy.MarksMap mm
JOIN legacy.ExamSubjectAndMarksRegistration s ON s.ExamSubjectAndMarksRegistrationID = mm.LegacyId
JOIN legacy.ExamRegistration er ON er.ExamRegistrationID = s.ExamRegistrationID
JOIN legacy.AcademicYear ay ON ay.AcademicYearID = er.AcademicYearID
JOIN legacy.ExamRegistrationMap fm ON fm.LegacyId = er.ExamRegistrationID
JOIN dbo.ExamRegistrations e ON e.Id = fm.NewId
GROUP BY e.TenantId, ay.AcademicYearID, LTRIM(RTRIM(ay.AcademicYearName));

INSERT INTO dbo.ExamResultImportBatches
    (TenantId, BatchReference, FileName, FileSizeBytes, AutoResolved, AllowUpdate,
     ExamScheduleId, SubjectOfferingId, CollegeId, ExamScheduleName, SubjectCode, SubjectName,
     [RowCount], CreatedCount, UpdatedCount, FormsCreatedCount, FormsLinkedCount,
     Status, ImportedByUserId, ImportedAtUtc, CreatedBy, CreatedDate)
SELECT y.TenantId,
       CONCAT(N'FWUEMIS-DB-', y.YearName, N'-T', y.TenantId),
       CONCAT(N'FWUEMIS database import, academic year ', y.YearName),
       0, 1, 0,
       NULL, NULL, NULL, NULL, NULL, NULL,
       y.MarksRows, y.InsertedRows, 0,
       (SELECT COUNT(*) FROM legacy.ExamRegistrationMap fm2
          JOIN legacy.ExamRegistration er2 ON er2.ExamRegistrationID = fm2.LegacyId
          JOIN dbo.ExamRegistrations e2 ON e2.Id = fm2.NewId
         WHERE fm2.MatchedBy = N'inserted' AND er2.AcademicYearID = y.LegacyYearId AND e2.TenantId = y.TenantId),
       0,
       N'Completed', N'FWUEMIS import', SYSUTCDATETIME(), N'FWUEMIS import', SYSUTCDATETIME()
FROM #years y
WHERE NOT EXISTS (SELECT 1 FROM dbo.ExamResultImportBatches b WHERE b.BatchReference = CONCAT(N'FWUEMIS-DB-', y.YearName, N'-T', y.TenantId))
ORDER BY y.TenantId, y.LegacyYearId;
DECLARE @inserted int = @@ROWCOUNT;

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('5', '05d_ImportBatches', @started, SYSUTCDATETIME(), @inserted,
        CONCAT('Import batches inserted: ', @inserted, ' of ', (SELECT COUNT(*) FROM #years), ' office-year pairs with mapped marks rows',
               '; marks rows covered: ', (SELECT SUM(MarksRows) FROM #years), '. No ExamResultImportRows written: legacy.MarksMap is the row-level trail.'));

IF OBJECT_ID('tempdb..#years') IS NOT NULL DROP TABLE #years;
COMMIT;

SELECT 'Import batches' AS What, @inserted AS InsertedThisRun,
       (SELECT COUNT(*) FROM dbo.ExamResultImportBatches WHERE BatchReference LIKE N'FWUEMIS-DB-%') AS FwuemisBatches,
       (SELECT SUM([RowCount]) FROM dbo.ExamResultImportBatches WHERE BatchReference LIKE N'FWUEMIS-DB-%') AS RowsCovered,
       (SELECT COUNT(*) FROM legacy.MarksMap) AS MarksMapRows;
SELECT BatchReference, [RowCount], CreatedCount, FormsCreatedCount FROM dbo.ExamResultImportBatches WHERE BatchReference LIKE N'FWUEMIS-DB-%' ORDER BY TenantId, BatchReference;
