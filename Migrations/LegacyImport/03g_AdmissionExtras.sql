-- Phase 3, step 3.7: the admission fields FWUEMIS kept and the application did not: batch,
-- thesis, viva, specialization, program group, completion year and CGPA.
-- Reads:  legacy.StudentAdmission, legacy.ProgramGroup, legacy.StudentAdmissionMap, dbo.Batches,
--         dbo.AcademicYears.
-- Writes: dbo.ProgramGroups (seeded from legacy.ProgramGroup by program and name, when the table
--         exists), dbo.StudentAdmissions: BatchId where null (Batches ids equal the FWUEMIS BatchID;
--         the script checks each batch's year name against the academic year before using it),
--         and, only when the Phase 1 columns exist (COL_LENGTH), ThesisTitle, VivaDateBs,
--         VivaSubmissionDateBs, Specialization, SpecializationNepali, ProgramGroupId, CompletionYear,
--         Cgpa where null. legacy.ImportRun.
-- Never:  overwrites a value already present.
-- Re-run: only null columns are filled; groups already present are not inserted again.
-- Note:   FWUEMIS ProgramGroup holds a few odd names (one is a phone number); they are imported
--         as they are for the office to clean on the page.
--         ProgramGroupID 0 means no group (1,595 admissions); one admission points at a group of
--         another program and is left without a group.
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

-- Batch: ids are equal in both systems; trust a batch only when its name is the academic year's name.
UPDATE sa SET sa.BatchId = la.BatchID
FROM dbo.StudentAdmissions sa
JOIN legacy.StudentAdmissionMap m ON m.NewId = sa.Id
JOIN legacy.StudentAdmission la ON la.StudentAdmissionID = m.LegacyId
JOIN dbo.Batches b ON b.Id = la.BatchID
JOIN dbo.AcademicYears ay ON ay.Id = b.AcademicYearId
JOIN legacy.Batch lb ON lb.BatchID = la.BatchID AND lb.BatchName = ay.AcademicYearName
WHERE sa.BatchId IS NULL;
DECLARE @batches int = @@ROWCOUNT;

DECLARE @groups int = 0, @extras int = 0;
DECLARE @note nvarchar(300) = 'Phase 1 columns and dbo.ProgramGroups absent: thesis, viva, specialization, program group, completion year and CGPA not written.';

IF OBJECT_ID('dbo.ProgramGroups') IS NOT NULL
   AND COL_LENGTH('dbo.StudentAdmissions', 'ThesisTitle') IS NOT NULL
   AND COL_LENGTH('dbo.StudentAdmissions', 'VivaDateBs') IS NOT NULL
   AND COL_LENGTH('dbo.StudentAdmissions', 'VivaSubmissionDateBs') IS NOT NULL
   AND COL_LENGTH('dbo.StudentAdmissions', 'Specialization') IS NOT NULL
   AND COL_LENGTH('dbo.StudentAdmissions', 'SpecializationNepali') IS NOT NULL
   AND COL_LENGTH('dbo.StudentAdmissions', 'ProgramGroupId') IS NOT NULL
   AND COL_LENGTH('dbo.StudentAdmissions', 'CompletionYear') IS NOT NULL
   AND COL_LENGTH('dbo.StudentAdmissions', 'Cgpa') IS NOT NULL
BEGIN
    DECLARE @sql nvarchar(max) = N'
    INSERT INTO dbo.ProgramGroups (ProgramId, Name, NameNepali, IsActive)
    SELECT lg.ProgramId, LEFT(LTRIM(RTRIM(lg.ProgramGroupName)), 100), NULLIF(LEFT(LTRIM(RTRIM(lg.ProgramGroupNameNepali)), 100), ''''), 1
    FROM legacy.ProgramGroup lg
    JOIN dbo.Programs p ON p.Id = lg.ProgramId
    WHERE NULLIF(LTRIM(RTRIM(lg.ProgramGroupName)), '''') IS NOT NULL
      AND NOT EXISTS (SELECT 1 FROM dbo.ProgramGroups g WHERE g.ProgramId = lg.ProgramId AND g.Name = LEFT(LTRIM(RTRIM(lg.ProgramGroupName)), 100));
    SET @g = @@ROWCOUNT;

    UPDATE sa SET
        sa.ThesisTitle = COALESCE(sa.ThesisTitle, NULLIF(LEFT(LTRIM(RTRIM(la.ThesisTitle)), 510), '''')),
        sa.VivaDateBs = COALESCE(sa.VivaDateBs, NULLIF(LEFT(LTRIM(RTRIM(la.VivaDate)), 20), '''')),
        sa.VivaSubmissionDateBs = COALESCE(sa.VivaSubmissionDateBs, NULLIF(LEFT(LTRIM(RTRIM(la.VivaSubmissionDate)), 20), '''')),
        sa.Specialization = COALESCE(sa.Specialization, NULLIF(LEFT(LTRIM(RTRIM(la.Specialization)), 510), '''')),
        sa.SpecializationNepali = COALESCE(sa.SpecializationNepali, NULLIF(LEFT(LTRIM(RTRIM(la.SpecializationNep)), 200), '''')),
        sa.ProgramGroupId = COALESCE(sa.ProgramGroupId,
            (SELECT TOP 1 g.Id FROM dbo.ProgramGroups g JOIN legacy.ProgramGroup lg ON lg.ProgramGroupId = la.ProgramGroupID
              WHERE g.ProgramId = lg.ProgramId AND g.Name = LEFT(LTRIM(RTRIM(lg.ProgramGroupName)), 100))),
        sa.CompletionYear = COALESCE(sa.CompletionYear, NULLIF(LEFT(LTRIM(RTRIM(la.EndYear)), 20), '''')),
        sa.Cgpa = COALESCE(sa.Cgpa, CASE WHEN TRY_CONVERT(decimal(4,2), la.CGPA) BETWEEN 0 AND 4 THEN TRY_CONVERT(decimal(4,2), la.CGPA) END)
    FROM dbo.StudentAdmissions sa
    JOIN legacy.StudentAdmissionMap m ON m.NewId = sa.Id
    JOIN legacy.StudentAdmission la ON la.StudentAdmissionID = m.LegacyId
    WHERE (sa.ThesisTitle IS NULL AND NULLIF(LTRIM(RTRIM(la.ThesisTitle)), '''') IS NOT NULL)
       OR (sa.VivaDateBs IS NULL AND NULLIF(LTRIM(RTRIM(la.VivaDate)), '''') IS NOT NULL)
       OR (sa.VivaSubmissionDateBs IS NULL AND NULLIF(LTRIM(RTRIM(la.VivaSubmissionDate)), '''') IS NOT NULL)
       OR (sa.Specialization IS NULL AND NULLIF(LTRIM(RTRIM(la.Specialization)), '''') IS NOT NULL)
       OR (sa.SpecializationNepali IS NULL AND NULLIF(LTRIM(RTRIM(la.SpecializationNep)), '''') IS NOT NULL)
       OR (sa.ProgramGroupId IS NULL AND la.ProgramGroupID > 0
           AND EXISTS (SELECT 1 FROM dbo.ProgramGroups g JOIN legacy.ProgramGroup lg ON lg.ProgramGroupId = la.ProgramGroupID
                        WHERE g.ProgramId = lg.ProgramId AND g.Name = LEFT(LTRIM(RTRIM(lg.ProgramGroupName)), 100)))
       OR (sa.CompletionYear IS NULL AND NULLIF(LTRIM(RTRIM(la.EndYear)), '''') IS NOT NULL)
       OR (sa.Cgpa IS NULL AND TRY_CONVERT(decimal(4,2), la.CGPA) BETWEEN 0 AND 4);
    SET @e = @@ROWCOUNT;';
    EXEC sp_executesql @sql, N'@g int OUTPUT, @e int OUTPUT', @g = @groups OUTPUT, @e = @extras OUTPUT;
    SET @note = CONCAT('Program groups inserted: ', @groups, '; admissions given thesis, viva, specialization, group, completion year or CGPA: ', @extras, '.');
END;

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes)
VALUES ('3', '03g_AdmissionExtras', @started, SYSUTCDATETIME(), @batches + @groups + @extras,
        CONCAT('BatchId set: ', @batches, '. ', @note));

COMMIT;

SELECT 'StudentAdmissions extras' AS What, @batches AS BatchIdSet, @groups AS ProgramGroupsInserted, @extras AS AdmissionsWithExtras, @note AS Note;
