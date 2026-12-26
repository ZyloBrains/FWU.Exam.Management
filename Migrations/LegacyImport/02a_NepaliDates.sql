-- Phase 2, step 2.1: the BS to AD calendar table. One NepaliDates row per FWUEMIS NepaliDate row
-- (29,586 days, BS 2000-01-01 to 2080-12-30, AD 1943-04-13 to 2024-04-12). The application's
-- table exists since the first migration and was empty; the date conversions in code use the
-- NepDate library, so this table is a lookup for scripts and reports (for example the BS date of
-- a convocation in 06b), not something the application reads yet.
-- Reads:  legacy.NepaliDate (add 'NepaliDate' to Load-LegacyStaging.ps1's table list; it is in
--         the default list since 26 December 2026).
-- Writes: dbo.NepaliDates (inserts only), legacy.ImportRun.
-- Never:  updates or deletes a row.
-- Re-run: a day already present (same NepaliDateString, the yyyy-MM-dd BS date) is skipped, so the
--         second run inserts nothing. No map table: the BS date string is the natural key.
--
-- Columns: GregorianDate = M_date (AD), NepaliDateShort = M_Miti (dd/MM/yyyy BS),
--          NepaliDateFull = m_miti_full (yyyy/MM/dd BS), NepaliDateString = NepDate (yyyy-MM-dd BS).
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @started datetime2 = SYSUTCDATETIME();

IF OBJECT_ID('legacy.ImportRun') IS NULL
    CREATE TABLE legacy.ImportRun (
        RunId int IDENTITY(1,1) PRIMARY KEY,
        Phase nvarchar(20) NOT NULL,
        Script nvarchar(100) NOT NULL,
        StartedAt datetime2 NOT NULL,
        FinishedAt datetime2 NULL,
        RowsAffected int NULL,
        Notes nvarchar(max) NULL);

IF OBJECT_ID('legacy.NepaliDate') IS NULL
    THROW 50000, N'legacy.NepaliDate is missing: run Load-LegacyStaging.ps1 with NepaliDate in its table list first.', 1;
IF OBJECT_ID('dbo.NepaliDates') IS NULL
    THROW 50000, N'dbo.NepaliDates is missing: the application migrations have not been applied.', 1;

INSERT INTO legacy.ImportRun (Phase, Script, StartedAt) VALUES ('2', '02a_NepaliDates', @started);
DECLARE @runId int = SCOPE_IDENTITY();

-- One row per BS date; a duplicate in the source (none seen) keeps the lowest id.
;WITH src AS (
    SELECT n.M_date AS GregorianDate,
           LEFT(NULLIF(LTRIM(RTRIM(n.M_Miti)), N''), 10) AS NepaliDateShort,
           LEFT(NULLIF(LTRIM(RTRIM(n.m_miti_full)), N''), 50) AS NepaliDateFull,
           LEFT(LTRIM(RTRIM(n.NepDate)), 50) AS NepaliDateString,
           ROW_NUMBER() OVER (PARTITION BY LTRIM(RTRIM(n.NepDate)) ORDER BY n.Id) AS rn
    FROM legacy.NepaliDate n
    WHERE NULLIF(LTRIM(RTRIM(n.NepDate)), N'') IS NOT NULL
)
INSERT INTO dbo.NepaliDates (GregorianDate, NepaliDateShort, NepaliDateFull, NepaliDateString)
SELECT s.GregorianDate, s.NepaliDateShort, s.NepaliDateFull, s.NepaliDateString
FROM src s
WHERE s.rn = 1
  AND NOT EXISTS (SELECT 1 FROM dbo.NepaliDates x WHERE x.NepaliDateString = s.NepaliDateString)
ORDER BY s.GregorianDate;
DECLARE @inserted int = @@ROWCOUNT;

DECLARE @legacyRows int = (SELECT COUNT(*) FROM legacy.NepaliDate);
DECLARE @total int = (SELECT COUNT(*) FROM dbo.NepaliDates);
DECLARE @withoutAd int = (SELECT COUNT(*) FROM dbo.NepaliDates WHERE GregorianDate IS NULL);
DECLARE @minAd date = (SELECT MIN(GregorianDate) FROM dbo.NepaliDates);
DECLARE @maxAd date = (SELECT MAX(GregorianDate) FROM dbo.NepaliDates);

UPDATE legacy.ImportRun SET FinishedAt = SYSUTCDATETIME(), RowsAffected = @inserted,
       Notes = CONCAT('Nepali dates inserted: ', @inserted, '; legacy rows: ', @legacyRows, '; rows now: ', @total,
                      '; without an AD date: ', @withoutAd, '; AD range: ', CONVERT(nvarchar(10), @minAd, 120), ' to ', CONVERT(nvarchar(10), @maxAd, 120))
WHERE RunId = @runId;
COMMIT;

SELECT 'Nepali dates' AS What, @inserted AS InsertedThisRun, @legacyRows AS LegacyRows, @total AS RowsNow,
       @withoutAd AS WithoutAdDate, @minAd AS MinAd, @maxAd AS MaxAd;
