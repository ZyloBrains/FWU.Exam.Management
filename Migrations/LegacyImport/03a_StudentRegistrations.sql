-- Phase 3, step 3.1: the legacy student registrations that are missing here (expected 10),
-- and the student registration map.
-- Reads:  legacy.StudentRegistration, legacy.StudentAdmission, legacy.Faculty, legacy.Nationality,
--         the maps (gender, ethnic group, academic year, district, local level).
-- Writes: dbo.StudentRegistrations (inserts only, with IDENTITY_INSERT so the FWUEMIS id is
--         kept), legacy.StudentRegistrationMap (one row per legacy registration, MatchedBy 'id'),
--         legacy.ImportRun.
-- Never:  updates or deletes an existing registration.
-- Re-run: a registration already present is skipped; the map only gains rows it lacks.
-- Run in the application database (FUExamsDb locally; production after Phase 0 staged legacy.*).
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
-- Temp tables of an earlier script in the same session must not linger (batch compile would see them).
IF OBJECT_ID('tempdb..#latest') IS NOT NULL DROP TABLE #latest;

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

DECLARE @engineering int = (SELECT TOP 1 FacultyID FROM legacy.Faculty WHERE FacultyCode = 'L091');
DECLARE @otherGender int = (SELECT TOP 1 Id FROM dbo.Genders WHERE GenderName = 'Other');
DECLARE @category int = COALESCE((SELECT TOP 1 Id FROM dbo.StudentCategories WHERE StudentCategoryName IN ('Regular','General') ORDER BY CASE StudentCategoryName WHEN 'Regular' THEN 0 ELSE 1 END),
                                 (SELECT MIN(Id) FROM dbo.StudentCategories));
DECLARE @nationality nvarchar(100) = (SELECT TOP 1 NationalityName FROM legacy.Nationality WHERE IsDefault = 1);

-- The latest active admission of each student decides the program.
;WITH latest AS (
    SELECT la.StudentRegistrationID, la.ProgramID,
           ROW_NUMBER() OVER (PARTITION BY la.StudentRegistrationID ORDER BY la.IsActive DESC, la.AdmissionDate DESC, la.StudentAdmissionID DESC) rn
    FROM legacy.StudentAdmission la)
SELECT * INTO #latest FROM latest WHERE rn = 1;

SET IDENTITY_INSERT dbo.StudentRegistrations ON;

INSERT INTO dbo.StudentRegistrations
    (Id, TenantId, LevelId, CollegeId, FacultyId, ProgramId, RegistrationNumber,
     FirstName, MiddleName, LastName, NepaliName, ContactNumber, Email,
     DateOfBirthBS, DateOfBirthAD, GenderId, Nationality, IsActive, StudentCategoryId,
     VerifiedDate, EthnicityId, IsRegistrationNumberGenerated, AcademicYearId,
     DistrictId, LocalLevelId, StudentRegistrationIndex)
SELECT
    sr.StudentRegistrationID,
    CASE WHEN sr.FacultyID = @engineering THEN 2 ELSE 1 END,
    sr.LevelID, sr.CollegeID, sr.FacultyID, l.ProgramID, sr.RegistrationNo,
    LEFT(sr.FirstName, 80), NULLIF(LEFT(sr.MiddleName, 30), ''), LEFT(sr.LastName, 30),
    NULLIF(sr.FullNameNepali, ''), NULLIF(LEFT(sr.ContactNo, 30), ''), NULLIF(LEFT(sr.Email, 100), ''),
    sr.BirthDateBS, CONVERT(nvarchar(10), sr.BirthDateAD, 23),
    COALESCE(gm.NewId, @otherGender), @nationality, sr.IsActive, @category,
    sr.CreatedDate, em.NewId, 1,
    COALESCE(aym.NewId, (SELECT TOP 1 ay.Id FROM dbo.AcademicYears ay WHERE ay.Id = sr.AcademicYearID)),
    dm.NewId, llm.NewId, sr.StudentRegistrationIndex
FROM legacy.StudentRegistration sr
LEFT JOIN #latest l ON l.StudentRegistrationID = sr.StudentRegistrationID
LEFT JOIN legacy.GenderMap gm ON gm.LegacyId = sr.GenderID
LEFT JOIN legacy.EthnicGroupMap em ON em.LegacyId = sr.EthnicGroupID
LEFT JOIN legacy.AcademicYearMap aym ON aym.LegacyId = sr.AcademicYearID AND aym.TenantId = CASE WHEN sr.FacultyID = @engineering THEN 2 ELSE 1 END
LEFT JOIN legacy.DistrictMap dm ON dm.LegacyId = sr.DistrictID
LEFT JOIN legacy.LocalLevelMap llm ON llm.LegacyId = sr.LocalLevelID
WHERE NOT EXISTS (SELECT 1 FROM dbo.StudentRegistrations x WHERE x.Id = sr.StudentRegistrationID)
  AND EXISTS (SELECT 1 FROM dbo.AcademicYears ay WHERE ay.Id = COALESCE(aym.NewId, sr.AcademicYearID));

DECLARE @inserted int = @@ROWCOUNT;
SET IDENTITY_INSERT dbo.StudentRegistrations OFF;

INSERT INTO legacy.StudentRegistrationMap (LegacyId, NewId, MatchedBy)
SELECT sr.StudentRegistrationID, sr.StudentRegistrationID, 'id'
FROM legacy.StudentRegistration sr
JOIN dbo.StudentRegistrations x ON x.Id = sr.StudentRegistrationID
WHERE NOT EXISTS (SELECT 1 FROM legacy.StudentRegistrationMap m WHERE m.LegacyId = sr.StudentRegistrationID);

DECLARE @unmapped int = (SELECT COUNT(*) FROM legacy.StudentRegistration sr WHERE NOT EXISTS (SELECT 1 FROM dbo.StudentRegistrations x WHERE x.Id = sr.StudentRegistrationID));

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('3', '03a_StudentRegistrations', @started, SYSUTCDATETIME(), @inserted,
        CONCAT('Registrations inserted: ', @inserted, '; legacy registrations still missing: ', @unmapped,
               '; map rows: ', (SELECT COUNT(*) FROM legacy.StudentRegistrationMap)));

IF OBJECT_ID('tempdb..#latest') IS NOT NULL DROP TABLE #latest;
COMMIT;

SELECT 'StudentRegistrations' AS What, (SELECT COUNT(*) FROM dbo.StudentRegistrations) AS Rows_, @inserted AS Inserted, @unmapped AS StillMissing,
       (SELECT COUNT(*) FROM legacy.StudentRegistrationMap) AS Mapped;
