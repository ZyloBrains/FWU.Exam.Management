-- P4 (FWUEMIS parity): the CGPA bands that decide a graduate's division, from the FWUEMIS
-- Division table (read on 24 December 2026), one set per grading scheme.
-- Adds rows to DivisionRules only, and only for a scheme that exists by Name and has no
-- bands yet, so bands the office has edited are never overwritten. Changes and deletes
-- nothing. Safe to run twice: a second run adds nothing. At most 50 rows.
--
-- Run AFTER the migration script that creates the DivisionRules table
-- (Data/Migrations/20261223201819_AddDivisionRules.sql). Schemes whose names differ in production from the
-- names below get no bands; add them on the Grading Schemes page instead.
--
-- FWUEMIS kept the bands per level, faculty and regime (OLD/NEW) and never recorded which
-- batches a regime applied to. The mapping of OLD and NEW onto the schemes below is inferred
-- from the FWUEMIS grade groups ("From 2025" groups are NEW) and must be confirmed by the
-- Exam Controller Office. See the P4-division-rules write-up (removed from the repo 27 Dec 2026; in git history).
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

-- UG OLD regime
INSERT INTO [dbo].[DivisionRules] ([GradingSchemeId], [Name], [NameNepali], [MinCgpa], [MaxCgpa], [DisplayOrder])
SELECT s.[Id], b.[Name], b.[NameNepali], b.[MinCgpa], b.[MaxCgpa], b.[DisplayOrder]
FROM [dbo].[GradingSchemes] s
CROSS JOIN (VALUES
        (N'Distinction', N'विशिष्ट', 3.50, 4.00, 1),
        (N'First', N'प्रथम', 3.00, 3.49, 2),
        (N'Second', N'द्वितीय', 2.00, 2.99, 3)
) AS b([Name], [NameNepali], [MinCgpa], [MaxCgpa], [DisplayOrder])
WHERE s.[Name] IN (N'UG New', N'FWU UG Old', N'FWU UG BA.LLB New', N'FWU UG New')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[DivisionRules] r WHERE r.[GradingSchemeId] = s.[Id]);

-- Graduate OLD regime
INSERT INTO [dbo].[DivisionRules] ([GradingSchemeId], [Name], [NameNepali], [MinCgpa], [MaxCgpa], [DisplayOrder])
SELECT s.[Id], b.[Name], b.[NameNepali], b.[MinCgpa], b.[MaxCgpa], b.[DisplayOrder]
FROM [dbo].[GradingSchemes] s
CROSS JOIN (VALUES
        (N'Distinction', N'विशिष्ट', 4.00, 4.00, 1),
        (N'Very Good', N'अतिउत्तम', 3.70, 3.99, 2),
        (N'Good', N'उत्तम', 3.30, 3.69, 3),
        (N'Fair', N'पास', 3.00, 3.29, 4)
) AS b([Name], [NameNepali], [MinCgpa], [MaxCgpa], [DisplayOrder])
WHERE s.[Name] IN (N'FWU Graduate New', N'FWU Graduate Old')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[DivisionRules] r WHERE r.[GradingSchemeId] = s.[Id]);

-- Engineering
INSERT INTO [dbo].[DivisionRules] ([GradingSchemeId], [Name], [NameNepali], [MinCgpa], [MaxCgpa], [DisplayOrder])
SELECT s.[Id], b.[Name], b.[NameNepali], b.[MinCgpa], b.[MaxCgpa], b.[DisplayOrder]
FROM [dbo].[GradingSchemes] s
CROSS JOIN (VALUES
        (N'First Division with Distinction', N'विशिष्ट', 3.60, 4.00, 1),
        (N'First', N'प्रथम', 3.00, 3.59, 2),
        (N'Second', N'द्वितीय', 2.00, 2.99, 3),
        (N'Pass', N'पास', 1.00, 1.99, 4)
) AS b([Name], [NameNepali], [MinCgpa], [MaxCgpa], [DisplayOrder])
WHERE s.[Name] IN (N'FWU UG BE Old')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[DivisionRules] r WHERE r.[GradingSchemeId] = s.[Id]);

-- MPhil
INSERT INTO [dbo].[DivisionRules] ([GradingSchemeId], [Name], [NameNepali], [MinCgpa], [MaxCgpa], [DisplayOrder])
SELECT s.[Id], b.[Name], b.[NameNepali], b.[MinCgpa], b.[MaxCgpa], b.[DisplayOrder]
FROM [dbo].[GradingSchemes] s
CROSS JOIN (VALUES
        (N'Distinction', N'विशिष्ट', 3.60, 4.00, 1),
        (N'First', N'प्रथम', 3.30, 3.59, 2),
        (N'Second', N'द्वितीय', 3.00, 3.29, 3)
) AS b([Name], [NameNepali], [MinCgpa], [MaxCgpa], [DisplayOrder])
WHERE s.[Name] IN (N'FWU MPhil')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[DivisionRules] r WHERE r.[GradingSchemeId] = s.[Id]);

-- Undergraduate Agriculture OLD regime
INSERT INTO [dbo].[DivisionRules] ([GradingSchemeId], [Name], [NameNepali], [MinCgpa], [MaxCgpa], [DisplayOrder])
SELECT s.[Id], b.[Name], b.[NameNepali], b.[MinCgpa], b.[MaxCgpa], b.[DisplayOrder]
FROM [dbo].[GradingSchemes] s
CROSS JOIN (VALUES
        (N'Distinction', N'विशिष्ट', 3.56, 4.00, 1),
        (N'First', N'प्रथम', 2.96, 3.55, 2),
        (N'Second', N'द्वितीय', 2.36, 2.95, 3),
        (N'Pass', N'पास', 1.00, 2.35, 4)
) AS b([Name], [NameNepali], [MinCgpa], [MaxCgpa], [DisplayOrder])
WHERE s.[Name] IN (N'FWU UG AG Old')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[DivisionRules] r WHERE r.[GradingSchemeId] = s.[Id]);

-- Graduate NEW regime (from 2025)
INSERT INTO [dbo].[DivisionRules] ([GradingSchemeId], [Name], [NameNepali], [MinCgpa], [MaxCgpa], [DisplayOrder])
SELECT s.[Id], b.[Name], b.[NameNepali], b.[MinCgpa], b.[MaxCgpa], b.[DisplayOrder]
FROM [dbo].[GradingSchemes] s
CROSS JOIN (VALUES
        (N'Distinction', N'विशिष्ट', 3.60, 4.00, 1),
        (N'First', N'प्रथम', 3.20, 3.59, 2),
        (N'Second', N'द्वितीय', 2.80, 3.19, 3),
        (N'Pass', N'पास', 2.20, 2.79, 4)
) AS b([Name], [NameNepali], [MinCgpa], [MaxCgpa], [DisplayOrder])
WHERE s.[Name] IN (N'FWU Graduate New 2081 (From 2025)')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[DivisionRules] r WHERE r.[GradingSchemeId] = s.[Id]);

-- UG NEW regime (from 2024/2025)
INSERT INTO [dbo].[DivisionRules] ([GradingSchemeId], [Name], [NameNepali], [MinCgpa], [MaxCgpa], [DisplayOrder])
SELECT s.[Id], b.[Name], b.[NameNepali], b.[MinCgpa], b.[MaxCgpa], b.[DisplayOrder]
FROM [dbo].[GradingSchemes] s
CROSS JOIN (VALUES
        (N'Distinction', N'विशिष्ट', 3.60, 4.00, 1),
        (N'First', N'प्रथम', 3.00, 3.59, 2),
        (N'Second', N'द्वितीय', 2.40, 2.99, 3),
        (N'Pass', N'पास', 2.00, 2.39, 4)
) AS b([Name], [NameNepali], [MinCgpa], [MaxCgpa], [DisplayOrder])
WHERE s.[Name] IN (N'FWU UG New (From 2025)', N'FWU BSC MLT (From 2024)', N'FWU BPH (From 2025)')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[DivisionRules] r WHERE r.[GradingSchemeId] = s.[Id]);

COMMIT;
