-- Readiness audit: part of the load-test kit (see README.md).
-- Extra synthetic staff accounts so each simulated staff member signs in with their own account
-- (the sign-in rate limit is per address + account). Synthetic database only.
IF DB_NAME() <> N'FwuExam_LoadTest' BEGIN RAISERROR('Wrong database', 16, 1); RETURN; END
SET NOCOUNT ON;
DECLARE @hash nvarchar(max) = (SELECT PasswordHash FROM Users WHERE Id = 'lt-college-admin-1');
DECLARE @collegeRole nvarchar(450) = (SELECT TOP 1 RoleId FROM UserRoles WHERE UserId = 'lt-college-admin-1');
DECLARE @superRole nvarchar(450) = (SELECT Id FROM Roles WHERE NormalizedName = 'SUPERADMIN');
IF NOT EXISTS (SELECT 1 FROM Users WHERE Id = 'lt-college-admin-1-2')
BEGIN
    INSERT Users (Id, IsActive, RecentLockoutCount, CollegeId, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, PasswordHash,
        SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount, FullName, CreatedDate)
    SELECT CONCAT('lt-college-admin-', c.Id, '-', n.v), 1, 0, c.Id, CONCAT('ltcollege', c.Id, '-', n.v, '@loadtest.invalid'), UPPER(CONCAT('ltcollege', c.Id, '-', n.v, '@loadtest.invalid')),
        CONCAT('ltcollege', c.Id, '-', n.v, '@loadtest.invalid'), UPPER(CONCAT('ltcollege', c.Id, '-', n.v, '@loadtest.invalid')), 1, @hash,
        UPPER(REPLACE(CONVERT(nvarchar(36), NEWID()), '-', '')), CONVERT(nvarchar(36), NEWID()), 0, 0, 1, 0, CONCAT(N'College Admin ', c.Id, '-', n.v), SYSDATETIME()
    FROM Colleges c CROSS JOIN (VALUES (2),(3),(4),(5)) n(v);
    INSERT UserRoles (UserId, RoleId) SELECT CONCAT('lt-college-admin-', c.Id, '-', n.v), @collegeRole FROM Colleges c CROSS JOIN (VALUES (2),(3),(4),(5)) n(v);
    INSERT Users (Id, IsActive, RecentLockoutCount, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, PasswordHash,
        SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount, FullName, CreatedDate)
    SELECT CONCAT('lt-super-', n.v), 1, 0, CONCAT('ltsuper', n.v, '@loadtest.invalid'), UPPER(CONCAT('ltsuper', n.v, '@loadtest.invalid')),
        CONCAT('ltsuper', n.v, '@loadtest.invalid'), UPPER(CONCAT('ltsuper', n.v, '@loadtest.invalid')), 1, @hash,
        UPPER(REPLACE(CONVERT(nvarchar(36), NEWID()), '-', '')), CONVERT(nvarchar(36), NEWID()), 0, 0, 1, 0, CONCAT(N'Super Admin ', n.v), SYSDATETIME()
    FROM (VALUES (1),(2),(3),(4),(5),(6),(7),(8),(9),(10)) n(v);
    INSERT UserRoles (UserId, RoleId) SELECT CONCAT('lt-super-', n.v), @superRole FROM (VALUES (1),(2),(3),(4),(5),(6),(7),(8),(9),(10)) n(v);
END
SELECT (SELECT COUNT(*) FROM Users WHERE Id LIKE 'lt-college-admin-%') AS collegeAdmins, (SELECT COUNT(*) FROM Users WHERE Id LIKE 'lt-super-%') AS superAdmins, (SELECT COUNT(*) FROM Colleges) AS colleges;
