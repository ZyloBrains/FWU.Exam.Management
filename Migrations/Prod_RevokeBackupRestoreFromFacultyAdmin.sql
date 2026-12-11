-- Backup & Restore is now for SuperAdmin only (the application enforces this whatever
-- the role permissions say). This removes the leftover grant from every other role so
-- the menu tile no longer shows for people who can no longer open it.
-- Idempotent: safe to re-run.
SET NOCOUNT ON;

DELETE rp
FROM [dbo].[RolePermissions] rp
INNER JOIN [dbo].[Permissions] p ON p.[Id] = rp.[PermissionId]
INNER JOIN [dbo].[Roles] r ON r.[Id] = rp.[RoleId]
WHERE p.[Name] = N'backuprestore.manage'
  AND r.[Name] <> N'SuperAdmin';

SELECT @@ROWCOUNT AS GrantsRemoved;
