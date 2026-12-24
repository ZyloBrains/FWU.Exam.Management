-- Phase 3, step 3.4: permanent addresses and the district and local level of each student.
-- Reads:  legacy.StudentRegistration (DistrictID, LocalLevelID, WardNo, FullAddress),
--         legacy.DistrictMap, legacy.LocalLevelMap, legacy.StudentRegistrationMap.
-- Writes: dbo.Addresses, one permanent address per mapped student that has none and whose
--         legacy local level maps (LocalLevelId is required); StudentRegistrations.PermanentAddressId,
--         DistrictId and LocalLevelId where they were null; legacy.ImportRun.
-- Never:  changes an existing address or an address already linked.
-- Re-run: students with a PermanentAddressId are skipped.
-- Note:   students whose legacy local level is unknown or does not map keep their FullAddress
--         text out of Addresses (counted in the summary); FWUEMIS DistrictID and LocalLevelID
--         are still copied to the registration where they map.
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
-- Temp tables of an earlier script in the same session must not linger (batch compile would see them).
IF OBJECT_ID('tempdb..#addr') IS NOT NULL DROP TABLE #addr;
IF OBJECT_ID('tempdb..#addressIds') IS NOT NULL DROP TABLE #addressIds;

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

-- Top up the reference maps where 00_CreateLegacyMaps.sql matched by exact name only:
-- the seven districts FWUEMIS spells differently, then local levels by name within the
-- mapped district, then by a name that is unique in the whole table.
INSERT INTO legacy.DistrictMap (LegacyId, NewId, MatchedBy)
SELECT ld.DistrictID, d.Id, 'renamed'
FROM legacy.District ld
JOIN dbo.Districts d ON d.DistrictName = CASE ld.DistrictName
    WHEN 'Chitawan' THEN 'Chitwan' WHEN 'Dhanusa' THEN 'Dhanusha' WHEN 'Tanahu' THEN 'Tanahun'
    WHEN 'Nawalparasi East' THEN 'Nawalparasi West' WHEN 'Kapilbastu' THEN 'Kapilvastu'
    WHEN 'East Rukum' THEN 'Eastern Rukum' WHEN 'West Rukum' THEN 'Western Rukum' ELSE ld.DistrictName END
WHERE NOT EXISTS (SELECT 1 FROM legacy.DistrictMap m WHERE m.LegacyId = ld.DistrictID);
DECLARE @districtsAdded int = @@ROWCOUNT;

INSERT INTO legacy.LocalLevelMap (LegacyId, NewId, MatchedBy)
SELECT l.LocalLevelID, MIN(ll.Id), 'name+district'
FROM legacy.LocalLevel l
JOIN legacy.DistrictMap dm ON dm.LegacyId = l.DistrictID
JOIN dbo.LocalLevels ll ON ll.LocalLevelName = l.LocalLevelName AND ll.DistrictId = dm.NewId
WHERE NOT EXISTS (SELECT 1 FROM legacy.LocalLevelMap m WHERE m.LegacyId = l.LocalLevelID)
GROUP BY l.LocalLevelID;

INSERT INTO legacy.LocalLevelMap (LegacyId, NewId, MatchedBy)
SELECT l.LocalLevelID, MIN(ll.Id), 'name'
FROM legacy.LocalLevel l
JOIN dbo.LocalLevels ll ON ll.LocalLevelName = l.LocalLevelName
WHERE NOT EXISTS (SELECT 1 FROM legacy.LocalLevelMap m WHERE m.LegacyId = l.LocalLevelID)
GROUP BY l.LocalLevelID
HAVING COUNT(DISTINCT ll.Id) = 1;
DECLARE @localLevelsMapped int = (SELECT COUNT(*) FROM legacy.LocalLevelMap);

SELECT sr.Id AS StudentRegistrationId, llm.NewId AS LocalLevelId, ls.WardNo,
       NULLIF(LEFT(LTRIM(RTRIM(ls.FullAddress)), 500), '') AS FullAddress
INTO #addr
FROM legacy.StudentRegistration ls
JOIN legacy.StudentRegistrationMap rm ON rm.LegacyId = ls.StudentRegistrationID
JOIN dbo.StudentRegistrations sr ON sr.Id = rm.NewId
JOIN legacy.LocalLevelMap llm ON llm.LegacyId = ls.LocalLevelID
WHERE sr.PermanentAddressId IS NULL;

CREATE TABLE #addressIds (StudentRegistrationId int NOT NULL, AddressId int NOT NULL);

MERGE INTO dbo.Addresses AS t
USING #addr AS s ON 1 = 0
WHEN NOT MATCHED THEN
    INSERT (LocalLevelId, WardNumber, FullAddress, AddressType, IsActive)
    VALUES (s.LocalLevelId, s.WardNo, s.FullAddress, 1 /* Permanent */, 1)
OUTPUT s.StudentRegistrationId, inserted.Id INTO #addressIds (StudentRegistrationId, AddressId);

UPDATE sr SET sr.PermanentAddressId = i.AddressId
FROM dbo.StudentRegistrations sr JOIN #addressIds i ON i.StudentRegistrationId = sr.Id;

DECLARE @inserted int = (SELECT COUNT(*) FROM #addressIds);

UPDATE sr SET sr.DistrictId = dm.NewId
FROM dbo.StudentRegistrations sr
JOIN legacy.StudentRegistrationMap rm ON rm.NewId = sr.Id
JOIN legacy.StudentRegistration ls ON ls.StudentRegistrationID = rm.LegacyId
JOIN legacy.DistrictMap dm ON dm.LegacyId = ls.DistrictID
WHERE sr.DistrictId IS NULL;
DECLARE @districts int = @@ROWCOUNT;

UPDATE sr SET sr.LocalLevelId = llm.NewId
FROM dbo.StudentRegistrations sr
JOIN legacy.StudentRegistrationMap rm ON rm.NewId = sr.Id
JOIN legacy.StudentRegistration ls ON ls.StudentRegistrationID = rm.LegacyId
JOIN legacy.LocalLevelMap llm ON llm.LegacyId = ls.LocalLevelID
WHERE sr.LocalLevelId IS NULL;
DECLARE @locals int = @@ROWCOUNT;

DECLARE @textOnly int = (SELECT COUNT(*) FROM legacy.StudentRegistration ls
    JOIN legacy.StudentRegistrationMap rm ON rm.LegacyId = ls.StudentRegistrationID
    JOIN dbo.StudentRegistrations sr ON sr.Id = rm.NewId
    WHERE NULLIF(LTRIM(RTRIM(ls.FullAddress)), '') IS NOT NULL AND sr.PermanentAddressId IS NULL);

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('3', '03d_StudentAddresses', @started, SYSUTCDATETIME(), @inserted,
        CONCAT('Districts added to the map: ', @districtsAdded, '; local levels mapped in all: ', @localLevelsMapped, '; addresses inserted and linked: ', @inserted, '; DistrictId set: ', @districts, '; LocalLevelId set: ', @locals,
               '; students with an address text but no mappable local level (not stored): ', @textOnly));

IF OBJECT_ID('tempdb..#addr') IS NOT NULL DROP TABLE #addr;
IF OBJECT_ID('tempdb..#addressIds') IS NOT NULL DROP TABLE #addressIds;
COMMIT;

SELECT 'Addresses' AS What, (SELECT COUNT(*) FROM dbo.Addresses) AS Rows_, @inserted AS Inserted,
       @districts AS DistrictIdSet, @locals AS LocalLevelIdSet, @textOnly AS AddressTextNotStored;
