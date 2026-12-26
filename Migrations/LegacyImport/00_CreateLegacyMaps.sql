-- FWUEMIS import, Phase 0: the legacy schema's bookkeeping tables.
-- Creates (when missing) legacy.ImportRun and the id map tables every import script writes
-- to, and fills the reference maps that need no decision: districts (with the seven renames),
-- local levels, boards, previous levels, ethnic groups, genders and academic years.
-- Reads only legacy.* staging tables (loaded by Load-LegacyStaging.ps1) and the application's
-- reference tables. Adds rows to legacy.* only; never changes or deletes an application row.
-- Safe to run twice: existing tables are kept and existing map rows are not inserted again.
-- Run inside the target database (Azure SQL has no cross-database queries).
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

IF SCHEMA_ID(N'legacy') IS NULL EXEC(N'CREATE SCHEMA [legacy]');
GO

------------------------------------------------------------------------------------------------
-- Bookkeeping
------------------------------------------------------------------------------------------------
IF OBJECT_ID(N'legacy.ImportRun') IS NULL
CREATE TABLE legacy.ImportRun (
    RunId        int IDENTITY(1,1) NOT NULL CONSTRAINT PK_legacy_ImportRun PRIMARY KEY,
    Phase        nvarchar(20)  NOT NULL,
    Script       nvarchar(100) NOT NULL,
    StartedAt    datetime2     NOT NULL CONSTRAINT DF_legacy_ImportRun_StartedAt DEFAULT SYSUTCDATETIME(),
    FinishedAt   datetime2     NULL,
    RowsAffected int           NULL,
    Notes        nvarchar(max) NULL
);
GO

------------------------------------------------------------------------------------------------
-- Map tables: legacy id -> new id, how it was matched, and the run that wrote it.
------------------------------------------------------------------------------------------------
DECLARE @maps TABLE (Name sysname);
INSERT INTO @maps VALUES
    (N'StudentRegistrationMap'), (N'StudentAdmissionMap'), (N'StudentQualificationMap'),
    (N'ExamScheduleMap'), (N'ExamRegistrationMap'), (N'MarksMap'), (N'PrintedDocumentMap'),
    (N'GraceListDetailMap'), (N'ConvocationMap'), (N'MarksCorrectionMap'),
    (N'DistrictMap'), (N'LocalLevelMap'), (N'BoardMap'),
    (N'PreviousLevelMap'), (N'EthnicGroupMap'), (N'GenderMap'), (N'ExamRollNoCodingMap');

DECLARE @name sysname, @sql nvarchar(max);
DECLARE maps CURSOR LOCAL FAST_FORWARD FOR SELECT Name FROM @maps;
OPEN maps;
FETCH NEXT FROM maps INTO @name;
WHILE @@FETCH_STATUS = 0
BEGIN
    IF OBJECT_ID(N'legacy.' + QUOTENAME(@name)) IS NULL
    BEGIN
        SET @sql = N'CREATE TABLE legacy.' + QUOTENAME(@name) + N' (
    LegacyId  int          NOT NULL CONSTRAINT ' + QUOTENAME(N'PK_legacy_' + @name) + N' PRIMARY KEY,
    NewId     int          NOT NULL,
    MatchedBy nvarchar(50) NULL,
    RunId     int          NULL,
    CreatedAt datetime2    NOT NULL CONSTRAINT ' + QUOTENAME(N'DF_legacy_' + @name + N'_CreatedAt') + N' DEFAULT SYSUTCDATETIME()
);
CREATE INDEX ' + QUOTENAME(N'IX_legacy_' + @name + N'_NewId') + N' ON legacy.' + QUOTENAME(@name) + N' (NewId);';
        EXEC sys.sp_executesql @sql;
    END
    FETCH NEXT FROM maps INTO @name;
END
CLOSE maps; DEALLOCATE maps;

-- SubjectDetailMap: legacy SubjectDetailID -> SubjectOfferingId, with the catalog row it was matched through.
IF OBJECT_ID(N'legacy.SubjectDetailMap') IS NULL
CREATE TABLE legacy.SubjectDetailMap (
    LegacyId         int          NOT NULL CONSTRAINT PK_legacy_SubjectDetailMap PRIMARY KEY,
    NewId            int          NOT NULL,
    SubjectCatalogId int          NULL,
    MatchedBy        nvarchar(50) NULL,
    RunId            int          NULL,
    CreatedAt        datetime2    NOT NULL CONSTRAINT DF_legacy_SubjectDetailMap_CreatedAt DEFAULT SYSUTCDATETIME()
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_legacy_SubjectDetailMap_NewId')
    CREATE INDEX IX_legacy_SubjectDetailMap_NewId ON legacy.SubjectDetailMap (NewId);

-- AcademicYearMap: the same legacy year maps to a different row per tenant.
IF OBJECT_ID(N'legacy.AcademicYearMap') IS NULL
CREATE TABLE legacy.AcademicYearMap (
    LegacyId  int          NOT NULL,
    TenantId  int          NOT NULL,
    NewId     int          NOT NULL,
    MatchedBy nvarchar(50) NULL,
    RunId     int          NULL,
    CreatedAt datetime2    NOT NULL CONSTRAINT DF_legacy_AcademicYearMap_CreatedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT PK_legacy_AcademicYearMap PRIMARY KEY (LegacyId, TenantId)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_legacy_AcademicYearMap_NewId')
    CREATE INDEX IX_legacy_AcademicYearMap_NewId ON legacy.AcademicYearMap (NewId);
GO

------------------------------------------------------------------------------------------------
-- Status view: one row per map with its count.
------------------------------------------------------------------------------------------------
CREATE OR ALTER VIEW legacy.vImportStatus AS
SELECT N'StudentRegistrationMap'  AS MapTable, COUNT(*) AS Rows FROM legacy.StudentRegistrationMap  UNION ALL
SELECT N'StudentAdmissionMap',               COUNT(*) FROM legacy.StudentAdmissionMap               UNION ALL
SELECT N'StudentQualificationMap',           COUNT(*) FROM legacy.StudentQualificationMap           UNION ALL
SELECT N'ExamScheduleMap',                   COUNT(*) FROM legacy.ExamScheduleMap                   UNION ALL
SELECT N'ExamRegistrationMap',               COUNT(*) FROM legacy.ExamRegistrationMap               UNION ALL
SELECT N'SubjectDetailMap',                  COUNT(*) FROM legacy.SubjectDetailMap                  UNION ALL
SELECT N'MarksMap',                          COUNT(*) FROM legacy.MarksMap                          UNION ALL
SELECT N'PrintedDocumentMap',                COUNT(*) FROM legacy.PrintedDocumentMap                UNION ALL
SELECT N'GraceListDetailMap',                COUNT(*) FROM legacy.GraceListDetailMap                UNION ALL
SELECT N'ConvocationMap',                    COUNT(*) FROM legacy.ConvocationMap                    UNION ALL
SELECT N'MarksCorrectionMap',                COUNT(*) FROM legacy.MarksCorrectionMap                UNION ALL
SELECT N'AcademicYearMap',                   COUNT(*) FROM legacy.AcademicYearMap                   UNION ALL
SELECT N'DistrictMap',                       COUNT(*) FROM legacy.DistrictMap                       UNION ALL
SELECT N'LocalLevelMap',                     COUNT(*) FROM legacy.LocalLevelMap                     UNION ALL
SELECT N'BoardMap',                          COUNT(*) FROM legacy.BoardMap                          UNION ALL
SELECT N'PreviousLevelMap',                  COUNT(*) FROM legacy.PreviousLevelMap                  UNION ALL
SELECT N'EthnicGroupMap',                    COUNT(*) FROM legacy.EthnicGroupMap                    UNION ALL
SELECT N'GenderMap',                         COUNT(*) FROM legacy.GenderMap                         UNION ALL
SELECT N'ExamRollNoCodingMap',               COUNT(*) FROM legacy.ExamRollNoCodingMap;
GO

------------------------------------------------------------------------------------------------
-- Reference maps that need no decision.
------------------------------------------------------------------------------------------------
BEGIN TRANSACTION;

DECLARE @run int;
INSERT INTO legacy.ImportRun (Phase, Script) VALUES (N'0', N'00_CreateLegacyMaps.sql');
SET @run = SCOPE_IDENTITY();

-- Districts: the exact name first; only a district with no exact match falls back to the
-- spellings that differ between FWUEMIS and the application's seed (checked 24 Dec 2026:
-- Chitawan/Chitwan, Tanahu/Tanahun, Kapilbastu/Kapilvastu; the others in the roadmap's list
-- turned out to match exactly and must not be renamed).
INSERT INTO legacy.DistrictMap (LegacyId, NewId, MatchedBy, RunId)
SELECT d.DistrictID, n.Id, n.MatchedBy, @run
FROM legacy.District d
CROSS APPLY (
    SELECT TOP 1 n.Id, CASE WHEN n.IsExact = 1 THEN N'name' ELSE N'rename' END AS MatchedBy
    FROM (
        SELECT n.Id, n.DistrictName,
               CASE WHEN LOWER(LTRIM(RTRIM(n.DistrictName))) = LOWER(LTRIM(RTRIM(d.DistrictName))) THEN 1 ELSE 0 END AS IsExact
        FROM Districts n
    ) n
    WHERE n.IsExact = 1
       OR LOWER(LTRIM(RTRIM(n.DistrictName))) = LOWER(LTRIM(RTRIM(
            CASE LTRIM(RTRIM(d.DistrictName))
                WHEN N'Chitawan'         THEN N'Chitwan'
                WHEN N'Dhanusa'          THEN N'Dhanusha'
                WHEN N'Tanahu'           THEN N'Tanahun'
                WHEN N'Kapilbastu'       THEN N'Kapilvastu'
                WHEN N'East Rukum'       THEN N'Eastern Rukum'
                WHEN N'West Rukum'       THEN N'Western Rukum'
                ELSE d.DistrictName
            END)))
    ORDER BY n.IsExact DESC, n.Id
) n
WHERE NOT EXISTS (SELECT 1 FROM legacy.DistrictMap m WHERE m.LegacyId = d.DistrictID);

-- Local levels: by name within the mapped district.
INSERT INTO legacy.LocalLevelMap (LegacyId, NewId, MatchedBy, RunId)
SELECT l.LocalLevelID, n.Id, N'name in district', @run
FROM legacy.LocalLevel l
JOIN legacy.DistrictMap dm ON dm.LegacyId = l.DistrictID
CROSS APPLY (
    SELECT TOP 1 n.Id
    FROM LocalLevels n
    WHERE n.DistrictId = dm.NewId
      AND LOWER(LTRIM(RTRIM(n.LocalLevelName))) = LOWER(LTRIM(RTRIM(l.LocalLevelName)))
    ORDER BY n.Id
) n
WHERE NOT EXISTS (SELECT 1 FROM legacy.LocalLevelMap m WHERE m.LegacyId = l.LocalLevelID);

-- Boards, previous levels, ethnic groups, genders: by name.
INSERT INTO legacy.BoardMap (LegacyId, NewId, MatchedBy, RunId)
SELECT b.BoardID, n.Id, N'name', @run
FROM legacy.Board b
CROSS APPLY (SELECT TOP 1 n.Id FROM Boards n WHERE LOWER(LTRIM(RTRIM(n.BoardName))) = LOWER(LTRIM(RTRIM(b.BoardName))) ORDER BY n.Id) n
WHERE NOT EXISTS (SELECT 1 FROM legacy.BoardMap m WHERE m.LegacyId = b.BoardID);

INSERT INTO legacy.PreviousLevelMap (LegacyId, NewId, MatchedBy, RunId)
SELECT p.PreviousLevelID, n.Id, N'name', @run
FROM legacy.PreviousLevel p
CROSS APPLY (SELECT TOP 1 n.Id FROM PreviousLevels n WHERE LOWER(LTRIM(RTRIM(n.PreviousLevelName))) = LOWER(LTRIM(RTRIM(p.PreviousLevelName))) ORDER BY n.Id) n
WHERE NOT EXISTS (SELECT 1 FROM legacy.PreviousLevelMap m WHERE m.LegacyId = p.PreviousLevelID);

INSERT INTO legacy.EthnicGroupMap (LegacyId, NewId, MatchedBy, RunId)
SELECT e.EthnicGroupID, n.Id, N'name', @run
FROM legacy.EthnicGroup e
CROSS APPLY (SELECT TOP 1 n.Id FROM Ethnicities n WHERE LOWER(LTRIM(RTRIM(n.EthnicityName))) = LOWER(LTRIM(RTRIM(e.EthnicGroupName))) ORDER BY n.Id) n
WHERE NOT EXISTS (SELECT 1 FROM legacy.EthnicGroupMap m WHERE m.LegacyId = e.EthnicGroupID);

INSERT INTO legacy.GenderMap (LegacyId, NewId, MatchedBy, RunId)
SELECT g.GenderID, n.Id, N'name', @run
FROM legacy.Gender g
CROSS APPLY (SELECT TOP 1 n.Id FROM Genders n WHERE LOWER(LTRIM(RTRIM(n.GenderName))) = LOWER(LTRIM(RTRIM(g.GenderName))) ORDER BY n.Id) n
WHERE NOT EXISTS (SELECT 1 FROM legacy.GenderMap m WHERE m.LegacyId = g.GenderID);

-- Academic years, per tenant: the row with the same name that the tenant's existing student
-- registrations use most; failing that the tenant's own row; failing that any row of that
-- name. A legacy year with no row (2027) stays unmapped and is listed below.
;WITH usage AS (
    SELECT sr.TenantId, sr.AcademicYearId, COUNT(*) AS Uses
    FROM StudentRegistrations sr
    GROUP BY sr.TenantId, sr.AcademicYearId
),
candidates AS (
    SELECT ly.AcademicYearID AS LegacyId, t.Id AS TenantId, ay.Id AS NewId,
           ROW_NUMBER() OVER (PARTITION BY ly.AcademicYearID, t.Id
                              ORDER BY ISNULL(u.Uses, 0) DESC, CASE WHEN ay.TenantId = t.Id THEN 0 ELSE 1 END, ay.Id) AS rn,
           CASE WHEN ISNULL(u.Uses, 0) > 0 THEN N'name, most used' WHEN ay.TenantId = t.Id THEN N'name, own tenant' ELSE N'name, other tenant' END AS MatchedBy
    FROM legacy.AcademicYear ly
    CROSS JOIN Tenants t
    JOIN AcademicYears ay ON LTRIM(RTRIM(ay.AcademicYearName)) = LTRIM(RTRIM(ly.AcademicYearName))
    LEFT JOIN usage u ON u.TenantId = t.Id AND u.AcademicYearId = ay.Id
)
INSERT INTO legacy.AcademicYearMap (LegacyId, TenantId, NewId, MatchedBy, RunId)
SELECT c.LegacyId, c.TenantId, c.NewId, c.MatchedBy, @run
FROM candidates c
WHERE c.rn = 1
  AND NOT EXISTS (SELECT 1 FROM legacy.AcademicYearMap m WHERE m.LegacyId = c.LegacyId AND m.TenantId = c.TenantId);

UPDATE legacy.ImportRun SET FinishedAt = SYSUTCDATETIME(),
    RowsAffected = (SELECT SUM(Rows) FROM legacy.vImportStatus WHERE MapTable IN (N'DistrictMap', N'LocalLevelMap', N'BoardMap', N'PreviousLevelMap', N'EthnicGroupMap', N'GenderMap', N'AcademicYearMap'))
WHERE RunId = @run;

COMMIT;
GO

------------------------------------------------------------------------------------------------
-- Report: counts, and what did not match.
------------------------------------------------------------------------------------------------
SELECT * FROM legacy.vImportStatus ORDER BY MapTable;

SELECT N'District' AS Unmatched, d.DistrictName AS Name FROM legacy.District d WHERE NOT EXISTS (SELECT 1 FROM legacy.DistrictMap m WHERE m.LegacyId = d.DistrictID)
UNION ALL SELECT N'LocalLevel', l.LocalLevelName + N' (' + ISNULL(d.DistrictName, N'?') + N')' FROM legacy.LocalLevel l LEFT JOIN legacy.District d ON d.DistrictID = l.DistrictID WHERE NOT EXISTS (SELECT 1 FROM legacy.LocalLevelMap m WHERE m.LegacyId = l.LocalLevelID)
UNION ALL SELECT N'Board', b.BoardName FROM legacy.Board b WHERE NOT EXISTS (SELECT 1 FROM legacy.BoardMap m WHERE m.LegacyId = b.BoardID)
UNION ALL SELECT N'PreviousLevel', p.PreviousLevelName FROM legacy.PreviousLevel p WHERE NOT EXISTS (SELECT 1 FROM legacy.PreviousLevelMap m WHERE m.LegacyId = p.PreviousLevelID)
UNION ALL SELECT N'EthnicGroup', e.EthnicGroupName FROM legacy.EthnicGroup e WHERE NOT EXISTS (SELECT 1 FROM legacy.EthnicGroupMap m WHERE m.LegacyId = e.EthnicGroupID)
UNION ALL SELECT N'Gender', g.GenderName FROM legacy.Gender g WHERE NOT EXISTS (SELECT 1 FROM legacy.GenderMap m WHERE m.LegacyId = g.GenderID)
UNION ALL SELECT N'AcademicYear (tenant ' + CAST(t.Id AS nvarchar(10)) + N')', ly.AcademicYearName FROM legacy.AcademicYear ly CROSS JOIN Tenants t WHERE NOT EXISTS (SELECT 1 FROM legacy.AcademicYearMap m WHERE m.LegacyId = ly.AcademicYearID AND m.TenantId = t.Id)
ORDER BY 1, 2;

SELECT m.LegacyId, ly.AcademicYearName, m.TenantId, m.NewId, ay.TenantId AS NewRowTenantId, m.MatchedBy
FROM legacy.AcademicYearMap m
JOIN legacy.AcademicYear ly ON ly.AcademicYearID = m.LegacyId
JOIN AcademicYears ay ON ay.Id = m.NewId
ORDER BY m.TenantId, ly.AcademicYearName;
GO
