# I2 · Only the exam offices can import results, each for its own faculties

College admins could open the Result Import page and import results for their college. Now only the exam offices can import results. A super admin in the central office can import for every faculty that office shows. A faculty admin, in the central office or in a standard office, can import only for their own faculty's colleges and programs. College admins, students and every other role are refused. The role permissions refuse them, and the import service refuses them again, in case someone grants the permission to their role by hand.

I items are fixes to the result import. This one was asked for on 6 December 2026: "remove result import permission from the collegeadmin, students and other. only it should be given to central tenant, faculty admin, standard tenant to their faculties data only."

## What was wrong

- **College admins had the permission.** `Permissions.RolePermissions` gave `results.import` and `results.export` to `CollegeAdmin`, so college admins saw "Result Import / Export" in the menu and could validate and commit uploads for their own college.
- **The service accepted college admins.** `ExamResultImportService` had a college admin branch for every step, so granting the permission was enough.
- **A faculty admin was held to colleges, not to the faculty.** When a row named its own exam, the service checked only that the form's college was one of the faculty's colleges. A college can teach programs of several faculties. So a faculty admin could write results into another faculty's exam at a shared college.
- **A faculty admin's roll-number search had no limit.** For a faculty admin with no colleges, the search for forms by roll number covered every form the office shows.
- **A faculty admin with no faculty on the account was not stopped early.** The schedule lists then skipped the faculty filter. Other checks happened to refuse the rows, but no rule refused the account itself.

## What changed

- **Role permissions** (`Permissions.cs`). `results.import` and `results.export` were removed from `CollegeAdmin`. `Student` never had them. `SuperAdmin` (all permissions) and `FacultyAdmin` keep them.
- **One rule in the service: `EnsureCanImportResults`.** It allows a super admin, and a faculty admin whose account names a faculty. Everyone else gets "Only the central exam office and faculty admins can import results." A faculty admin with no faculty gets "Your account is not linked to a faculty…". The rule runs at the start of the page, validation, commit, template download, export and error report. It also runs in `GetEffectiveCollegeId`, which every schedule and subject list goes through.
- **College admin branches removed.** Colleges, schedules and the per-row checks have no college admin path any more. The college list returns nothing for anyone but a super admin or a faculty admin.
- **Faculty scope for every lookup** (`ApplyFacultyScope`):
  - Exam schedules: a faculty admin sees only exams of the faculty's programs. This covers the schedule lists, the selected schedule, and the exams the import may create forms on.
  - Exam forms found by roll number: only forms at the faculty's colleges and for the faculty's programs. A faculty admin with no colleges finds none.
  - A super admin sees what the office filter shows. In the central office that is every faculty.
- **Per-row check** (`CanAccessRegistration`). A row may write to a form only when the form's college is one of the faculty's colleges and the form's exam belongs to one of the faculty's programs. Otherwise the row gets "The student's exam registration is outside your faculty: its college or program belongs to another faculty."
- **Page.** `ResultImportsController.Index` answers 403 Forbidden when the service refuses. `ResultImportPageViewModel` loses `IsCollegeAdmin` and `CollegeId`, which no page used.
- **Precedence.** A user who is both super admin and faculty admin is treated as super admin everywhere in the import, as in `UserScopeExtensions`. Before, some lookups applied the faculty filter to such a user.

Standard offices need no extra rule. The office filter in `AppDbContext` already hides every other office's rows from a standard office's users. The faculty scope above then narrows a faculty admin to their own faculty inside that office.

## Why this way

- **Permissions and service, not one or the other.** The seeder that writes role permissions runs only in Development. In production, role grants live in the database and can be changed in Role Permission Manager. A guard in the service keeps a college admin out even if their role holds the permission.
- **Faculty, not only college.** The request was "to their faculties data only". The college check alone let a faculty admin write into another faculty's exam at a college both faculties use. The program's faculty is the field the rest of the app uses for faculty scope (`UserScopeExtensions.ApplyScope`).
- **Export went with import.** The export on this page uses the same exam selection and the same validation tokens as the import. A college admin can no longer open the page, so keeping `results.export` would only have left an endpoint they cannot reach from the menu.

## How it was checked

- New tests in `ExamResultImportAccessTests.cs` (12 cases):
  - Role permissions: only `SuperAdmin` and `FacultyAdmin` hold `results.import` and `results.export`.
  - A college admin is refused by every service entry point (page, lists, template, export, validation on both paths, commit, error report), and nothing is written.
  - A faculty admin with no faculty is refused.
  - A faculty admin of another faculty at the same college sees no exam, gets "not found" for the selected exam, and gets the per-row error when the rows name their exam. A commit of that upload is refused.
  - A faculty admin signed in to another office finds none of this office's forms.
  - A faculty admin of the exam's faculty imports by row.
  - A super admin in the central office sees the faculties and validates an upload.
- The existing import tests ran as a college admin. They now run as a faculty admin of the seeded faculty, and both seeded programs belong to that faculty. The test that expected "outside your college scope" now expects "outside your faculty".
- Whole test project: 732 pass. The 3 known `StudentDashboardServiceTests` failures remain, as on `develop`.
- Not checked: the page was not opened in a browser, and no test sends a request through the controller. So `Index` returning 403 and the menu entry disappearing for college admins were checked by reading the code, not by running them.

## Deploying it

- No database migration and no settings.
- **Production: no change to stored data.** The permission seeder runs only in Development, so role grants in production stay as they are. When the Result Import page is deployed, grant `results.import` and `results.export` to `SuperAdmin` and `FacultyAdmin` only: `Migrations/Prod_GrantResultImportAndPublishPermissions.sql` does that (I5). If `CollegeAdmin` holds them in production, remove them in Role Permission Manager. Until then the service refuses college admins anyway, but the menu entry shows and leads to a 403 page.
- Read-only check of which roles hold the permissions. It is one statement and returns one table. It took under a second on local FUExamsDb:

  ```sql
  SELECT r.Name AS RoleName, p.Name AS PermissionName FROM RolePermissions rp JOIN Roles r ON r.Id = rp.RoleId JOIN Permissions p ON p.Id = rp.PermissionId WHERE p.Name IN ('results.import', 'results.export') ORDER BY r.Name, p.Name
  ```

  On local FUExamsDb on 6 December 2026 it listed `CollegeAdmin`, `FacultyAdmin` and `SuperAdmin`, each with both permissions.
- **Development databases.** The next time the app starts in Development, `PermissionSeeder` removes `results.import` and `results.export` from `CollegeAdmin`, as it does for any grant no longer in `RolePermissions`.
- What users notice: college admins no longer see "Result Import / Export". A faculty admin no longer sees other faculties' exams at a shared college, and rows for those exams are rejected.

## Left open

- **Role Permission Manager still lets a super admin tick these permissions for `CollegeAdmin` or `Student`.** The tick has no effect, because the service refuses those roles, but the screen does not say so.
- **`GetAcademicYears`, `GetLevels` and `GetExamSchedules` answer a refusal with a server error, not 403.** Before this change that happened only for a college outside the faculty. Now it also happens to a role that holds the permission by hand. Nobody reaches these from the page without the permission.
- **Who counts as the central office is decided by role.** A super admin signed in to a standard office sees only that office's data, through the office filter. No rule ties the super admin role to the central office.
