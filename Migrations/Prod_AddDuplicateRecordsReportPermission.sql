-- Adds the Duplicate Records report permission (reports.duplicates) and grants it
-- to SuperAdmin and FacultyAdmin only. CollegeAdmin is intentionally excluded: the
-- report is for the exam office, which decides what happens to each duplicate.
-- Inserts one Permissions row and up to two RolePermissions rows; changes nothing else.
-- Idempotent: safe to re-run.
SET NOCOUNT ON;

DECLARE @PermissionId int;

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'reports.duplicates')
BEGIN
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'reports.duplicates', N'Duplicate Records Report', N'View exam forms, results, admit cards and enrolments that exist more than once', N'reports', 1);
    SET @PermissionId = SCOPE_IDENTITY();
END
ELSE
BEGIN
    SELECT @PermissionId = [Id] FROM [dbo].[Permissions] WHERE [Name] = N'reports.duplicates';
END

INSERT INTO [dbo].[RolePermissions] ([RoleId], [PermissionId])
SELECT r.[Id], @PermissionId
FROM [dbo].[Roles] r
WHERE r.[Name] IN (N'SuperAdmin', N'FacultyAdmin')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[RolePermissions] rp
                  WHERE rp.[RoleId] = r.[Id] AND rp.[PermissionId] = @PermissionId);

SELECT @PermissionId AS PermissionId;
