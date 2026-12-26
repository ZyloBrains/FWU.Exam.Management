-- P6 (FWUEMIS parity): the permissions of the two FWUEMIS-layout reports (group "reports"):
-- the marks ledger (VwLedgerDetail) and the result summary (VwResultSummary).
-- Adds at most 2 rows to Permissions (only the ones missing) and at most 4 rows to
-- RolePermissions: both permissions for SuperAdmin and FacultyAdmin. CollegeAdmin is left
-- out on purpose: colleges hold no report permissions in this system. Changes and deletes
-- nothing. Safe to run twice: a second run adds nothing. Signed-in users get the change
-- within 10 minutes (the permission cache), or at an app restart.
-- No table change goes with this script: both reports read existing tables.
-- See the P6-ledger-and-result-summary write-up (removed from the repo 27 Dec 2026; in git history).
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'reports.marksledger')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'reports.marksledger', N'Marks Ledger Report',
            N'The exam marks ledger of an exam and college in the FWUEMIS layout: every subject''s marks, grade, grade point and grade value, SGPA and result', N'reports', 1);

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'reports.resultsummary')
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'reports.resultsummary', N'Result Summary Report',
            N'Appeared, passed, failed and pending counts by academic year, level, faculty, program, semester, exam type and college', N'reports', 1);

-- Both report permissions: SuperAdmin and FacultyAdmin.
INSERT INTO [dbo].[RolePermissions] ([RoleId], [PermissionId])
SELECT r.[Id], p.[Id]
FROM [dbo].[Roles] r
JOIN [dbo].[Permissions] p ON p.[Name] IN (N'reports.marksledger', N'reports.resultsummary')
WHERE r.[Name] IN (N'SuperAdmin', N'FacultyAdmin')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[RolePermissions] rp
                  WHERE rp.[RoleId] = r.[Id] AND rp.[PermissionId] = p.[Id]);

COMMIT;
