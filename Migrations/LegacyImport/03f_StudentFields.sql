-- Phase 3, step 3.6: the remaining FWUEMIS fields of a student.
-- Reads:  legacy.StudentRegistration, legacy.EthnicGroupMap, legacy.Nationality, legacy.StudentRegistrationMap.
-- Writes: dbo.StudentRegistrations: NepaliName, EthnicityId and Nationality where null; and,
--         only when the Phase 1 columns exist (checked with COL_LENGTH), HasSubmittedMigration,
--         MigrationIssuedDateBs, OldRegistrationNumber and Remarks where null. legacy.ImportRun.
-- Never:  overwrites a value already present.
-- Re-run: only null columns are filled, so a second run changes nothing.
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

DECLARE @nationality nvarchar(100) = (SELECT TOP 1 NationalityName FROM legacy.Nationality WHERE IsDefault = 1);

UPDATE sr SET sr.NepaliName = LEFT(ls.FullNameNepali, 100)
FROM dbo.StudentRegistrations sr JOIN legacy.StudentRegistrationMap rm ON rm.NewId = sr.Id JOIN legacy.StudentRegistration ls ON ls.StudentRegistrationID = rm.LegacyId
WHERE sr.NepaliName IS NULL AND NULLIF(LTRIM(RTRIM(ls.FullNameNepali)), '') IS NOT NULL;
DECLARE @nepali int = @@ROWCOUNT;

UPDATE sr SET sr.EthnicityId = em.NewId
FROM dbo.StudentRegistrations sr JOIN legacy.StudentRegistrationMap rm ON rm.NewId = sr.Id JOIN legacy.StudentRegistration ls ON ls.StudentRegistrationID = rm.LegacyId
JOIN legacy.EthnicGroupMap em ON em.LegacyId = ls.EthnicGroupID
WHERE sr.EthnicityId IS NULL;
DECLARE @ethnic int = @@ROWCOUNT;

UPDATE sr SET sr.Nationality = @nationality
FROM dbo.StudentRegistrations sr JOIN legacy.StudentRegistrationMap rm ON rm.NewId = sr.Id JOIN legacy.StudentRegistration ls ON ls.StudentRegistrationID = rm.LegacyId
WHERE sr.Nationality IS NULL AND ls.NationalityID IS NOT NULL AND @nationality IS NOT NULL;
DECLARE @nat int = @@ROWCOUNT;

DECLARE @extra int = 0;
DECLARE @note nvarchar(300) = 'Phase 1 columns (HasSubmittedMigration, MigrationIssuedDateBs, OldRegistrationNumber, Remarks) absent: not written.';
IF COL_LENGTH('dbo.StudentRegistrations', 'HasSubmittedMigration') IS NOT NULL
   AND COL_LENGTH('dbo.StudentRegistrations', 'MigrationIssuedDateBs') IS NOT NULL
   AND COL_LENGTH('dbo.StudentRegistrations', 'OldRegistrationNumber') IS NOT NULL
   AND COL_LENGTH('dbo.StudentRegistrations', 'Remarks') IS NOT NULL
BEGIN
    DECLARE @sql nvarchar(max) = N'
    UPDATE sr SET
        sr.HasSubmittedMigration = CASE WHEN sr.HasSubmittedMigration = 0 AND ls.HasSubmittedMigration = 1 THEN 1 ELSE sr.HasSubmittedMigration END,
        sr.MigrationIssuedDateBs = COALESCE(sr.MigrationIssuedDateBs, NULLIF(LEFT(ls.MigrationIssuedDate, 20), '''')),
        sr.OldRegistrationNumber = COALESCE(sr.OldRegistrationNumber, NULLIF(LEFT(ls.OldRegId, 100), '''')),
        sr.Remarks = COALESCE(sr.Remarks, NULLIF(LEFT(ls.Remarks, 255), ''''))
    FROM dbo.StudentRegistrations sr
    JOIN legacy.StudentRegistrationMap rm ON rm.NewId = sr.Id
    JOIN legacy.StudentRegistration ls ON ls.StudentRegistrationID = rm.LegacyId
    WHERE (ls.HasSubmittedMigration = 1 AND sr.HasSubmittedMigration = 0)
       OR (sr.MigrationIssuedDateBs IS NULL AND NULLIF(ls.MigrationIssuedDate, '''') IS NOT NULL)
       OR (sr.OldRegistrationNumber IS NULL AND NULLIF(ls.OldRegId, '''') IS NOT NULL)
       OR (sr.Remarks IS NULL AND NULLIF(ls.Remarks, '''') IS NOT NULL);
    SET @n = @@ROWCOUNT;';
    EXEC sp_executesql @sql, N'@n int OUTPUT', @n = @extra OUTPUT;
    SET @note = CONCAT('Phase 1 columns written on ', @extra, ' registrations.');
END;

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('3', '03f_StudentFields', @started, SYSUTCDATETIME(), @nepali + @ethnic + @nat + @extra,
        CONCAT('NepaliName set: ', @nepali, '; EthnicityId set: ', @ethnic, '; Nationality set: ', @nat, '. ', @note));

COMMIT;

SELECT 'StudentRegistrations fields' AS What, @nepali AS NepaliNameSet, @ethnic AS EthnicitySet, @nat AS NationalitySet, @extra AS Phase1ColumnsSet, @note AS Note;
