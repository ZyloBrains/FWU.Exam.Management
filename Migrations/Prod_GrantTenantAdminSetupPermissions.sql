-- Lets a tenant admin (FacultyAdmin) set up their own exam office:
--   * the office's eSewa and Khalti payment gateway configuration (view, create, edit);
--   * curriculum versions for their faculty's programs (create, edit; view was already granted);
--   * student categories (view, create, edit).
-- Deleting any of these stays with SuperAdmin. The code limits the gateway screens to the
-- admin's own Standard tenant and the curriculum screens to their faculty's programs.
-- See docs/audit-fixes/T1-tenant-admin-office-setup.md.
-- Until this runs, a tenant admin is refused those screens (production does not run the
-- development seeders that grant them).
-- Idempotent: safe to re-run. Adds any missing permission row, then any missing grant.
SET NOCOUNT ON;

DECLARE @Grants TABLE ([Name] nvarchar(100) NOT NULL, [DisplayName] nvarchar(200) NOT NULL,
                       [Description] nvarchar(500) NOT NULL, [Group] nvarchar(100) NOT NULL);

INSERT INTO @Grants ([Name], [DisplayName], [Description], [Group]) VALUES
    (N'esewa.view',                N'View eSewa Config',            N'View eSewa configuration',            N'esewa'),
    (N'esewa.create',              N'Create eSewa Config',          N'Create eSewa configuration',          N'esewa'),
    (N'esewa.edit',                N'Edit eSewa Config',            N'Edit eSewa configuration',            N'esewa'),
    (N'khalti.view',               N'View Khalti Config',           N'View Khalti configuration',           N'khalti'),
    (N'khalti.create',             N'Create Khalti Config',         N'Create Khalti configuration',         N'khalti'),
    (N'khalti.edit',               N'Edit Khalti Config',           N'Edit Khalti configuration',           N'khalti'),
    (N'curriculumversions.create', N'Create Curriculum Versions',   N'Create new curriculum versions',      N'curriculumversions'),
    (N'curriculumversions.edit',   N'Edit Curriculum Versions',     N'Edit existing curriculum versions',   N'curriculumversions'),
    (N'studentcategories.view',    N'View Student Categories',      N'View student category list',          N'studentcategories'),
    (N'studentcategories.create',  N'Create Student Categories',    N'Create new student categories',       N'studentcategories'),
    (N'studentcategories.edit',    N'Edit Student Categories',      N'Edit existing student categories',    N'studentcategories');

INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
SELECT g.[Name], g.[DisplayName], g.[Description], g.[Group], 1
FROM @Grants g
WHERE NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] p WHERE p.[Name] = g.[Name]);

INSERT INTO [dbo].[RolePermissions] ([RoleId], [PermissionId])
SELECT r.[Id], p.[Id]
FROM [dbo].[Roles] r
CROSS JOIN @Grants g
JOIN [dbo].[Permissions] p ON p.[Name] = g.[Name]
WHERE r.[Name] = N'FacultyAdmin'
  AND NOT EXISTS (SELECT 1 FROM [dbo].[RolePermissions] rp
                  WHERE rp.[RoleId] = r.[Id] AND rp.[PermissionId] = p.[Id]);

-- What FacultyAdmin now holds of these (expect 11 rows).
SELECT p.[Name]
FROM [dbo].[RolePermissions] rp
JOIN [dbo].[Roles] r ON r.[Id] = rp.[RoleId]
JOIN [dbo].[Permissions] p ON p.[Id] = rp.[PermissionId]
JOIN @Grants g ON g.[Name] = p.[Name]
WHERE r.[Name] = N'FacultyAdmin'
ORDER BY p.[Name];
