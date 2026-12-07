# I5 · Production scripts for the result pages: the import tables' script rolls back on failure, and a grant script gives the exam offices import, export and publishing

The result-import branch needs two things in the production database that the deploy alone does not create: the import tables, and the role grants for the result pages. The tables had a script, without the safety header the other production scripts have. The grants had no script. Asked for on 7 December 2026, after a read-only check of production.

## What was wrong

- **The table script could be left half-applied.** `20261204052119_AddExamResultImportTracking.sql` is exactly what `dotnet ef migrations script --idempotent` generates, but it had no `SET XACT_ABORT ON`. A step that fails with an error SQL Server ends only one statement for lets the script go on and commit the rest. On a throwaway database, a failing last step (the history row) left both tables and all ten indexes in place with no history row, so the next run stops with "There is already an object named …" and needs hand clean-up.
- **No grants in production.** Production does not run the development seeders, so the permissions the code checks must be added by script. The read-only check of 7 December 2026 found:
  - `results.import` and `results.export` (Result Import / Export page) do not exist. Only SuperAdmin, who bypasses permission checks, could use the page.
  - No role holds `resultrecords.manage`, which the Publish Results and Marksheets (P1) pages require. Only SuperAdmin could publish. The faculty exam offices, which are meant to publish their own results (the Agriculture exam office among them), could not. The user decided that faculty admins get it.

The same check found production otherwise ready: its newest migration is `20261203022724`, and neither the import tables nor the older 16 November version of them exist there.

## What changed

- `FWU.Exam.Management.Infrastructure/Data/Migrations/20261204052119_AddExamResultImportTracking.sql`: the header the other production scripts use: a short comment, `SET QUOTED_IDENTIFIER ON`, `SET XACT_ABORT ON`, `GO`. The body is unchanged.
- `Migrations/Prod_GrantResultImportAndPublishPermissions.sql` (new), one batch, in one transaction:
  - adds the permission rows that are missing, out of `results.import`, `results.export` and `resultrecords.manage` (names, display names, descriptions and groups as in `Permissions.cs`);
  - grants `results.import` and `results.export` to SuperAdmin and FacultyAdmin, and `resultrecords.manage` to FacultyAdmin, each only if the role does not hold it yet;
  - ends with a table of which roles hold the three permissions.

No code changes.

## Why this way

- **Rows are only added.** The script never changes or deletes a row, so it cannot take a grant away from anyone. A college that holds `resultrecords.manage` would keep the row; in production no role held it, and R5 (on its own branch) refuses publishing to colleges in code.
- **Colleges get none of the three.** Importing and publishing are the exam offices' work (I2, R5).
- **A faculty admin publishes for their own faculty only.** The Publish Results and Marksheets pages filter colleges and exams by the account's faculty (`UserScopeExtensions.ApplyScope`), and an account with no faculty sees no exam. So the grant does not reach other faculties.
- **SuperAdmin is granted import and export** although it bypasses permission checks, so that Role Permission Manager shows the grant, as the earlier grant scripts do.
- **`QUOTED_IDENTIFIER ON`** in both scripts: tables with filtered indexes (such as `Roles`) refuse inserts without it, and plain `sqlcmd` turns it off.

## How it was checked

On two throwaway LocalDB databases built with `dotnet ef database update 20261203022724_MakeRegistrationNumberUniqueAcrossTenants`, the state production is in, with `sqlcmd` without `-I`:

- **Table script, normal run:** both tables, the ten indexes and the history row. A second run changed nothing.
- **Table script, failing step:** with a check constraint that refuses the history row, the old script left both tables and all ten indexes without a history row; the new one left nothing. After the constraint was removed, the new script ran fully.
- **Grant script, production-like** (no permission rows): added the 3 permissions and 5 grants: import and export for SuperAdmin and FacultyAdmin, publishing for FacultyAdmin. A second run added nothing.
- **Grant script, permission already held** (`resultrecords.manage` held by SuperAdmin and CollegeAdmin): added the 2 missing permissions and the 5 missing grants; the existing grants, CollegeAdmin's included, stayed. A second run added nothing.
- Both databases were dropped afterwards. No automated test covers either script.

## Deploying it

- **Changes to stored data:** the table script creates two empty tables and changes no existing data. The grant script adds at most 3 rows to `Permissions` and 5 to `RolePermissions` (no student, form or result data), and changes or deletes nothing. Both are safe to run twice.
- **Order:**
  1. Before the result-import code is deployed: `FWU.Exam.Management.Infrastructure/Data/Migrations/20261204052119_AddExamResultImportTracking.sql`.
  2. With or after the deploy: `Migrations/Prod_GrantResultImportAndPublishPermissions.sql`. Its last table should show `results.import` and `results.export` with `FacultyAdmin, SuperAdmin`, and `resultrecords.manage` with `FacultyAdmin` (SuperAdmin needs no grant to publish).
- **What users will notice:** faculty admins see Result Import / Export, Publish Results and Marksheets. Signed-in users get the change within 10 minutes (the permission cache) or at an app restart.

## Left open

- `feat/tenant-admin-setup` has its own grant script (`Migrations/Prod_GrantTenantAdminSetupPermissions.sql`); run it when that branch is deployed.
- An exam whose program has no faculty set is invisible to faculty admins on these pages; only SuperAdmin can publish it.
