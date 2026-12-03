# H5 · Backup and Restore is SuperAdmin-only and limited to files in the backup folder

Backup & Restore let a FacultyAdmin download or delete any file the web app can reach, through `../` or an absolute path in the file name, and backup names were pasted into SQL text. The page is now for SuperAdmin only, every file name must be a plain `.bak` name inside the backup folder, and the path and backup-set name reach SQL Server as parameters.

## What was wrong

- **Who could use it.** `Areas/Core/Controllers/BackupRestoreController.cs` was guarded only by `[RequirePermission("backuprestore.manage")]`, and `Permissions.RolePermissions` gave that permission to FacultyAdmin. A backup is the whole database, with every tenant's data, and a restore replaces all of it.
- **Any file on the server.** `Download` and `Delete` joined the posted name to the folder with `Path.Combine(backupDir, fileName)`. `../` climbs out of the folder and an absolute path replaces it, so a FacultyAdmin could download app settings and logs, or delete the app's own DLL and take every tenant down (audit). `RestoreDatabaseAsync` built its path the same way, although the audit's text names only `Download` and `Delete`.
- **SQL built from text.** `BackupDatabaseAsync` put the typed backup name, inside the file path, into `BACKUP DATABASE [db] TO DISK = N'<path>'`, so a quote in the name changed the statement. `RestoreDatabaseAsync` did the same with the posted file name in `RESTORE DATABASE ... FROM DISK = N'<path>'`, behind a `File.Exists` check.
- **Memory.** `Download` read the whole backup into memory with `File.ReadAllBytes` before sending it.

## What changed

**SuperAdmin only.** The controller now also carries `[Authorize(Roles = Role.SuperAdmin)]`. Both attributes must pass, so a role that still holds `backuprestore.manage` in the database is refused. `BackupRestoreManage` is taken out of FacultyAdmin's default list in `Permissions.cs`; SuperAdmin keeps every permission, and `PermissionHandler` lets SuperAdmin through in any case.

**One check for every file name.** New `IBackupRestoreService.ResolveBackupFile(fileName)` returns the full path or throws `InvalidOperationException("Invalid backup file name.")`. It accepts a name only if:

- it is not blank and contains no `..`;
- it matches `^[A-Za-z0-9][A-Za-z0-9 ._-]{0,150}\.bak\z`: a letter or digit first, then letters, digits, spaces, dots, hyphens and underscores, ending in lower-case `.bak`, 155 characters at most; and
- the resolved file sits directly in the backup folder (`AppContext.BaseDirectory/Backups`).

`Download`, `Delete` and `RestoreDatabaseAsync` resolve the posted name through it, and `BackupDatabaseAsync` resolves the file it is about to write. `Download` answers 404 for a refused name; `Backup`, `Restore` and `Delete` show the error on the page, as they already did for other failures.

**Typed backup names.** The optional name typed on the page is trimmed and must pass `IsValidBackupLabel`, `^[A-Za-z0-9][A-Za-z0-9 _-]{0,59}\z`: letters, digits, spaces, hyphens and underscores, 60 characters at most. Otherwise the backup stops with "A backup name may only contain letters, numbers, spaces, hyphens and underscores, and at most 60 characters."

**Parameters instead of text.** `BACKUP ... TO DISK = @path ... NAME = @label` and `RESTORE ... FROM DISK = @path` send the path (`nvarchar(260)`) and the backup-set name (`nvarchar(128)`, `"<db> - Full Backup"` truncated to fit) as parameters. The database name comes from the connection string, not the user; it is still written into the statement, now bracket-quoted with `]` doubled (`QuoteName`).

**Streamed download.** `Download` returns `PhysicalFile(...)`, which streams the file from disk.

**Tile.** On the System Config page (`Views/Section/SystemConfig.cshtml`) the Backup & Restore tile now shows for SuperAdmin only (`isSuperAdmin`), instead of for anyone holding `backuprestore.manage`.

**Revoke script.** `Migrations/Prod_RevokeBackupRestoreFromFacultyAdmin.sql` deletes the `backuprestore.manage` grant from every role except SuperAdmin (not only FacultyAdmin, despite the name) and returns the number removed as `GrantsRemoved`. It is safe to re-run.

## Why this way

- **A role check in code, not only a permission.** Role permissions in production live in the database and can be granted again through the permission pages. The role attribute keeps the page with the system administrator "whatever permissions a tenant's roles have been given" (controller comment).
- **Refuse instead of repair.** The audit's sketch passed the name through `Path.GetFileName`, which turns `../x.bak` into `x.bak` and carries on. `ResolveBackupFile` refuses any name that is not already plain, then still checks where the resolved path lands. The allow-list keeps out slashes, drive letters, quotes and `..`, so a name "can neither leave the folder nor alter the SQL" (code comment), even with the SQL now parameterised.
- **Stream the download.** A backup can be far larger than the server's memory (code comment).
- **The script is optional.** The code already refuses everyone but SuperAdmin, and the tile shows for SuperAdmin only. The script removes the `backuprestore.manage` grant from the other roles in the database, so the permission pages agree with what the code allows.
- **Restore is kept, locked down.** Removing it is a decision for the team (see Left open).

## How it was checked

`BackupRestoreServiceTests`, 42 cases:

- `ResolveBackupFile_AcceptsAPlainBackupFileName` (`[Theory]`, 3): ordinary names resolve to a path directly in the backup folder.
- `ResolveBackupFile_RejectsAnythingElse` (`[Theory]`, 25): null and blank names; `../` and `..\` traversal; sub-folders; absolute, drive-relative, Unix and UNC paths; other extensions; an alternate data stream (`backup.bak:stream`); a trailing space or newline; a quote and an SQL-injection attempt; `..bak` and `.bak`.
- `IsValidBackupLabel_AllowsOnlySimpleNames` (`[Theory]`, 12) and `IsValidBackupLabel_RejectsANameLongerThanSixtyCharacters` (`[Fact]`): the typed-name rule, including the 60-character limit.
- `RestoreDatabaseAsync_RefusesAnUnsafeNameBeforeTouchingTheDatabase` (`[Fact]`): calls `RestoreDatabaseAsync("..\\..\\appsettings.json")` with a connection string to a server that does not exist and gets "Invalid backup file name.", so the name is refused before any connection is tried. `BackupDatabaseAsync` connects before it checks the typed name, so it cannot be tested the same way.

No automated test covers the SuperAdmin restriction on the controller, the tile or the revoke script.

At this commit the full suite has 486 tests, and all pass except the three known `StudentDashboardServiceTests` failures, marked `Category=KnownFailure` (see H19).

## Deploying it

- No schema change. Optionally run `Migrations/Prod_RevokeBackupRestoreFromFacultyAdmin.sql` on the production database, before or after the deployment; `GrantsRemoved` shows how many grants it removed.
- Only SuperAdmin can open Backup & Restore or see its tile on System Config; everyone else gets access denied.
- Typed backup names are limited to the letters a to z (either case), digits, spaces, hyphens and underscores, 60 characters at most. Others, Nepali text included, are refused with a message.
- Existing backup files whose names break the new rule (for example a name with parentheses) still appear in the list, but the page refuses to download, restore or delete them. Rename or remove them on the server if needed.
- A backup without a typed name is called `<database name>_<timestamp>.bak`, so the database name must fit the same rule, or such backups fail with "Invalid backup file name."

## Left open

- Decision for the team: restore cannot work on Azure SQL and likely never worked, because it restores over the database it is connected to. The audit advises removing the feature, relying on Azure SQL point-in-time restore and writing a restore runbook. It also notes that `BACKUP ... TO DISK` cannot work on Azure SQL Database at all.
- If `RESTORE` fails after `SET SINGLE_USER`, nothing sets the database back to `MULTI_USER`. This change does not touch that.
