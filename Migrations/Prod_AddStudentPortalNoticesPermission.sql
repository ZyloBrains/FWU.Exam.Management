-- G2 (student portal): the permission that lets a student read the office's published
-- notices (student.portal.notices). Adds one row to Permissions and one RolePermissions row
-- for the Student role. Changes and deletes nothing. Safe to run twice: a second run adds
-- nothing. Signed-in users get the change within 10 minutes (the permission cache), or at an
-- app restart. The Marksheet and Re-evaluation menu items restored in the same change use
-- the permissions students already hold (student.portal.marksheet, retotaling.view); if a
-- production role lacks one of those, this script does not add it: check with
--   SELECT p.Name FROM RolePermissions rp JOIN Permissions p ON p.Id = rp.PermissionId
--   JOIN Roles r ON r.Id = rp.RoleId WHERE r.Name = N'Student' ORDER BY p.Name;
-- See the G1-G3-retotal-portal-fees write-up (removed from the repo 27 Dec 2026; in git history).
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'student.portal.notices')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'student.portal.notices', N'Notices', N'Read the office''s published notices', N'student.portal', 1);

INSERT INTO [dbo].[RolePermissions] ([RoleId], [PermissionId])
SELECT r.[Id], p.[Id]
FROM [dbo].[Roles] r
JOIN [dbo].[Permissions] p ON p.[Name] = N'student.portal.notices'
WHERE r.[Name] = N'Student'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[RolePermissions] rp
                  WHERE rp.[RoleId] = r.[Id] AND rp.[PermissionId] = p.[Id]);

COMMIT;
