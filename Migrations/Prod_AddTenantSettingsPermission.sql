-- P7 (FWUEMIS parity): the permission of the Office Settings page (tenantsettings.manage,
-- group "tenants"): the office's result and certificate settings that FWUEMIS kept in
-- GlobalSetting (Nepali names on certificates, double entry before publishing, subject names
-- in the ledger).
-- Adds at most 1 row to Permissions (only when missing) and at most 2 rows to
-- RolePermissions: SuperAdmin and FacultyAdmin. CollegeAdmin is left out on purpose: the
-- settings belong to the exam office, not to a college. Changes and deletes nothing. Safe to
-- run twice: a second run adds nothing. Signed-in users get the change within 10 minutes (the
-- permission cache), or at an app restart.
-- Goes with Data/Migrations/20261223210755_AddNepaliNamesAndTenantSettings.sql, which creates
-- the TenantSettings table this page edits.
-- See the P7-nepali-names-and-office-settings write-up (removed from the repo 27 Dec 2026; in git history).
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'tenantsettings.manage')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'tenantsettings.manage', N'Manage Office Settings',
            N'Change the office''s result and certificate settings (FWUEMIS GlobalSetting): Nepali names on certificates, double entry before publishing, subject names in the ledger', N'tenants', 1);

-- The settings page: SuperAdmin and FacultyAdmin.
INSERT INTO [dbo].[RolePermissions] ([RoleId], [PermissionId])
SELECT r.[Id], p.[Id]
FROM [dbo].[Roles] r
JOIN [dbo].[Permissions] p ON p.[Name] = N'tenantsettings.manage'
WHERE r.[Name] IN (N'SuperAdmin', N'FacultyAdmin')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[RolePermissions] rp
                  WHERE rp.[RoleId] = r.[Id] AND rp.[PermissionId] = p.[Id]);

COMMIT;
