-- Phase 3, step 3.2: the student admission map, the admissions that are missing here, and
-- the extra admissions of students who have more than one in FWUEMIS.
-- Reads:  legacy.StudentAdmission, legacy.Batch, legacy.StudentRegistrationMap,
--         legacy.AcademicYearMap, dbo.StudentRegistrations, dbo.StudentAdmissions.
-- Writes: legacy.StudentAdmissionMap (every legacy admission: 'registration+program' when the
--         student's linked admission is for that program, 'inserted' otherwise),
--         dbo.StudentAdmissions (inserts only; the FWUEMIS id is kept in
--         LegacyStudentAdmissionId when that column exists), StudentRegistrations.StudentAdmissionId
--         for registrations that had none, legacy.ImportRun.
-- Never:  changes an existing admission or moves a registration's link to another admission.
-- Re-run: mapped admissions are skipped; nothing is inserted twice.
-- Note:   the 2,233 StudentAdmissions rows with no registration link, no name and no user,
--         left by the earlier import, name no student and cannot be mapped; they are left as
--         they are and counted in the summary.
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
-- Temp tables of an earlier script in the same session must not linger (batch compile would see them).
IF OBJECT_ID('tempdb..#toInsert') IS NOT NULL DROP TABLE #toInsert;
IF OBJECT_ID('tempdb..#admissionIds') IS NOT NULL DROP TABLE #admissionIds;

-- ---------------------------------------------------------------------------
-- Bootstrap: the import log and the map tables, created only when
-- 00_CreateLegacyMaps.sql has not run yet; the reference maps are filled only
-- when empty. Every statement here is a no-op on a second run.
-- ---------------------------------------------------------------------------
IF OBJECT_ID('legacy.ImportRun') IS NULL
    CREATE TABLE legacy.ImportRun (
        RunId int IDENTITY(1,1) PRIMARY KEY,
        Phase nvarchar(20) NOT NULL,
        Script nvarchar(100) NOT NULL,
        StartedAt datetime2 NOT NULL,
        FinishedAt datetime2 NULL,
        RowsAffected int NULL,
        Notes nvarchar(max) NULL);

IF OBJECT_ID('legacy.StudentRegistrationMap') IS NULL
    CREATE TABLE legacy.StudentRegistrationMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NOT NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
IF OBJECT_ID('legacy.StudentAdmissionMap') IS NULL
    CREATE TABLE legacy.StudentAdmissionMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NOT NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
IF OBJECT_ID('legacy.StudentQualificationMap') IS NULL
    CREATE TABLE legacy.StudentQualificationMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NOT NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
IF OBJECT_ID('legacy.AcademicYearMap') IS NULL
    CREATE TABLE legacy.AcademicYearMap (LegacyId int NOT NULL, TenantId int NOT NULL, NewId int NOT NULL, MatchedBy nvarchar(50) NOT NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(), PRIMARY KEY (LegacyId, TenantId));
IF OBJECT_ID('legacy.DistrictMap') IS NULL
    CREATE TABLE legacy.DistrictMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NOT NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
IF OBJECT_ID('legacy.LocalLevelMap') IS NULL
    CREATE TABLE legacy.LocalLevelMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NOT NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
IF OBJECT_ID('legacy.BoardMap') IS NULL
    CREATE TABLE legacy.BoardMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NOT NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
IF OBJECT_ID('legacy.PreviousLevelMap') IS NULL
    CREATE TABLE legacy.PreviousLevelMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NOT NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
IF OBJECT_ID('legacy.EthnicGroupMap') IS NULL
    CREATE TABLE legacy.EthnicGroupMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NOT NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
IF OBJECT_ID('legacy.GenderMap') IS NULL
    CREATE TABLE legacy.GenderMap (LegacyId int NOT NULL PRIMARY KEY, NewId int NOT NULL, MatchedBy nvarchar(50) NOT NULL, RunId int NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());

-- Reference maps, by name.
IF NOT EXISTS (SELECT 1 FROM legacy.GenderMap)
    INSERT INTO legacy.GenderMap (LegacyId, NewId, MatchedBy)
    SELECT lg.GenderID, g.Id, 'name' FROM legacy.Gender lg JOIN dbo.Genders g ON g.GenderName = lg.GenderName;

IF NOT EXISTS (SELECT 1 FROM legacy.EthnicGroupMap)
    INSERT INTO legacy.EthnicGroupMap (LegacyId, NewId, MatchedBy)
    SELECT le.EthnicGroupID, e.Id, 'name' FROM legacy.EthnicGroup le JOIN dbo.Ethnicities e ON e.EthnicityName = le.EthnicGroupName;

IF NOT EXISTS (SELECT 1 FROM legacy.BoardMap)
    INSERT INTO legacy.BoardMap (LegacyId, NewId, MatchedBy)
    SELECT lb.BoardID, b.Id, 'name' FROM legacy.Board lb JOIN dbo.Boards b ON b.BoardName = lb.BoardName;

IF NOT EXISTS (SELECT 1 FROM legacy.PreviousLevelMap)
    INSERT INTO legacy.PreviousLevelMap (LegacyId, NewId, MatchedBy)
    SELECT lp.PreviousLevelID, p.Id, 'name' FROM legacy.PreviousLevel lp JOIN dbo.PreviousLevels p ON p.PreviousLevelName = lp.PreviousLevelName;

-- Districts: 70 match by name, 7 are spelt differently (roadmap, Key Decision 2).
IF NOT EXISTS (SELECT 1 FROM legacy.DistrictMap)
    INSERT INTO legacy.DistrictMap (LegacyId, NewId, MatchedBy)
    SELECT ld.DistrictID, d.Id, CASE WHEN d.DistrictName = ld.DistrictName THEN 'name' ELSE 'renamed' END
    FROM legacy.District ld
    JOIN dbo.Districts d ON d.DistrictName = CASE ld.DistrictName
        WHEN 'Chitawan' THEN 'Chitwan' WHEN 'Dhanusa' THEN 'Dhanusha' WHEN 'Tanahu' THEN 'Tanahun'
        WHEN 'Nawalparasi East' THEN 'Nawalparasi West' WHEN 'Kapilbastu' THEN 'Kapilvastu'
        WHEN 'East Rukum' THEN 'Eastern Rukum' WHEN 'West Rukum' THEN 'Western Rukum' ELSE ld.DistrictName END;

-- Local levels: by name within the mapped district; then by name alone when that name is unique.
IF NOT EXISTS (SELECT 1 FROM legacy.LocalLevelMap)
BEGIN
    INSERT INTO legacy.LocalLevelMap (LegacyId, NewId, MatchedBy)
    SELECT l.LocalLevelID, MIN(ll.Id), 'name+district'
    FROM legacy.LocalLevel l
    JOIN legacy.DistrictMap dm ON dm.LegacyId = l.DistrictID
    JOIN dbo.LocalLevels ll ON ll.LocalLevelName = l.LocalLevelName AND ll.DistrictId = dm.NewId
    GROUP BY l.LocalLevelID;

    INSERT INTO legacy.LocalLevelMap (LegacyId, NewId, MatchedBy)
    SELECT l.LocalLevelID, MIN(ll.Id), 'name'
    FROM legacy.LocalLevel l
    JOIN dbo.LocalLevels ll ON ll.LocalLevelName = l.LocalLevelName
    WHERE NOT EXISTS (SELECT 1 FROM legacy.LocalLevelMap m WHERE m.LegacyId = l.LocalLevelID)
    GROUP BY l.LocalLevelID
    HAVING COUNT(DISTINCT ll.Id) = 1;
END;

-- Academic years: per tenant, the AcademicYears row of that name that the tenant's existing
-- student registrations already use most (the earlier import used ids 1 to 14 for both offices),
-- else the tenant's own row of that name, else any row of that name.
IF NOT EXISTS (SELECT 1 FROM legacy.AcademicYearMap)
    INSERT INTO legacy.AcademicYearMap (LegacyId, TenantId, NewId, MatchedBy)
    SELECT la.AcademicYearID, t.Id,
           COALESCE(
               (SELECT TOP 1 sr.AcademicYearId FROM dbo.StudentRegistrations sr JOIN dbo.AcademicYears ay ON ay.Id = sr.AcademicYearId
                 WHERE sr.TenantId = t.Id AND ay.AcademicYearName = la.AcademicYearName GROUP BY sr.AcademicYearId ORDER BY COUNT(*) DESC),
               (SELECT TOP 1 ay.Id FROM dbo.AcademicYears ay WHERE ay.TenantId = t.Id AND ay.AcademicYearName = la.AcademicYearName ORDER BY ay.Id),
               (SELECT TOP 1 ay.Id FROM dbo.AcademicYears ay WHERE ay.AcademicYearName = la.AcademicYearName ORDER BY ay.Id)),
           'name'
    FROM legacy.AcademicYear la
    CROSS JOIN dbo.Tenants t
    WHERE EXISTS (SELECT 1 FROM dbo.AcademicYears ay WHERE ay.AcademicYearName = la.AcademicYearName);

-- 1. Linked admission of the same program.
INSERT INTO legacy.StudentAdmissionMap (LegacyId, NewId, MatchedBy)
SELECT la.StudentAdmissionID, sa.Id, 'registration+program'
FROM legacy.StudentAdmission la
JOIN legacy.StudentRegistrationMap rm ON rm.LegacyId = la.StudentRegistrationID
JOIN dbo.StudentRegistrations sr ON sr.Id = rm.NewId
JOIN dbo.StudentAdmissions sa ON sa.Id = sr.StudentAdmissionId AND sa.ProgramsId = la.ProgramID
WHERE NOT EXISTS (SELECT 1 FROM legacy.StudentAdmissionMap m WHERE m.LegacyId = la.StudentAdmissionID)
  AND NOT EXISTS (SELECT 1 FROM legacy.StudentAdmissionMap m2 WHERE m2.NewId = sa.Id);

-- 2. Any admission already inserted by this script earlier and tagged with the legacy id.
IF COL_LENGTH('dbo.StudentAdmissions', 'LegacyStudentAdmissionId') IS NOT NULL
    EXEC(N'INSERT INTO legacy.StudentAdmissionMap (LegacyId, NewId, MatchedBy)
           SELECT sa.LegacyStudentAdmissionId, sa.Id, ''legacy id''
           FROM dbo.StudentAdmissions sa
           WHERE sa.LegacyStudentAdmissionId IS NOT NULL
             AND NOT EXISTS (SELECT 1 FROM legacy.StudentAdmissionMap m WHERE m.LegacyId = sa.LegacyStudentAdmissionId)
             AND NOT EXISTS (SELECT 1 FROM legacy.StudentAdmissionMap m2 WHERE m2.NewId = sa.Id);');

-- 3. The rest are inserted: the second admissions of a student, and the admissions of the
--    registrations 03a inserted.
SELECT la.StudentAdmissionID AS LegacyId, sr.Id AS StudentRegistrationId, sr.TenantId,
       la.ProgramID, la.CollegeID, la.AdmissionDate, la.IsCompleted, la.IsActive, la.BatchID,
       COALESCE(aym.NewId, sr.AcademicYearId) AS AcademicYearId,
       sr.FirstName, sr.MiddleName, sr.LastName, sr.NepaliName, sr.DateOfBirthBS, sr.DateOfBirthAD,
       sr.GenderId, sr.ContactNumber, sr.Email
INTO #toInsert
FROM legacy.StudentAdmission la
JOIN legacy.StudentRegistrationMap rm ON rm.LegacyId = la.StudentRegistrationID
JOIN dbo.StudentRegistrations sr ON sr.Id = rm.NewId
LEFT JOIN legacy.Batch lb ON lb.BatchID = la.BatchID
LEFT JOIN legacy.AcademicYearMap aym ON aym.LegacyId = lb.AcademicYearID AND aym.TenantId = sr.TenantId
WHERE NOT EXISTS (SELECT 1 FROM legacy.StudentAdmissionMap m WHERE m.LegacyId = la.StudentAdmissionID);

CREATE TABLE #admissionIds (LegacyId int NOT NULL, NewId int NOT NULL);

MERGE INTO dbo.StudentAdmissions AS t
USING #toInsert AS s ON 1 = 0
WHEN NOT MATCHED THEN
    INSERT (TenantId, ProgramsId, CollegeId, AdmissionDate, IsCompleted, IsActive, HasFeeExemption,
            AcademicYearId, BatchId, FirstName, MiddleName, LastName, NepaliName, DateOfBirthBS, DateOfBirthAD,
            GenderId, ContactNumber, Email, CreatedBy, CreatedDate)
    VALUES (s.TenantId, s.ProgramID, s.CollegeID, s.AdmissionDate, s.IsCompleted, s.IsActive, 0,
            s.AcademicYearId, CASE WHEN EXISTS (SELECT 1 FROM dbo.Batches b WHERE b.Id = s.BatchID) THEN s.BatchID END,
            s.FirstName, s.MiddleName, s.LastName, s.NepaliName, s.DateOfBirthBS, s.DateOfBirthAD,
            s.GenderId, s.ContactNumber, s.Email, 'legacy import 03b', SYSUTCDATETIME())
OUTPUT s.LegacyId, inserted.Id INTO #admissionIds (LegacyId, NewId);

DECLARE @inserted int = (SELECT COUNT(*) FROM #admissionIds);

INSERT INTO legacy.StudentAdmissionMap (LegacyId, NewId, MatchedBy)
SELECT LegacyId, NewId, 'inserted' FROM #admissionIds;

DECLARE @note nvarchar(200) = 'LegacyStudentAdmissionId column absent: legacy ids kept in the map only.';
IF COL_LENGTH('dbo.StudentAdmissions', 'LegacyStudentAdmissionId') IS NOT NULL
BEGIN
    EXEC(N'UPDATE sa SET sa.LegacyStudentAdmissionId = m.LegacyId
           FROM dbo.StudentAdmissions sa JOIN legacy.StudentAdmissionMap m ON m.NewId = sa.Id
           WHERE sa.LegacyStudentAdmissionId IS NULL;');
    SET @note = 'LegacyStudentAdmissionId set on every mapped admission.';
END;

-- 4. A registration that points at no admission gets the student's latest legacy admission.
;WITH latest AS (
    SELECT la.StudentRegistrationID, m.NewId,
           ROW_NUMBER() OVER (PARTITION BY la.StudentRegistrationID ORDER BY la.IsActive DESC, la.AdmissionDate DESC, la.StudentAdmissionID DESC) rn
    FROM legacy.StudentAdmission la
    JOIN legacy.StudentAdmissionMap m ON m.LegacyId = la.StudentAdmissionID)
UPDATE sr SET sr.StudentAdmissionId = l.NewId
FROM dbo.StudentRegistrations sr
JOIN legacy.StudentRegistrationMap rm ON rm.NewId = sr.Id
JOIN latest l ON l.StudentRegistrationID = rm.LegacyId AND l.rn = 1
WHERE sr.StudentAdmissionId IS NULL;

DECLARE @linked int = @@ROWCOUNT;
DECLARE @unmapped int = (SELECT COUNT(*) FROM legacy.StudentAdmission la WHERE NOT EXISTS (SELECT 1 FROM legacy.StudentAdmissionMap m WHERE m.LegacyId = la.StudentAdmissionID));
DECLARE @orphans int = (SELECT COUNT(*) FROM dbo.StudentAdmissions sa WHERE NOT EXISTS (SELECT 1 FROM dbo.StudentRegistrations sr WHERE sr.StudentAdmissionId = sa.Id) AND NOT EXISTS (SELECT 1 FROM legacy.StudentAdmissionMap m WHERE m.NewId = sa.Id));

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('3', '03b_StudentAdmissions', @started, SYSUTCDATETIME(), @inserted,
        CONCAT('Admissions inserted: ', @inserted, '; registrations linked: ', @linked,
               '; legacy admissions unmapped: ', @unmapped,
               '; pre-existing admissions that name no student and stay unmapped: ', @orphans, '. ', @note));

IF OBJECT_ID('tempdb..#toInsert') IS NOT NULL DROP TABLE #toInsert;
IF OBJECT_ID('tempdb..#admissionIds') IS NOT NULL DROP TABLE #admissionIds;
COMMIT;

SELECT 'StudentAdmissions' AS What, (SELECT COUNT(*) FROM dbo.StudentAdmissions) AS Rows_, @inserted AS Inserted, @linked AS RegistrationsLinked,
       @unmapped AS LegacyUnmapped, @orphans AS UnattributableExisting,
       (SELECT COUNT(*) FROM legacy.StudentAdmissionMap WHERE MatchedBy = 'registration+program') AS MappedByLink,
       (SELECT COUNT(*) FROM legacy.StudentAdmissionMap WHERE MatchedBy = 'inserted') AS MappedByInsert;
