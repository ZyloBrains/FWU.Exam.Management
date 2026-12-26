-- P5 (FWUEMIS parity): the permissions of the certificate issue register (group
-- "certificates"): view the register, issue, reprint, record a return, cancel.
-- Adds at most 5 rows to Permissions (only the ones missing) and at most 10 rows to
-- RolePermissions: every permission for SuperAdmin and FacultyAdmin. CollegeAdmin is left
-- out on purpose: certificates are the exam office's work (the FWUEMIS user type
-- "Level 4 Certificate"); a college neither issues nor cancels them. Changes and deletes
-- nothing. Safe to run twice: a second run adds nothing. Signed-in users get the change
-- within 10 minutes (the permission cache), or at an app restart.
-- Run together with Data/Migrations/20261223202645_AddIssuedDocuments.sql.
-- See the P5-certificate-register write-up (removed from the repo 27 Dec 2026; in git history).
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'certificates.view')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'certificates.view', N'View Certificate Register',
            N'See the transcripts and certificates issued', N'certificates', 1);

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'certificates.issue')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'certificates.issue', N'Issue Certificates',
            N'Issue and print transcripts, provisional, migration and original certificates', N'certificates', 1);

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'certificates.reprint')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'certificates.reprint', N'Reprint Certificates',
            N'Reprint an issued certificate and count the reprint', N'certificates', 1);

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'certificates.return')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'certificates.return', N'Record Certificate Returns',
            N'Record a certificate returned to the office', N'certificates', 1);

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'certificates.cancel')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'certificates.cancel', N'Cancel Certificates',
            N'Cancel an issued certificate; its issue number is never reused', N'certificates', 1);

-- Every certificate permission: SuperAdmin and FacultyAdmin.
INSERT INTO [dbo].[RolePermissions] ([RoleId], [PermissionId])
SELECT r.[Id], p.[Id]
FROM [dbo].[Roles] r
JOIN [dbo].[Permissions] p ON p.[Name] IN (N'certificates.view', N'certificates.issue',
                                           N'certificates.reprint', N'certificates.return',
                                           N'certificates.cancel')
WHERE r.[Name] IN (N'SuperAdmin', N'FacultyAdmin')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[RolePermissions] rp
                  WHERE rp.[RoleId] = r.[Id] AND rp.[PermissionId] = p.[Id]);

COMMIT;
