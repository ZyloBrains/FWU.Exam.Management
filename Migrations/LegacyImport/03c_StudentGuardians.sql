-- Phase 3, step 3.3: father and mother names.
-- Reads:  legacy.StudentRegistration (FatherName, MotherName), legacy.StudentRegistrationMap.
-- Writes: dbo.StudentGuardians, one row per mapped student that has none yet and has a father
--         or mother name (GuardianName is required: the father's name, else the mother's),
--         legacy.ImportRun.
-- Never:  changes an existing guardian row.
-- Re-run: students that already have a guardian row are skipped.
-- Note:   FWUEMIS also holds FatherNameNep and MotherNameNep; StudentGuardians has no Nepali
--         name columns, so those two are not imported (counts in the summary).
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();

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

INSERT INTO dbo.StudentGuardians (TenantId, StudentRegistrationId, FatherName, MotherName, GuardianName, RelationWithStudent, CreatedBy, CreatedDate)
SELECT sr.TenantId, sr.Id,
       LEFT(ISNULL(NULLIF(LTRIM(RTRIM(ls.FatherName)), ''), ''), 50),
       LEFT(ISNULL(NULLIF(LTRIM(RTRIM(ls.MotherName)), ''), ''), 50),
       LEFT(COALESCE(NULLIF(LTRIM(RTRIM(ls.FatherName)), ''), NULLIF(LTRIM(RTRIM(ls.MotherName)), '')), 50),
       CASE WHEN NULLIF(LTRIM(RTRIM(ls.FatherName)), '') IS NOT NULL THEN 'Father' ELSE 'Mother' END,
       'legacy import 03c', SYSUTCDATETIME()
FROM legacy.StudentRegistration ls
JOIN legacy.StudentRegistrationMap rm ON rm.LegacyId = ls.StudentRegistrationID
JOIN dbo.StudentRegistrations sr ON sr.Id = rm.NewId
WHERE (NULLIF(LTRIM(RTRIM(ls.FatherName)), '') IS NOT NULL OR NULLIF(LTRIM(RTRIM(ls.MotherName)), '') IS NOT NULL)
  AND NOT EXISTS (SELECT 1 FROM dbo.StudentGuardians g WHERE g.StudentRegistrationId = sr.Id);

DECLARE @inserted int = @@ROWCOUNT;
DECLARE @nepali int = (SELECT COUNT(*) FROM legacy.StudentRegistration WHERE NULLIF(LTRIM(RTRIM(FatherNameNep)), '') IS NOT NULL OR NULLIF(LTRIM(RTRIM(MotherNameNep)), '') IS NOT NULL);

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('3', '03c_StudentGuardians', @started, SYSUTCDATETIME(), @inserted,
        CONCAT('Guardian rows inserted: ', @inserted, '; students with Nepali parent names not imported (no column): ', @nepali));

COMMIT;

SELECT 'StudentGuardians' AS What, (SELECT COUNT(*) FROM dbo.StudentGuardians) AS Rows_, @inserted AS Inserted, @nepali AS NepaliParentNamesSkipped;
