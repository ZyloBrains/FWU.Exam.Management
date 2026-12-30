-- P3 (FWUEMIS parity): the permission to unlock a confirmed result (results.unconfirm).
-- Adds one row to Permissions and one RolePermissions row each for SuperAdmin and
-- FacultyAdmin. CollegeAdmin is left out on purpose: a college may enter marks but may not
-- unlock a result the office has confirmed. Changes and deletes nothing. Safe to run twice:
-- a second run adds nothing. Signed-in users get the change within 10 minutes (the
-- permission cache), or at an app restart.
-- See the P3-result-confirmation-lock write-up (removed from the repo 27 Dec 2026; in git history).
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'results.unconfirm')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'results.unconfirm', N'Unlock Confirmed Results',
            N'Unlock a confirmed (published) result so its marks can be corrected and republished', N'results', 1);

INSERT INTO [dbo].[RolePermissions] ([RoleId], [PermissionId])
SELECT r.[Id], p.[Id]
FROM [dbo].[Roles] r
JOIN [dbo].[Permissions] p ON p.[Name] = N'results.unconfirm'
WHERE r.[Name] IN (N'SuperAdmin', N'FacultyAdmin')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[RolePermissions] rp
                  WHERE rp.[RoleId] = r.[Id] AND rp.[PermissionId] = p.[Id]);

COMMIT;
