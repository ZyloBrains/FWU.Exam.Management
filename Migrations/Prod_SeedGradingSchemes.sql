-- Grading schemes, grade bands and program assignments for production, read from the local copy on
-- 24 December 2026, where GradingSeeder (development only) built them on 18 December 2026 from the
-- FWUEMIS grade groups: 12 schemes, 91 grade bands, 86 program assignments. Production
-- holds only the three early schemes and no program assignment, so the application computes no
-- grade point or GPA there; the Phase 5 comparison on production found no SGPA it could compute
-- (the Phase5-subject-marks write-up (removed from the repo 27 Dec 2026; in git history)).
--
-- Inserts only: a scheme is added when no scheme of that name exists; its bands only when the scheme
-- has none; an assignment only when the scheme has none for that program (the table's key is scheme and
-- program). Programs are matched by ProgramCode and academic years by AcademicYearName (the lowest
-- id of that name, the rows the existing data uses), so ids need not agree. The early schemes
-- "CBCS Standard (4.0)" and "TU Semester System" are left as they are (the development seeder removes
-- them; a production script does not delete). Changes and deletes nothing; safe to run twice.
--
-- Run after this script: Migrations/Prod_SeedDivisionRules.sql again, which gives the new schemes
-- their CGPA bands (it only matched "UG New" when production had no other scheme).
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO
BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemes] WHERE [Name] = N'FWU UG New (From 2025)')
    INSERT INTO [dbo].[GradingSchemes] ([Name], [Description], [IsActive], [CreatedBy], [CreatedDate])
    VALUES (N'FWU UG New (From 2025)', N'FWU grading scheme - UG New (From 2025)', 1, N'FWUEMIS import', SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemes] WHERE [Name] = N'FWU UG Old')
    INSERT INTO [dbo].[GradingSchemes] ([Name], [Description], [IsActive], [CreatedBy], [CreatedDate])
    VALUES (N'FWU UG Old', N'FWU grading scheme - UG Old', 1, N'FWUEMIS import', SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemes] WHERE [Name] = N'FWU UG BA.LLB New')
    INSERT INTO [dbo].[GradingSchemes] ([Name], [Description], [IsActive], [CreatedBy], [CreatedDate])
    VALUES (N'FWU UG BA.LLB New', N'FWU grading scheme - UG BA.LLB New', 1, N'FWUEMIS import', SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemes] WHERE [Name] = N'FWU UG AG Old')
    INSERT INTO [dbo].[GradingSchemes] ([Name], [Description], [IsActive], [CreatedBy], [CreatedDate])
    VALUES (N'FWU UG AG Old', N'FWU grading scheme - UG AG Old', 1, N'FWUEMIS import', SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemes] WHERE [Name] = N'FWU UG BE Old')
    INSERT INTO [dbo].[GradingSchemes] ([Name], [Description], [IsActive], [CreatedBy], [CreatedDate])
    VALUES (N'FWU UG BE Old', N'FWU grading scheme - UG BE Old', 1, N'FWUEMIS import', SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemes] WHERE [Name] = N'FWU BSC MLT (From 2024)')
    INSERT INTO [dbo].[GradingSchemes] ([Name], [Description], [IsActive], [CreatedBy], [CreatedDate])
    VALUES (N'FWU BSC MLT (From 2024)', N'FWU grading scheme - BSC MLT (From 2024)', 1, N'FWUEMIS import', SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemes] WHERE [Name] = N'FWU BPH (From 2025)')
    INSERT INTO [dbo].[GradingSchemes] ([Name], [Description], [IsActive], [CreatedBy], [CreatedDate])
    VALUES (N'FWU BPH (From 2025)', N'FWU grading scheme - BPH (From 2025)', 1, N'FWUEMIS import', SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemes] WHERE [Name] = N'FWU Graduate New 2081 (From 2025)')
    INSERT INTO [dbo].[GradingSchemes] ([Name], [Description], [IsActive], [CreatedBy], [CreatedDate])
    VALUES (N'FWU Graduate New 2081 (From 2025)', N'FWU grading scheme - Graduate New 2081 (From 2025)', 1, N'FWUEMIS import', SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemes] WHERE [Name] = N'FWU MPhil')
    INSERT INTO [dbo].[GradingSchemes] ([Name], [Description], [IsActive], [CreatedBy], [CreatedDate])
    VALUES (N'FWU MPhil', N'FWU grading scheme - MPhil', 1, N'FWUEMIS import', SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemes] WHERE [Name] = N'FWU UG New')
    INSERT INTO [dbo].[GradingSchemes] ([Name], [Description], [IsActive], [CreatedBy], [CreatedDate])
    VALUES (N'FWU UG New', N'FWU grading scheme - UG New (UG all except BA LLB)', 0, N'FWUEMIS import', SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemes] WHERE [Name] = N'FWU Graduate New')
    INSERT INTO [dbo].[GradingSchemes] ([Name], [Description], [IsActive], [CreatedBy], [CreatedDate])
    VALUES (N'FWU Graduate New', N'FWU grading scheme - Graduate New', 0, N'FWUEMIS import', SYSUTCDATETIME());
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemes] WHERE [Name] = N'FWU Graduate Old')
    INSERT INTO [dbo].[GradingSchemes] ([Name], [Description], [IsActive], [CreatedBy], [CreatedDate])
    VALUES (N'FWU Graduate Old', N'FWU grading scheme - Graduate Old', 0, N'FWUEMIS import', SYSUTCDATETIME());

IF NOT EXISTS (SELECT 1 FROM [dbo].[GradeDefinitions] d JOIN [dbo].[GradingSchemes] s ON s.[Id] = d.[GradingSchemeId] WHERE s.[Name] = N'FWU UG New (From 2025)')
    INSERT INTO [dbo].[GradeDefinitions] ([GradingSchemeId], [GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    SELECT s.[Id], v.[GradeLetter], v.[MinPercentage], v.[MaxPercentage], v.[GradePoint], v.[Remark], v.[IsPass], v.[DisplayOrder]
    FROM [dbo].[GradingSchemes] s
    CROSS JOIN (VALUES
        (N'F', 0.00, 39.00, 0.00, N'Fail', 0, 1),
        (N'C', 40.00, 49.00, 2.40, N'Pass', 1, 2),
        (N'B-', 50.00, 59.00, 2.70, N'Pass', 1, 3),
        (N'B', 60.00, 69.00, 3.00, N'Pass', 1, 4),
        (N'B+', 70.00, 79.00, 3.30, N'Pass', 1, 5),
        (N'A', 80.00, 89.00, 3.70, N'Pass', 1, 6),
        (N'A+', 90.00, 100.00, 4.00, N'Pass', 1, 7)) AS v ([GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    WHERE s.[Name] = N'FWU UG New (From 2025)';
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradeDefinitions] d JOIN [dbo].[GradingSchemes] s ON s.[Id] = d.[GradingSchemeId] WHERE s.[Name] = N'FWU UG Old')
    INSERT INTO [dbo].[GradeDefinitions] ([GradingSchemeId], [GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    SELECT s.[Id], v.[GradeLetter], v.[MinPercentage], v.[MaxPercentage], v.[GradePoint], v.[Remark], v.[IsPass], v.[DisplayOrder]
    FROM [dbo].[GradingSchemes] s
    CROSS JOIN (VALUES
        (N'F', 0.00, 44.00, 0.00, N'Fail', 0, 1),
        (N'C-', 45.00, 49.00, 1.70, N'Pass', 1, 2),
        (N'C', 50.00, 54.00, 2.00, N'Pass', 1, 3),
        (N'C+', 55.00, 59.00, 2.30, N'Pass', 1, 4),
        (N'B-', 60.00, 64.00, 2.70, N'Pass', 1, 5),
        (N'B', 65.00, 69.00, 3.00, N'Pass', 1, 6),
        (N'B+', 70.00, 74.00, 3.30, N'Pass', 1, 7),
        (N'A-', 75.00, 79.00, 3.70, N'Pass', 1, 8),
        (N'A', 80.00, 100.00, 4.00, N'Pass', 1, 9)) AS v ([GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    WHERE s.[Name] = N'FWU UG Old';
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradeDefinitions] d JOIN [dbo].[GradingSchemes] s ON s.[Id] = d.[GradingSchemeId] WHERE s.[Name] = N'FWU UG BA.LLB New')
    INSERT INTO [dbo].[GradeDefinitions] ([GradingSchemeId], [GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    SELECT s.[Id], v.[GradeLetter], v.[MinPercentage], v.[MaxPercentage], v.[GradePoint], v.[Remark], v.[IsPass], v.[DisplayOrder]
    FROM [dbo].[GradingSchemes] s
    CROSS JOIN (VALUES
        (N'F', 0.00, 49.00, 0.00, N'Fail', 0, 1),
        (N'B-', 50.00, 59.00, 2.70, N'Pass', 1, 2),
        (N'B', 60.00, 69.00, 3.00, N'Pass', 1, 3),
        (N'B+', 70.00, 79.00, 3.30, N'Pass', 1, 4),
        (N'A-', 80.00, 89.00, 3.70, N'Pass', 1, 5),
        (N'A', 90.00, 100.00, 4.00, N'Pass', 1, 6)) AS v ([GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    WHERE s.[Name] = N'FWU UG BA.LLB New';
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradeDefinitions] d JOIN [dbo].[GradingSchemes] s ON s.[Id] = d.[GradingSchemeId] WHERE s.[Name] = N'FWU UG AG Old')
    INSERT INTO [dbo].[GradeDefinitions] ([GradingSchemeId], [GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    SELECT s.[Id], v.[GradeLetter], v.[MinPercentage], v.[MaxPercentage], v.[GradePoint], v.[Remark], v.[IsPass], v.[DisplayOrder]
    FROM [dbo].[GradingSchemes] s
    CROSS JOIN (VALUES
        (N'F', 0.00, 39.00, 0.00, N'Fail', 0, 1),
        (N'D', 40.00, 49.00, 1.00, N'Pass', 1, 2),
        (N'C', 50.00, 64.00, 2.00, N'Pass', 1, 3),
        (N'B', 65.00, 79.00, 3.00, N'Pass', 1, 4),
        (N'A', 80.00, 100.00, 4.00, N'Pass', 1, 5)) AS v ([GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    WHERE s.[Name] = N'FWU UG AG Old';
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradeDefinitions] d JOIN [dbo].[GradingSchemes] s ON s.[Id] = d.[GradingSchemeId] WHERE s.[Name] = N'FWU UG BE Old')
    INSERT INTO [dbo].[GradeDefinitions] ([GradingSchemeId], [GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    SELECT s.[Id], v.[GradeLetter], v.[MinPercentage], v.[MaxPercentage], v.[GradePoint], v.[Remark], v.[IsPass], v.[DisplayOrder]
    FROM [dbo].[GradingSchemes] s
    CROSS JOIN (VALUES
        (N'F', 0.00, 44.00, 0.00, N'Fail', 0, 1),
        (N'D', 45.00, 49.00, 1.00, N'Pass', 1, 2),
        (N'D+', 50.00, 54.00, 1.30, N'Pass', 1, 3),
        (N'C-', 55.00, 59.00, 1.70, N'Pass', 1, 4),
        (N'C', 60.00, 64.00, 2.00, N'Pass', 1, 5),
        (N'C+', 65.00, 69.00, 2.30, N'Pass', 1, 6),
        (N'B-', 70.00, 74.00, 2.70, N'Pass', 1, 7),
        (N'B', 75.00, 79.00, 3.00, N'Pass', 1, 8),
        (N'B+', 80.00, 84.00, 3.30, N'Pass', 1, 9),
        (N'A-', 85.00, 89.00, 3.70, N'Pass', 1, 10),
        (N'A', 90.00, 100.00, 4.00, N'Pass', 1, 11)) AS v ([GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    WHERE s.[Name] = N'FWU UG BE Old';
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradeDefinitions] d JOIN [dbo].[GradingSchemes] s ON s.[Id] = d.[GradingSchemeId] WHERE s.[Name] = N'FWU BSC MLT (From 2024)')
    INSERT INTO [dbo].[GradeDefinitions] ([GradingSchemeId], [GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    SELECT s.[Id], v.[GradeLetter], v.[MinPercentage], v.[MaxPercentage], v.[GradePoint], v.[Remark], v.[IsPass], v.[DisplayOrder]
    FROM [dbo].[GradingSchemes] s
    CROSS JOIN (VALUES
        (N'F', 0.00, 49.00, 0.00, N'Fail', 0, 1),
        (N'B-', 50.00, 59.00, 2.70, N'Pass', 1, 2),
        (N'B', 60.00, 69.00, 3.00, N'Pass', 1, 3),
        (N'B+', 70.00, 79.00, 3.30, N'Pass', 1, 4),
        (N'A-', 80.00, 89.00, 3.70, N'Pass', 1, 5),
        (N'A', 90.00, 100.00, 4.00, N'Pass', 1, 6)) AS v ([GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    WHERE s.[Name] = N'FWU BSC MLT (From 2024)';
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradeDefinitions] d JOIN [dbo].[GradingSchemes] s ON s.[Id] = d.[GradingSchemeId] WHERE s.[Name] = N'FWU BPH (From 2025)')
    INSERT INTO [dbo].[GradeDefinitions] ([GradingSchemeId], [GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    SELECT s.[Id], v.[GradeLetter], v.[MinPercentage], v.[MaxPercentage], v.[GradePoint], v.[Remark], v.[IsPass], v.[DisplayOrder]
    FROM [dbo].[GradingSchemes] s
    CROSS JOIN (VALUES
        (N'F', 0.00, 49.00, 0.00, N'Fail', 0, 1),
        (N'B-', 50.00, 59.00, 2.70, N'Pass', 1, 2),
        (N'B', 60.00, 69.00, 3.00, N'Pass', 1, 3),
        (N'B+', 70.00, 79.00, 3.30, N'Pass', 1, 4),
        (N'A-', 80.00, 89.00, 3.70, N'Pass', 1, 5),
        (N'A', 90.00, 100.00, 4.00, N'Pass', 1, 6)) AS v ([GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    WHERE s.[Name] = N'FWU BPH (From 2025)';
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradeDefinitions] d JOIN [dbo].[GradingSchemes] s ON s.[Id] = d.[GradingSchemeId] WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)')
    INSERT INTO [dbo].[GradeDefinitions] ([GradingSchemeId], [GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    SELECT s.[Id], v.[GradeLetter], v.[MinPercentage], v.[MaxPercentage], v.[GradePoint], v.[Remark], v.[IsPass], v.[DisplayOrder]
    FROM [dbo].[GradingSchemes] s
    CROSS JOIN (VALUES
        (N'F', 0.00, 49.00, 0.00, N'Fail', 0, 1),
        (N'B-', 50.00, 59.00, 2.70, N'Pass', 1, 2),
        (N'B', 60.00, 69.00, 3.00, N'Pass', 1, 3),
        (N'B+', 70.00, 79.00, 3.30, N'Pass', 1, 4),
        (N'A', 80.00, 89.00, 3.70, N'Pass', 1, 5),
        (N'A+', 90.00, 100.00, 4.00, N'Pass', 1, 6)) AS v ([GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)';
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradeDefinitions] d JOIN [dbo].[GradingSchemes] s ON s.[Id] = d.[GradingSchemeId] WHERE s.[Name] = N'FWU MPhil')
    INSERT INTO [dbo].[GradeDefinitions] ([GradingSchemeId], [GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    SELECT s.[Id], v.[GradeLetter], v.[MinPercentage], v.[MaxPercentage], v.[GradePoint], v.[Remark], v.[IsPass], v.[DisplayOrder]
    FROM [dbo].[GradingSchemes] s
    CROSS JOIN (VALUES
        (N'F', 0.00, 59.00, 0.00, N'Fail', 0, 1),
        (N'C', 60.00, 64.00, 2.56, N'Pass', 1, 2),
        (N'C+', 65.00, 69.00, 2.76, N'Pass', 1, 3),
        (N'B-', 70.00, 74.00, 2.96, N'Pass', 1, 4),
        (N'B', 75.00, 79.00, 3.16, N'Pass', 1, 5),
        (N'B+', 80.00, 84.00, 3.36, N'Pass', 1, 6),
        (N'A-', 85.00, 89.00, 3.56, N'Pass', 1, 7),
        (N'A', 90.00, 100.00, 4.00, N'Pass', 1, 8)) AS v ([GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    WHERE s.[Name] = N'FWU MPhil';
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradeDefinitions] d JOIN [dbo].[GradingSchemes] s ON s.[Id] = d.[GradingSchemeId] WHERE s.[Name] = N'FWU UG New')
    INSERT INTO [dbo].[GradeDefinitions] ([GradingSchemeId], [GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    SELECT s.[Id], v.[GradeLetter], v.[MinPercentage], v.[MaxPercentage], v.[GradePoint], v.[Remark], v.[IsPass], v.[DisplayOrder]
    FROM [dbo].[GradingSchemes] s
    CROSS JOIN (VALUES
        (N'F', 0.00, 44.00, 0.00, N'Fail', 0, 1),
        (N'D', 45.00, 49.00, 1.96, N'Pass', 1, 2),
        (N'D+', 50.00, 54.00, 2.16, N'Pass', 1, 3),
        (N'C-', 55.00, 59.00, 2.36, N'Pass', 1, 4),
        (N'C', 60.00, 64.00, 2.56, N'Pass', 1, 5),
        (N'C+', 65.00, 69.00, 2.76, N'Pass', 1, 6),
        (N'B-', 70.00, 74.00, 2.96, N'Pass', 1, 7),
        (N'B', 75.00, 79.00, 3.16, N'Pass', 1, 8),
        (N'B+', 80.00, 84.00, 3.36, N'Pass', 1, 9),
        (N'A-', 85.00, 89.00, 3.56, N'Pass', 1, 10),
        (N'A', 90.00, 100.00, 4.00, N'Pass', 1, 11)) AS v ([GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    WHERE s.[Name] = N'FWU UG New';
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradeDefinitions] d JOIN [dbo].[GradingSchemes] s ON s.[Id] = d.[GradingSchemeId] WHERE s.[Name] = N'FWU Graduate New')
    INSERT INTO [dbo].[GradeDefinitions] ([GradingSchemeId], [GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    SELECT s.[Id], v.[GradeLetter], v.[MinPercentage], v.[MaxPercentage], v.[GradePoint], v.[Remark], v.[IsPass], v.[DisplayOrder]
    FROM [dbo].[GradingSchemes] s
    CROSS JOIN (VALUES
        (N'F', 0.00, 49.00, 0.00, N'Fail', 0, 1),
        (N'D+', 50.00, 54.00, 2.16, N'Pass', 1, 2),
        (N'C-', 55.00, 59.00, 2.36, N'Pass', 1, 3),
        (N'C', 60.00, 64.00, 2.56, N'Pass', 1, 4),
        (N'C+', 65.00, 69.00, 2.76, N'Pass', 1, 5),
        (N'B-', 70.00, 74.00, 2.96, N'Pass', 1, 6),
        (N'B', 75.00, 79.00, 3.16, N'Pass', 1, 7),
        (N'B+', 80.00, 84.00, 3.36, N'Pass', 1, 8),
        (N'A-', 85.00, 89.00, 3.56, N'Pass', 1, 9),
        (N'A', 90.00, 100.00, 4.00, N'Pass', 1, 10)) AS v ([GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    WHERE s.[Name] = N'FWU Graduate New';
IF NOT EXISTS (SELECT 1 FROM [dbo].[GradeDefinitions] d JOIN [dbo].[GradingSchemes] s ON s.[Id] = d.[GradingSchemeId] WHERE s.[Name] = N'FWU Graduate Old')
    INSERT INTO [dbo].[GradeDefinitions] ([GradingSchemeId], [GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    SELECT s.[Id], v.[GradeLetter], v.[MinPercentage], v.[MaxPercentage], v.[GradePoint], v.[Remark], v.[IsPass], v.[DisplayOrder]
    FROM [dbo].[GradingSchemes] s
    CROSS JOIN (VALUES
        (N'F', 0.00, 49.00, 0.00, N'Fail', 0, 1),
        (N'B-', 50.00, 59.00, 2.70, N'Pass', 1, 2),
        (N'B', 60.00, 69.00, 3.00, N'Pass', 1, 3),
        (N'B+', 70.00, 79.00, 3.30, N'Pass', 1, 4),
        (N'A-', 80.00, 89.00, 3.70, N'Pass', 1, 5),
        (N'A', 90.00, 100.00, 4.00, N'Pass', 1, 6)) AS v ([GradeLetter], [MinPercentage], [MaxPercentage], [GradePoint], [Remark], [IsPass], [DisplayOrder])
    WHERE s.[Name] = N'FWU Graduate Old';

INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L008'
WHERE s.[Name] = N'FWU UG New (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L011'
WHERE s.[Name] = N'FWU UG New (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L005'
WHERE s.[Name] = N'FWU UG New (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L113'
WHERE s.[Name] = N'FWU UG New (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L013'
WHERE s.[Name] = N'FWU UG New (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L094'
WHERE s.[Name] = N'FWU UG New (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L003'
WHERE s.[Name] = N'FWU UG New (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L110'
WHERE s.[Name] = N'FWU UG New (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L015'
WHERE s.[Name] = N'FWU UG New (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L154'
WHERE s.[Name] = N'FWU UG New (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L018'
WHERE s.[Name] = N'FWU UG New (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L016'
WHERE s.[Name] = N'FWU UG New (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L004'
WHERE s.[Name] = N'FWU UG Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L115'
WHERE s.[Name] = N'FWU UG BA.LLB New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L104'
WHERE s.[Name] = N'FWU UG AG Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L092'
WHERE s.[Name] = N'FWU UG BE Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L117'
WHERE s.[Name] = N'FWU UG BE Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L118'
WHERE s.[Name] = N'FWU UG BE Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2024'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L010'
WHERE s.[Name] = N'FWU BSC MLT (From 2024)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L014'
WHERE s.[Name] = N'FWU BPH (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L126'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L097'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L009'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L096'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L134'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L093'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L012'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L124'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L119'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L131'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L153'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L108'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L105'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L098'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L095'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], (SELECT MIN(ay.[Id]) FROM [dbo].[AcademicYears] ay WHERE ay.[AcademicYearName] = N'2025'), 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L099'
WHERE s.[Name] = N'FWU Graduate New 2081 (From 2025)'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L143'
WHERE s.[Name] = N'FWU MPhil'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L144'
WHERE s.[Name] = N'FWU MPhil'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L149'
WHERE s.[Name] = N'FWU MPhil'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L150'
WHERE s.[Name] = N'FWU MPhil'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L151'
WHERE s.[Name] = N'FWU MPhil'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 1
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L152'
WHERE s.[Name] = N'FWU MPhil'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L008'
WHERE s.[Name] = N'FWU UG New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L011'
WHERE s.[Name] = N'FWU UG New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L005'
WHERE s.[Name] = N'FWU UG New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L113'
WHERE s.[Name] = N'FWU UG New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L013'
WHERE s.[Name] = N'FWU UG New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L094'
WHERE s.[Name] = N'FWU UG New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L003'
WHERE s.[Name] = N'FWU UG New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L110'
WHERE s.[Name] = N'FWU UG New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L015'
WHERE s.[Name] = N'FWU UG New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L154'
WHERE s.[Name] = N'FWU UG New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L018'
WHERE s.[Name] = N'FWU UG New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L016'
WHERE s.[Name] = N'FWU UG New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L126'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L097'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L009'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L096'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L134'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L093'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L012'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L124'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L119'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L131'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L153'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L108'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L105'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L098'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L095'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L099'
WHERE s.[Name] = N'FWU Graduate New'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L126'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L097'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L009'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L096'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L134'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L093'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L012'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L124'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L119'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L131'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L153'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L108'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L105'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L098'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L095'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);
INSERT INTO [dbo].[GradingSchemePrograms] ([GradingSchemeId], [ProgramId], [AcademicYearId], [IsActive])
SELECT s.[Id], p.[Id], NULL, 0
FROM [dbo].[GradingSchemes] s JOIN [dbo].[Programs] p ON p.[ProgramCode] = N'L099'
WHERE s.[Name] = N'FWU Graduate Old'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[GradingSchemePrograms] m WHERE m.[GradingSchemeId] = s.[Id] AND m.[ProgramId] = p.[Id]);

COMMIT;
GO
SELECT (SELECT COUNT(*) FROM [dbo].[GradingSchemes]) AS Schemes, (SELECT COUNT(*) FROM [dbo].[GradeDefinitions]) AS Bands, (SELECT COUNT(*) FROM [dbo].[GradingSchemePrograms]) AS ProgramAssignments;
