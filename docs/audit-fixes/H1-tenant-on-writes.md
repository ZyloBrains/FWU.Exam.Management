# H1 · Marks and enrolments stay in the tenant that owns them

Marks that colleges entered were saved under the central tenant, where the faculty that owns the student could not see them, and the enrolment edit form could overwrite a row in another college or tenant, its `TenantId` included. New result rows now take their exam registration's tenant, an update can no longer change a row's `TenantId`, and enrolment reads and writes by id check the caller's scope.

## What was wrong

**Marks saved in tenant 1.** Four paths created `ExamSubjectResult` rows with `TenantId = 1`, the central tenant:

- `CollegeAdminMarksService.SaveMarksCoreAsync`, behind `SaveMarksBulkAsync` and `SaveCollegeMarksBulkAsync`;
- `CollegeAdminMarksService.ImportMarksFromExcelAsync`;
- `TheoryMarksService.SaveTheoryMarksAsync`;
- `PracticalMarksService.SavePracticalMarksAsync`.

`TenantSaveChangesInterceptor` fills `TenantId` on a new row only when it is 0, so the 1 was kept. The tenant query filter in `AppDbContext` shows a faculty tenant only its own rows, so the faculty that owns the registration could not see those results. The audit found 2 registrations and 14 results in the wrong tenant on the dev database.

**Updates could move a row.** The interceptor looked at added rows only. A modified row was saved with whatever `TenantId` it carried.

**Semester enrolment by id.** `SemesterEnrollmentService.UpdateEnrollmentAsync` called `context.SemesterEnrollments.Update(enrollment)` on the entity bound from the edit form. `Update()` writes every column by primary key, and query filters do not apply to it. A college or faculty admin could post the id of any enrolment, in another college or another tenant, and overwrite it, `TenantId` included if they added it to the form. `Update()` also wrote the columns the form does not post (student, semester, dates, grade points) from whatever the request carried, or their defaults. `GetEnrollmentByIdAsync`, `DeleteEnrollmentAsync` (`FindAsync`) and `EnrollmentExistsAsync` used the bare `DbSet`: the tenant filter applied, but not the college or faculty scope, so a college admin could open or delete another college's enrolment in the tenants they can see. The list already limited college admins to their own college.

## What changed

**New result rows take the registration's tenant.** In the three bulk-save methods, the query that finds the valid registrations keeps its conditions (the schedule, the college being marked, active, status at least `CollegeVerified`) but returns a dictionary from registration id to `TenantId` instead of a set of ids. A new `ExamSubjectResult` gets that tenant. `ImportMarksFromExcelAsync` already has the `ExamRegistration` loaded and uses `examReg.TenantId`. Existing result rows are updated in place and keep their tenant.

**The interceptor keeps the stored tenant on update.** `TenantSaveChangesInterceptor` now also visits `Modified` entries of `ITenantScoped` entities (`Faculty` stays excluded, as before). The new `KeepStoredTenant` does nothing unless `TenantId` is marked modified. If the value differs from the original, it puts the original back and logs a warning: "Ignored an attempt to change TenantId from {StoredTenantId} to {RequestedTenantId} on {EntityType}." Either way it marks `TenantId` unmodified, so the column is left out of the `UPDATE`. New rows are handled as before: 0 becomes the request's tenant, any other value is kept. As before, the interceptor does nothing when the request has no tenant.

Two consequences worth knowing:

- An entity attached with `Update()` has the posted values as its original values, so a forged `TenantId` is dropped from the `UPDATE` without a warning. The warning fires when code changes the `TenantId` of a row it loaded.
- An edit screen that calls `Update()` on a form that does not post `TenantId` (so 0) no longer writes 0 into the column.

**Enrolment by id is scoped.** The new private `SemesterEnrollmentService.ScopedEnrollments()` returns the enrolments whose admission passes `StudentAdmissions.ApplyScope(userContext)`: SuperAdmin all, CollegeAdmin their college, FacultyAdmin their faculty's programs, anyone else none. `GetEnrollmentByIdAsync`, `DeleteEnrollmentAsync` and `EnrollmentExistsAsync` use it. `UpdateEnrollmentAsync` loads the stored row through it and copies only the seven fields on the edit form: `EnrollmentType`, `EnrollmentStatus`, `PaymentStatus`, `ResultStatus`, `TotalFee`, `PaidAmount` and `TotalCredits`. It now returns `Task<bool>` (`ISemesterEnrollmentService` changes to match): false when the id is missing or out of scope, and `SemesterEnrollmentsController.Edit` (POST) then returns 404. The Details, Edit and Delete pages already return 404 when the lookup finds nothing.

## Why this way

- **The registration's tenant.** From the code comment: a new result row is stored in its registration's tenant, never a fixed one, so the owning faculty can see it. It is also the audit's fix. Leaving `TenantId` at 0 for the interceptor would use the request's tenant instead, and a college admin's queries reach every tenant in `TenantContext.CollegeTenantIds`, so the request's tenant need not be the registration's.
- **Put the value back, do not throw.** The audit's sample throws when `TenantId` is marked modified. The code comment explains why that would not fit: `Update()` on a form-bound entity flags every column as changed, `TenantId` included, so every edit screen that saves that way would fail, honest ones too. Leaving the column out of the `UPDATE` protects the stored value and keeps those screens working.
- **Load and copy for enrolment.** The audit's advice for edit actions is to copy fields onto an entity loaded through `ApplyScope`. The service does that. The controller still binds the `SemesterEnrollment` entity, and the service decides which of its fields to use. From the code comment: the student, semester, tenant and dates are not editable on that form, and a form-bound entity carries defaults for them.
- **Scope through the admission.** `SemesterEnrollment` has no college of its own. From the code comment: the enrolment must hang off an admission the caller may manage, and `ApplyScope` for `StudentAdmission` already defines that.
- An id outside the scope gets the same 404 as an id that does not exist.

## How it was checked

- This change adds no tests and changes none.
- Existing tests run the changed marks methods on the SQLite `TestDb`, which installs `TenantSaveChangesInterceptor`: `TheoryMarksServiceTests`, `PracticalMarksServiceTests`, `CollegeAdminMarksServiceTests`, `CollegeAdminMarksServiceBatchTests` and `CollegeAdminMarksImportTests`. They pass. Their seed data uses tenant 1 (`TestData.TenantId`), the value the old code hard-coded, so they would pass with or without this change.
- No test calls `KeepStoredTenant` or the enrolment by-id methods, and no live check is recorded for this change.
- At this commit the full suite has 344 tests, and all pass except the three `StudentDashboardServiceTests` cases that already failed on `develop` (the H19 commit marks them `Category=KnownFailure`).

## Deploying it

- No database script, setting or permission.
- Marks entered after the release are stored in the registration's tenant, so faculty users see the results colleges enter for their students.
- Enrolment Details, Edit and Delete return 404 for an enrolment outside the user's college (CollegeAdmin) or faculty's programs (FacultyAdmin).
- Rows written before the release are not moved: results created by the old code stay in tenant 1. To list results whose tenant differs from their registration's:

  ```sql
  SELECT esr.Id, esr.TenantId, er.TenantId AS RegistrationTenantId
  FROM ExamSubjectResults esr
  JOIN ExamRegistrations er ON er.Id = esr.ExamRegistrationId
  WHERE esr.TenantId <> er.TenantId;
  ```

  Moving them needs a hand-run SQL update, since the interceptor now ignores `TenantId` changes made through EF.
- Watch the logs for "Ignored an attempt to change TenantId". Each one is code that tried to move a loaded row to another tenant.

## Left open

- The interceptor still keeps any non-zero `TenantId` on a new row, so a new row can arrive with another tenant's id (listed in `AUDIT-REMAINING-WORK.md`). A check for that has to allow the marks paths, which now write the registration's tenant on purpose.
- `Update()` still writes by primary key with no tenant condition. On other edit screens that save the whole posted entity, `TenantId` now stays put, but the other columns of a row in another tenant can still be overwritten unless the screen loads the row through scope first (audit M3).
- No data fix: results already in tenant 1 stay there, and the 2 registrations the audit found in the wrong tenant are not looked at. This change does not touch how registrations get their tenant.
- `DeleteEnrollmentAsync` returns nothing, so `DeleteConfirmed` and `DeleteAjax` report success for an id outside the scope, though nothing is deleted.
- No automated test for the new behaviour.
