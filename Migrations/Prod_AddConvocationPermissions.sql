-- Phase 6.3 (FWUEMIS import) and Phase 7 item 3 (parity): the permissions of the convocation
-- (grace) lists, group "convocations": see the lists, and manage them (create a convocation,
-- build its graduate list from the transcripts issued, add and remove graduates).
-- Adds at most 2 rows to Permissions (only the ones missing) and at most 4 rows to
-- RolePermissions: both permissions for SuperAdmin and FacultyAdmin. CollegeAdmin is left out
-- on purpose: the convocation is the exam office's ceremony. Changes and deletes nothing.
-- Safe to run twice: a second run adds nothing. Signed-in users get the change within
-- 10 minutes (the permission cache), or at an app restart.
-- Run together with Data/Migrations/<timestamp>_AddConvocations.sql, before
-- Migrations/LegacyImport/06b_Convocations.sql. See the Phase6-convocations-corrections write-up (removed from the repo 27 Dec 2026; in git history).
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'convocations.view')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'convocations.view', N'View Convocation Lists',
            N'See the convocations and the graduates on each list', N'convocations', 1);

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'convocations.manage')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'convocations.manage', N'Manage Convocation Lists',
            N'Create a convocation, build its graduate list from the transcripts issued, add and remove graduates', N'convocations', 1);

-- Both permissions: SuperAdmin and FacultyAdmin.
INSERT INTO [dbo].[RolePermissions] ([RoleId], [PermissionId])
SELECT r.[Id], p.[Id]
FROM [dbo].[Roles] r
JOIN [dbo].[Permissions] p ON p.[Name] IN (N'convocations.view', N'convocations.manage')
WHERE r.[Name] IN (N'SuperAdmin', N'FacultyAdmin')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[RolePermissions] rp
                  WHERE rp.[RoleId] = r.[Id] AND rp.[PermissionId] = p.[Id]);

COMMIT;
