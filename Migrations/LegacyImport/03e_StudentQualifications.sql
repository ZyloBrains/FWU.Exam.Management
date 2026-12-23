-- Phase 3, step 3.5: previous qualifications.
-- Reads:  legacy.StudentQualification, legacy.StudentRegistration (the SLC/HSS/Bachelor/Master
--         board, year, symbol and division columns), legacy.BoardMap, legacy.PreviousLevelMap,
--         legacy.StudentRegistrationMap.
-- Writes: dbo.StudentQualifications: (1) the legacy rows missing by id (IDENTITY_INSERT, expected
--         235) and their map rows; (2) one row per student and level derived from the flat
--         columns where the student has no row for that level yet. legacy.ImportRun.
-- Never:  changes an existing qualification row.
-- Re-run: rows present by id and levels already covered are skipped.
-- Note:   231 of the 235 legacy rows missing by id have StudentRegistrationID 0 in FWUEMIS (no
--         student); they are orphans and are not imported (counted in the summary).
-- Board names in the flat columns are free text; they are matched as follows and the original
-- text is kept in InstituteName: SEE, SLC, SLC/SEE, SEE Board -> SEE; NEB, NEB Board, HSEB,
-- HSEB/NEB, NEEB -> NEB; TU, Tribhuvan University -> TU; KU -> KU; PU -> PU; NSU -> NSU;
-- MWU -> MWU; anything else -> Other. Levels: SLC columns -> 'SLC/SEE', HSS -> '+2 or Equivalent',
-- Bachelor -> 'Bachelor or Equivalent', Master -> 'Master or Equivalent' (both tables use these
-- four names with the same ids). The FWUEMIS "division" columns mostly hold a GPA such as 2.6;
-- a numeric value is stored in Percentage as the number given, text such as 'II' or 'pass' in Remarks.
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();
-- Temp tables of an earlier script in the same session must not linger (batch compile would see them).
IF OBJECT_ID('tempdb..#derived') IS NOT NULL DROP TABLE #derived;
IF OBJECT_ID('tempdb..#otherBoards') IS NOT NULL DROP TABLE #otherBoards;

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

DECLARE @otherBoard int = (SELECT TOP 1 Id FROM dbo.Boards WHERE BoardName = 'Other');

-- 1. Legacy qualification rows missing by id.
SET IDENTITY_INSERT dbo.StudentQualifications ON;

INSERT INTO dbo.StudentQualifications
    (Id, TenantId, StudentRegistrationId, BoardId, PreviousLevelId, InstituteName, PassedYear, Specialization,
     Percentage, Remarks, IsHigherDegree, IsActive, ExamRollNumber)
SELECT lq.StudentQualificationID, sr.TenantId, sr.Id,
       COALESCE(bm.NewId, @otherBoard), plm.NewId,
       LEFT(ISNULL(NULLIF(LTRIM(RTRIM(lq.InstituteName)), ''), '-'), 255),
       NULLIF(LEFT(lq.PassedYear, 50), ''), NULLIF(LEFT(lq.Specialization, 255), ''),
       CASE WHEN TRY_CONVERT(decimal(5,2), lq.Percentage) BETWEEN 0 AND 999.99 THEN TRY_CONVERT(decimal(5,2), lq.Percentage) END,
       LEFT(COALESCE(NULLIF(lq.Remarks, ''), CASE WHEN TRY_CONVERT(decimal(5,2), lq.Percentage) IS NULL THEN NULLIF(lq.Percentage, '') END), 50),
       ISNULL(lq.IsHigherDegree, 0), lq.IsActive, NULLIF(LEFT(lq.PassedSymbolNo, 500), '')
FROM legacy.StudentQualification lq
JOIN legacy.StudentRegistrationMap rm ON rm.LegacyId = lq.StudentRegistrationID
JOIN dbo.StudentRegistrations sr ON sr.Id = rm.NewId
JOIN legacy.PreviousLevelMap plm ON plm.LegacyId = lq.PreviousLevelID
LEFT JOIN legacy.BoardMap bm ON bm.LegacyId = lq.BoardID
WHERE NOT EXISTS (SELECT 1 FROM dbo.StudentQualifications q WHERE q.Id = lq.StudentQualificationID);

DECLARE @byId int = @@ROWCOUNT;
SET IDENTITY_INSERT dbo.StudentQualifications OFF;

INSERT INTO legacy.StudentQualificationMap (LegacyId, NewId, MatchedBy)
SELECT lq.StudentQualificationID, lq.StudentQualificationID, 'id'
FROM legacy.StudentQualification lq
JOIN dbo.StudentQualifications q ON q.Id = lq.StudentQualificationID
WHERE NOT EXISTS (SELECT 1 FROM legacy.StudentQualificationMap m WHERE m.LegacyId = lq.StudentQualificationID);

-- 2. Rows derived from the flat columns of the registration.
;WITH flat AS (
    SELECT rm.NewId AS StudentRegistrationId, sr.TenantId, 'SLC/SEE' AS LevelName, ls.SLCBoard AS Board, CONVERT(nvarchar(50), ls.SLCPassedYear) AS PassedYear, ls.SLCSymbolNo AS SymbolNo, ls.SLCDivision AS Division
    FROM legacy.StudentRegistration ls JOIN legacy.StudentRegistrationMap rm ON rm.LegacyId = ls.StudentRegistrationID JOIN dbo.StudentRegistrations sr ON sr.Id = rm.NewId
    UNION ALL
    SELECT rm.NewId, sr.TenantId, '+2 or Equivalent', ls.HSSBoard, CONVERT(nvarchar(50), ls.HSSPassedYear), ls.HSSSymbolNo, ls.HSSDivision
    FROM legacy.StudentRegistration ls JOIN legacy.StudentRegistrationMap rm ON rm.LegacyId = ls.StudentRegistrationID JOIN dbo.StudentRegistrations sr ON sr.Id = rm.NewId
    UNION ALL
    SELECT rm.NewId, sr.TenantId, 'Bachelor or Equivalent', ls.BachelorBoard, CONVERT(nvarchar(50), ls.BachelorPassedYear), ls.BachelorSymbolNo, ls.BachelorDivision
    FROM legacy.StudentRegistration ls JOIN legacy.StudentRegistrationMap rm ON rm.LegacyId = ls.StudentRegistrationID JOIN dbo.StudentRegistrations sr ON sr.Id = rm.NewId
    UNION ALL
    SELECT rm.NewId, sr.TenantId, 'Master or Equivalent', ls.MasterBoard, ls.MasterPassedYear, ls.MasterSymbolNo, ls.MasterDivision
    FROM legacy.StudentRegistration ls JOIN legacy.StudentRegistrationMap rm ON rm.LegacyId = ls.StudentRegistrationID JOIN dbo.StudentRegistrations sr ON sr.Id = rm.NewId),
cleaned AS (
    SELECT StudentRegistrationId, TenantId, LevelName,
           NULLIF(LTRIM(RTRIM(Board)), '') AS Board, NULLIF(LTRIM(RTRIM(PassedYear)), '') AS PassedYear,
           NULLIF(LTRIM(RTRIM(SymbolNo)), '') AS SymbolNo, NULLIF(LTRIM(RTRIM(Division)), '') AS Division
    FROM flat)
SELECT c.*,
       pl.Id AS PreviousLevelId,
       CASE UPPER(c.Board)
            WHEN 'SEE' THEN 'SEE' WHEN 'SLC' THEN 'SEE' WHEN 'SLC/SEE' THEN 'SEE' WHEN 'SEE BOARD' THEN 'SEE'
            WHEN 'NEB' THEN 'NEB' WHEN 'NEB BOARD' THEN 'NEB' WHEN 'HSEB' THEN 'NEB' WHEN 'HSEB/NEB' THEN 'NEB' WHEN 'NEEB' THEN 'NEB'
            WHEN 'TU' THEN 'TU' WHEN 'TRIBHUVAN UNIVERSITY' THEN 'TU'
            WHEN 'KU' THEN 'KU' WHEN 'PU' THEN 'PU' WHEN 'NSU' THEN 'NSU' WHEN 'MWU' THEN 'MWU'
            ELSE 'Other' END AS BoardName
INTO #derived
FROM cleaned c
JOIN dbo.PreviousLevels pl ON pl.PreviousLevelName = c.LevelName
WHERE (c.Board IS NOT NULL OR c.PassedYear IS NOT NULL OR c.SymbolNo IS NOT NULL)
  AND NOT EXISTS (SELECT 1 FROM dbo.StudentQualifications q WHERE q.StudentRegistrationId = c.StudentRegistrationId AND q.PreviousLevelId = pl.Id);

INSERT INTO dbo.StudentQualifications
    (TenantId, StudentRegistrationId, BoardId, PreviousLevelId, InstituteName, PassedYear, Percentage, Remarks, IsHigherDegree, IsActive, ExamRollNumber)
SELECT d.TenantId, d.StudentRegistrationId, COALESCE(b.Id, @otherBoard), d.PreviousLevelId,
       LEFT(COALESCE(d.Board, d.BoardName), 255),
       LEFT(d.PassedYear, 50),
       CASE WHEN TRY_CONVERT(decimal(5,2), d.Division) BETWEEN 0 AND 999.99 THEN TRY_CONVERT(decimal(5,2), d.Division) END,
       LEFT(CASE WHEN d.Division IS NOT NULL AND TRY_CONVERT(decimal(5,2), d.Division) IS NULL THEN 'Division: ' + d.Division ELSE 'From FWUEMIS registration' END, 50),
       CASE WHEN d.LevelName LIKE 'Master%' THEN 1 ELSE 0 END, 1,
       LEFT(d.SymbolNo, 500)
FROM #derived d
LEFT JOIN dbo.Boards b ON b.BoardName = d.BoardName;

DECLARE @derived int = @@ROWCOUNT;

-- Board texts that fell into 'Other', for the report.
SELECT TOP 40 d.Board, COUNT(*) AS Students INTO #otherBoards FROM #derived d WHERE d.BoardName = 'Other' AND d.Board IS NOT NULL GROUP BY d.Board ORDER BY COUNT(*) DESC;

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('3', '03e_StudentQualifications', @started, SYSUTCDATETIME(), @byId + @derived,
        CONCAT('Legacy rows inserted by id: ', @byId, '; rows derived from the flat columns: ', @derived,
               '; distinct board texts mapped to Other: ', (SELECT COUNT(DISTINCT Board) FROM #derived WHERE BoardName = 'Other' AND Board IS NOT NULL)));

COMMIT;

SELECT 'StudentQualifications' AS What, (SELECT COUNT(*) FROM dbo.StudentQualifications) AS Rows_, @byId AS InsertedById, @derived AS DerivedFromFlatColumns,
       (SELECT COUNT(*) FROM legacy.StudentQualificationMap) AS Mapped,
       (SELECT COUNT(*) FROM legacy.StudentQualification lq WHERE NOT EXISTS (SELECT 1 FROM legacy.StudentRegistrationMap rm WHERE rm.LegacyId = lq.StudentRegistrationID)) AS LegacyOrphansSkipped;
SELECT 'Board texts mapped to Other' AS What, Board, Students FROM #otherBoards ORDER BY Students DESC;
IF OBJECT_ID('tempdb..#derived') IS NOT NULL DROP TABLE #derived;
IF OBJECT_ID('tempdb..#otherBoards') IS NOT NULL DROP TABLE #otherBoards;
