-- Gives the exam offices the result pages in production (the development seeders that grant
-- them do not run there). Adds only rows; changes and deletes nothing.
--   * results.import and results.export (Result Import / Export page): SuperAdmin and FacultyAdmin.
--     Colleges are left out on purpose (I2).
--   * resultrecords.manage (Publish Results and Marksheets pages): FacultyAdmin. No role held it
--     in production on 7 December 2026, so only SuperAdmin could publish. A faculty admin still
--     sees only the exams and colleges of their own faculty; an account with no faculty sees none.
-- Rows it adds, at most: 3 in Permissions (only the permissions that are missing) and 5 in
-- RolePermissions (only the grants that are missing). Safe to run twice: a second run adds nothing.
-- Signed-in users get the change within 10 minutes (the permission cache), or at an app restart.
-- See the I5-production-scripts-for-results write-up (removed from the repo 27 Dec 2026; in git history).
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'results.import')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'results.import', N'Import Results', N'Validate and import subject results from Excel', N'results', 1);

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'results.export')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'results.export', N'Export Results', N'Export subject results to Excel', N'results', 1);

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'resultrecords.manage')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'resultrecords.manage', N'Manage Result Records', N'Publish and manage result records', N'resultrecords', 1);

-- Import and export: SuperAdmin and FacultyAdmin.
INSERT INTO [dbo].[RolePermissions] ([RoleId], [PermissionId])
SELECT r.[Id], p.[Id]
FROM [dbo].[Roles] r
JOIN [dbo].[Permissions] p ON p.[Name] IN (N'results.import', N'results.export')
WHERE r.[Name] IN (N'SuperAdmin', N'FacultyAdmin')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[RolePermissions] rp
                  WHERE rp.[RoleId] = r.[Id] AND rp.[PermissionId] = p.[Id]);

-- Publishing results and the marksheets: FacultyAdmin.
INSERT INTO [dbo].[RolePermissions] ([RoleId], [PermissionId])
SELECT r.[Id], p.[Id]
FROM [dbo].[Roles] r
JOIN [dbo].[Permissions] p ON p.[Name] = N'resultrecords.manage'
WHERE r.[Name] = N'FacultyAdmin'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[RolePermissions] rp
                  WHERE rp.[RoleId] = r.[Id] AND rp.[PermissionId] = p.[Id]);

COMMIT TRANSACTION;

-- What the roles hold now, for the three permissions.
SELECT p.[Name] AS PermissionName,
       ISNULL(STRING_AGG(r.[Name], N', ') WITHIN GROUP (ORDER BY r.[Name]), N'(none)') AS Roles
FROM [dbo].[Permissions] p
LEFT JOIN [dbo].[RolePermissions] rp ON rp.[PermissionId] = p.[Id]
LEFT JOIN [dbo].[Roles] r ON r.[Id] = rp.[RoleId]
WHERE p.[Name] IN (N'results.import', N'results.export', N'resultrecords.manage')
GROUP BY p.[Name]
ORDER BY p.[Name];
