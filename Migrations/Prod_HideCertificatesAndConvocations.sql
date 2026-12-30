-- Scope decision of 26 December 2026: the application publishes semester examination results only;
-- no transcripts, certificates or convocation lists are issued from it (WORKPLAN.md, section 0).
-- The certificate register and the convocation lists are hidden: their menu entries are gone, the
-- controllers answer 404 unless Features:CertificatesAndConvocations is true, and this script takes
-- their seven permissions away from every role and deactivates them, so a grant made later by hand
-- in the role permission manager has no effect either (the permission check reads only active rows).
-- Keeps the Permissions rows, the IssuedDocuments, Convocations and ConvocationGraduates tables and
-- their data. Reverses Prod_AddCertificatePermissions.sql and Prod_AddConvocationPermissions.sql.
-- Safe to run twice: a second run changes nothing. Signed-in users see the change within 10 minutes
-- (the permission cache), or at an app restart, which also runs the seeder with the same effect.
-- To bring the features back: revert the commit, set Features:CertificatesAndConvocations to true,
-- then run `UPDATE Permissions SET IsActive = 1 WHERE Name IN (...)` and the two Prod_Add* scripts.
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

DECLARE @names TABLE ([Name] nvarchar(100) NOT NULL PRIMARY KEY);
INSERT INTO @names ([Name]) VALUES
    (N'certificates.view'), (N'certificates.issue'), (N'certificates.reprint'),
    (N'certificates.return'), (N'certificates.cancel'),
    (N'convocations.view'), (N'convocations.manage');

BEGIN TRANSACTION;

DELETE rp
FROM [dbo].[RolePermissions] rp
JOIN [dbo].[Permissions] p ON p.[Id] = rp.[PermissionId]
JOIN @names n ON n.[Name] = p.[Name];
PRINT CONCAT('RolePermissions removed: ', @@ROWCOUNT);

UPDATE p SET p.[IsActive] = 0
FROM [dbo].[Permissions] p
JOIN @names n ON n.[Name] = p.[Name]
WHERE p.[IsActive] = 1;
PRINT CONCAT('Permissions deactivated: ', @@ROWCOUNT);

COMMIT;

SELECT p.[Name], p.[IsActive],
       (SELECT COUNT(*) FROM [dbo].[RolePermissions] rp WHERE rp.[PermissionId] = p.[Id]) AS [Grants]
FROM [dbo].[Permissions] p
JOIN @names n ON n.[Name] = p.[Name]
ORDER BY p.[Name];
