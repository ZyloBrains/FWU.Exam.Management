# C2 · Student registrations bind only to the student's own login

Saving a student registration could take over any login account, SuperAdmin included: the service found the account by the email typed on the form and reset its password to the date of birth typed on the form. A registration is now bound only to an account already linked to it that holds no role but Student, an existing account's password is never changed, and the controller checks the create, edit and delete permissions on each action.

## What was wrong

In `Infrastructure/Services/StudentRegistrationService.cs`, the login account came from what the form said.

- `EnsureStudentAppUserAsync` runs on Create and Edit, and so for every row of an Excel import, which goes through Create. It found the account with `userManager.FindByEmailAsync(studentRegistration.Email)`, the email just typed, and fell back to `FindByNameAsync(loginId)` (the registration number, or the email when there is none).
- For an existing account it copied the registration onto it (email, UserName set to the registration number, full name, `IsActive`, `FacultyId`, `CollegeId`) and added the Student role. Then it checked the password against `DateOfBirthBS` from the form. If they did not match, `SetPasswordHashDirectly` wrote the date of birth into `PasswordHash`, skipping the password validators.
- `SyncStudentUserNameAsync`, called from `GenerateRegistrationNumberAsync` (Create runs it too), renamed whichever account had the registration's email to the registration number.
- `UpdateStatusAsync` set `IsActive` on whichever account had the registration's email.

So anyone who could save a registration could type the SuperAdmin's email and any date of birth. The SuperAdmin account was renamed to the new registration number, given the Student role and that date of birth as its password, and the attacker could sign in as SuperAdmin. The status action could enable or disable any account the same way.

`StudentRegistrationsController` checked only `students.view`, at class level, which FacultyAdmins hold. Create, Edit, Delete, DeleteAjax, ImportExcel, UpdateStatus, GenerateRegistrationNumber and SendNotifications had no permission of their own, and ImportExcel had no antiforgery check. With the code's default role permissions FacultyAdmin also holds `students.create`, `students.edit` and `students.delete`, so per-action checks alone would not have stopped the attack above; the binding change does.

Not in the audit: the by-id reads in the service (`GetStudentRegistrationByIdAsync`, the existing-row read in `UpdateStudentRegistrationAsync`, `DeleteStudentRegistrationAsync`, `GenerateRegistrationNumberAsync`, `UpdateStatusAsync`) did not apply `ApplyScope`. An admin could open, edit, delete or toggle a registration outside their college or faculty by changing the id.

## What changed

**Which account a registration may touch.** New private `FindLinkedStudentUserAsync(registration, legacyEmail)` matches an account only through, in this order:

1. UserName equal to the registration number;
2. the `AppUserId` on the registration's `StudentAdmission`;
3. (legacy) UserName equal to the email the registration already had on file before this save.

The typed email is never used to find an account. If the account found holds any role other than Student, the method logs a warning ("resolves to non-student account … refusing to bind it") and throws the new `StudentAccountConflictException`. An account with no roles passes and, as before, is given the Student role. Create turns the legacy link off (`GenerateRegistrationNumberCoreAsync(…, allowLegacyEmailLink: false)` and `previousEmail: null`). Edit passes the email it read before the update; the old fallback read the stored email after the new one was saved, so it never fired. `GenerateRegistrationNumberAsync` and `UpdateStatusAsync` use the stored email.

**Emails another account owns.** New `EnsureEmailNotUsedByAnotherAccountAsync`. Before a new account is created, or before the linked account's email is changed, an email whose `NormalizedEmail` belongs to any other account is refused: "This email address already belongs to another account. Enter a different email for the student." An unchanged email is not checked. When no account is linked and the registration has no number yet, the new account would be named after the email; if that UserName is taken, the save is refused with "A login account with this identifier already exists and is not linked to this registration."

**Passwords.** The block that compared the password with `DateOfBirthBS` and rewrote `PasswordHash` for an existing account is deleted. Saving a registration never changes an existing account's password, and an existing account no longer needs a date of birth to be saved. New accounts still get the date of birth (see Left open).

**Renames and status.** `SyncStudentUserNameAsync` renames only the linked account; on a conflict it logs "Skipped UserName sync for student {Id}" and leaves the account alone. `UpdateStatusAsync` loads the registration through `ApplyScope`, then sets `IsActive` only on the linked student account (none on a conflict) and only when the value differs.

**Scope.** `ApplyScope(userContext)` is added to `GetStudentRegistrationByIdAsync`, the existing-row read in `UpdateStudentRegistrationAsync` (it now throws `KeyNotFoundException` when the row is missing or out of scope, and Edit returns 404), `DeleteStudentRegistrationAsync` (an out-of-scope id deletes nothing), `GenerateRegistrationNumberAsync` (returns null; the action answers "Student not found.") and `UpdateStatusAsync`. A SuperAdmin sees every registration, a CollegeAdmin their college, a FacultyAdmin their faculty.

**Permissions per action.** `students.create` on Create (GET and POST) and ImportExcel; `students.edit` on Edit (GET and POST), UpdateStatus, GenerateRegistrationNumber and SendNotifications; `students.delete` on Delete (GET and POST) and DeleteAjax. `students.view` stays at class level. ImportExcel gets `[ValidateAntiForgeryToken]`; its form uses the form tag helper, which already adds the token.

**The error staff see.** `StudentAccountConflictException` (`Domain/Exceptions`) derives from `InvalidOperationException`, and its doc comment marks the message as safe to show. Create and Edit catch it and put the message on the Email field; Edit now redirects only when the model state is still valid. Create also resets `Id` and `PermanentAddressId`, which EF had set before the rollback, so the corrected form can be posted again. ImportExcel's existing per-row catch reports it as that row's error.

No new settings, permissions or database objects.

## Why this way

- **Never find an account by a typed email**, not even a plain student's. That is what let anyone who can save a registration take over whichever account owned the email (doc comment on `FindLinkedStudentUserAsync`). The comment describes the three links as ones the person saving the form cannot type in; Left open lists an exception.
- **Legacy link only from data on file.** Accounts created before registration numbers became the login id were named after the email, so the stored email still finds them. A brand-new registration has no such account, so Create turns the link off (code comments).
- **A conflict stops the save.** The registration is not saved against the wrong account, and staff see the reason on the form. In the UserName sync and the status toggle there is no form: the account is left alone and the warning is logged.
- **Email check wider than the audit's sketch.** It also runs when the linked account's email changes, so a registration cannot copy another account's email onto the student's account. Unchanged emails are skipped so that registrations with historical duplicates stay editable (code comments).
- **Delete the password reset, do not guard it.** Saving a registration used to reset the password to the date of birth on the form, which let anyone who could edit a registration take over the bound account (code comment). This is also the "delete the reset-to-birth-date block" step of H2.
- **A dedicated exception type.** Create and Edit catch only `StudentAccountConflictException`, so other `InvalidOperationException` messages still do not reach the form.
- **Per-action permissions,** as the audit asked.

## How it was checked

- No automated tests were added or changed, and no existing test covers `StudentRegistrationService` or this controller.
- Apart from building, no other check was made.
- At this commit the full suite has 323 tests, and all pass except the three `StudentDashboardServiceTests` cases that already failed on `develop` (the H19 commit marks them `Category=KnownFailure`). The test project references the Web project, so that run compiles this change.

## Deploying it

- No database script and no new setting.
- **Permissions.** The actions listed above now need `students.create`, `students.edit` or `students.delete`. Role permissions are read from the `RolePermissions` table. In the code defaults (`Permissions.RolePermissions`) FacultyAdmin has all four `students.*` permissions and CollegeAdmin has none. Check production before the release: a role that should manage registrations but holds only `students.view` now gets access denied on these actions.
- **What staff will notice.**
  - Saving a registration no longer puts the student's password back to the date of birth. For a forgotten password, use User Management > Reset Password (`users.edit`), or the Forgot password page if the student has confirmed their email.
  - A registration whose email another login already uses cannot be saved. This includes a new registration for a person who already has a login, for example from an earlier registration.
  - A registration that resolves to a staff account shows "The login account linked to this registration is not a student account…".
  - Registrations outside the admin's college or faculty give 404 on Details, Edit and Delete.
- **Watch after release.** The warnings "resolves to non-student account" and "Skipped UserName sync for student" point at registrations whose data collides with a staff account.

## Left open

- **Closed in a later commit; see [C2 follow-up](C2-registration-number-binding.md).** At this commit the registration number can still be supplied: `RegistrationNumber` is in the `[Bind]` lists of Create and Edit, although the views do not render it, and ImportExcel reads it from column 7. Edit ignores a posted number once the registration has one, but Create, the import, and Edit of a registration that has no number yet keep it, and `FindLinkedStudentUserAsync` looks the account up by it first. Login accounts are not tenant-scoped. The unique index on (`TenantId`, `RegistrationNumber`) blocks this inside one tenant and the role check keeps staff accounts out, but a hand-made request or an import row that names a student's registration number from another tenant binds that student's account and overwrites its email, name, college and faculty.
  From reading the code (not run), that is enough to take the account over: the new email is saved unconfirmed, the anonymous Resend Email Confirmation page sends a confirmation link to it, and once it is confirmed, Forgot Password sends a reset link there. The student's user name, their registration number, does not change.
  To close it: stop binding `RegistrationNumber` on Create and Edit (see M3), check imported numbers, and match an account only within the registration's own tenant.
- **H2 is still open.** This change removes only the reset of an existing account's password on save. New accounts (Create, ImportExcel, and Edit when no account is linked yet) still get the BS date of birth as their first password, written with `SetPasswordHashDirectly` so the password validators do not run, plus the `must_change_password` claim. `BulkUserCreationService` does the same. `SendStudentRegistrationNotificationsAsync` still emails and texts the date of birth as the password; because saves no longer reset it, that message is wrong for a student who has changed theirs (for example when staff use Send notifications later).
- Link 2 trusts `StudentAdmission.AppUserId`. Before C5, admins could set it on the admission forms; after C5 only a SuperAdmin can change it.
- `SendRegistrationNotificationsAsync` reads the registration without `ApplyScope`, so Send notifications works for a registration outside the caller's college or faculty (the message goes to that student).
- Create and Edit accept any posted `CollegeId`. The new scope checks cover reading a registration, not the college it is saved to.
- **Repeat registrations.** A new registration for a person who already has a login, for example from an earlier registration, cannot reuse that email, and nothing attaches it to the existing login. Decide how this case should work.
- Nothing looks for past misuse. A staff account the old code bound would now hold the Student role as well, and may have a registration number as its UserName and a date-of-birth password. A query for accounts that hold Student plus another role finds them.
