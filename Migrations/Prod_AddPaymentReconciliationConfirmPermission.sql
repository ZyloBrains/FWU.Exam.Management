-- Adds the manual payment confirmation permission (paymentreconciliation.confirm)
-- and grants it to SuperAdmin and FacultyAdmin only. CollegeAdmin is intentionally
-- excluded: "Confirm Paid" and "Mark Failed" settle or close a payment without the
-- gateway, so they stay with the exam office.
-- Until this runs, only SuperAdmin can use those two buttons.
-- Idempotent: safe to re-run.
SET NOCOUNT ON;

DECLARE @PermissionId int;

IF NOT EXISTS (SELECT 1 FROM [dbo].[Permissions] WHERE [Name] = N'paymentreconciliation.confirm')
BEGIN
    INSERT INTO [dbo].[Permissions] ([Name], [DisplayName], [Description], [Group], [IsActive])
    VALUES (N'paymentreconciliation.confirm', N'Confirm or Fail Payments Manually', N'Mark a pending payment as paid or failed without gateway verification', N'paymentreconciliation', 1);
    SET @PermissionId = SCOPE_IDENTITY();
END
ELSE
BEGIN
    SELECT @PermissionId = [Id] FROM [dbo].[Permissions] WHERE [Name] = N'paymentreconciliation.confirm';
END

INSERT INTO [dbo].[RolePermissions] ([RoleId], [PermissionId])
SELECT r.[Id], @PermissionId
FROM [dbo].[Roles] r
WHERE r.[Name] IN (N'SuperAdmin', N'FacultyAdmin')
  AND NOT EXISTS (SELECT 1 FROM [dbo].[RolePermissions] rp
                  WHERE rp.[RoleId] = r.[Id] AND rp.[PermissionId] = @PermissionId);

SELECT @PermissionId AS PermissionId;
