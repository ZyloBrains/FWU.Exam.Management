# C2 follow-up · Registration numbers are unique across the system and never reach someone else's account

C2 stopped a registration from taking over a login account through a typed email. One route was still open: a registration number, posted by hand or read from an Excel import, picked the login account of that name in any tenant. Now a registration number is unique across the whole system, enforced in the code and by the database, a new registration never takes over an existing account, and the registration forms no longer accept a number at all.

## What was wrong

Students sign in with their registration number: it is the account's `UserName`. `StudentRegistrationService.FindLinkedStudentUserAsync` decides which account a registration is bound to, and its first rule was "the account whose `UserName` is the registration number". Three facts made that unsafe:

- Login accounts have no tenant, but the database only kept registration numbers unique within a tenant (an index on `TenantId, RegistrationNumber`). The same number could exist in two tenants, while only one account can carry it as a name.
- `RegistrationNumber` was in the `[Bind]` lists of `StudentRegistrationsController.Create` and `Edit`, although neither form renders it. A hand-made request could post one.
- `ImportExcel` reads the number from column 7, as free text.

So a user with `students.create` could create or import a registration whose number was another student's login name. `EnsureStudentAppUserAsync` then treated that student's account as this registration's: it wrote the posted email onto it (unconfirmed), with the posted name, college and faculty. The attacker could then request a confirmation link at the new address (Resend Email Confirmation) and, once confirmed, a password reset (Forgot Password). The same worked with a login name that is not a number at all: older student accounts are named after their email, and an account stays behind when its registration is deleted.

The same lookup served two other places: `StudentAdmissionService.ResolveStudentUserIdAsync`, which sets the account an admission belongs to, and `PaymentReconciliationService`, which uses it as a fallback to find the student to notify about a payment.

The number generator could also produce a number another tenant already used. It counts only the current tenant's registrations, and the parts of a number (faculty short name, or "00" without a program; academic-year code; level; program) are not unique to a tenant. Before this change, such a collision silently bound the other tenant's student's account.

This was found while documenting C2, by reading the code. It was not run against a real system; the new tests reproduce it on the in-memory database.

## What changed

**The rule.** A registration number is unique across the whole system. In the database the index on `(TenantId, RegistrationNumber)` is replaced by a unique filtered index on `RegistrationNumber` alone (`IX_StudentRegistrations_RegistrationNumber`). SQL Server's default collation ignores letter case, so `REG-1` and `reg-1` count as the same number, as they do for login names. EF adds a plain index on `TenantId`, which the old composite index used to cover.

**One check for "is this number someone else's".** New `RegistrationNumberOwnership.IsHeldByAnotherRegistrationAsync(context, number, registrationId)` in `Infrastructure/Data`. It ignores the tenant query filter and compares upper-cased values, so it gives the same answer as the index on any database collation.

**A new registration never takes over an existing account.** `CreateStudentRegistrationAsync`, used by the form and by every import row:

- trims a supplied number and checks it with the new `RegistrationNumberRules.IsWellFormed` (`Domain/Validation`): ASCII letters and digits plus `-`, `.` and `_`, starting with a letter or digit, at most 50 characters. An email address, spaces, `/` or look-alike Unicode letters are refused;
- refuses a supplied number that any registration already carries;
- after the number is settled, refuses to go on if any account already has the new registration's login name (`EnsureStudentAppUserAsync` with `isNewRegistration: true`). This also stops an import from claiming an account named after an email or left behind by a deleted registration.

Each refusal throws `StudentAccountConflictException`, rolls the registration back, and says what to do ("… Leave it blank so one is generated"). The exception now carries the form field it is about (`Field`); the controller shows email problems on the Email field and everything else in the form's summary (the forms have no registration-number field). The import reports each as "Row N: …" and goes on with the next row.

**The generator skips numbers in use.** `GenerateRegistrationNumberCoreAsync` builds the number as before, then moves to the next index while the candidate is carried by any registration or is the name of an existing account. It gives up with an error after 1,000 tries.

**Existing registrations.** `FindLinkedStudentUserAsync` now tries the admission's `AppUserId` first (set by administrators), then the account named by the number, then the legacy email link. The number counts only when no other registration carries it; otherwise it throws as before. A login name is never changed to a number another registration also carries (`SyncStudentUserNameAsync` and the rename in `EnsureStudentAppUserAsync` skip it with a logged warning). With the new index, a shared number cannot exist once the database script has run; these checks cover the time before it runs.

**Admissions and payment notifications.** `ResolveStudentUserIdAsync` leaves the admission unlinked, and `PaymentReconciliationService` skips its by-number fallback, for a number another registration carries.

**Forms.** `RegistrationNumber` is removed from both `[Bind]` lists. The number comes from the generator, or from the import, which builds the entity in code.

## Why this way

- **Unique across the system, in the database.** A registration number is the student's login name, and login names belong to no tenant. The code checks catch it at the front door; the index catches what the code cannot, such as two imports of the same number at the same moment.
- **A new registration has no account yet.** Creating one never needs an existing account, so refusing any account found by its login name closes the takeover for every kind of login name (number, email, or left over), not only the ones another registration carries. The rule "the account named by the number belongs to the registration carrying it" holds only for registrations that already exist.
- **The admission link first.** It is set by administrators (SuperAdmin only, since C5) and names an account directly. A number match is a weaker hint.
- **A strict format for supplied numbers.** Identity matches login names after Unicode normalisation and upper-casing, the database compares them by its collation, and the two can disagree on look-alike characters. Keeping numbers to plain ASCII removes the difference. Identity's default login-name characters do not include `/` or spaces, so numbers with them could never name an account anyway.
- **Skip, do not fail, in the generator.** Staff never type the number, so a collision must not reach them as an error they cannot fix.
- **A guard in the migration.** The new index cannot be built while a number is shared. The script stops with a message that says what to fix instead of a bare duplicate-key error, as the earlier migration does for grade bands.
- **Old indexes only if present.** Production has no `IX_StudentRegistrations_TenantId_RegistrationNumber` (checked on 3 December 2026; its registration numbers were never unique even within a tenant). The script drops that index only if it exists, and creates `IX_StudentRegistrations_TenantId` only if it does not.

## How it was checked

`StudentRegistrationAccountBindingTests` (new), 23 test cases (18 `[Fact]` and one `[Theory]` with 5 rows). They run the real `StudentRegistrationService` and `StudentAdmissionService` with Identity's `UserManager` on in-memory SQLite, with the tenant interceptor in place, acting as a SuperAdmin in tenant 1. "Another tenant's student" is a tenant-2 registration with its own account.

- **Create, refused, with the other account unchanged:** that student's number; their number in other letter case; the login name of an account named after its email; the login name of an account whose registration is gone; malformed numbers (a space, `/`, a leading `-`, a long-s look-alike, Unicode hyphens), refused before anything is saved.
- **Create, working:** a free number names the new account; with no number, one is generated and names the account (Student role, must-change-password claim); the generator skips a number another tenant uses and a number a leftover account is named after.
- **Edit:** a normal edit updates the student's own account (email unconfirmed, name, same password, same login name); a registration whose admission names its account can be edited even when its number is shared.
- **Status and generation:** deactivating a registration deactivates its own account; generating a number renames the account that was named after the email.
- **Admissions:** linked to the student's own account when the number is theirs alone.
- **Data from before the new index** (the test drops the index first): Edit of a registration whose number another tenant also carries is refused, deactivating it leaves the other student's account active, and an admission for it is left unlinked.
- **Model and forms:** the unique index is on `RegistrationNumber` alone; `Create` and `Edit` do not bind `RegistrationNumber`.

Mutation checks: with the ownership check switched off, 5 of these tests fail; with the "new registration never takes over an account" guard switched off, the leftover-account test fails. Both were restored afterwards.

The production script (`…/20261203022724_MakeRegistrationNumberUniqueAcrossTenants.sql`, as committed, run with `sqlcmd` without `-I`) was tested on a throwaway LocalDB database built from the migrations: with the same number in two tenants in different letter case it stopped with error 51001 and changed nothing; with the duplicate corrected it applied; run again it changed nothing; afterwards the index refused a case variant in a third tenant.

The change was reviewed by three independent agents (an attacker's view, a regression view and a test-evidence view). Their findings shaped the final change: the takeover through email-named and leftover accounts, generator collisions, letter case and look-alike characters, the admission link coming first, and where the message is shown. What they found that is outside this change is listed under Left open.

At this commit the full suite has 589 tests, and all pass except the three known `StudentDashboardServiceTests` failures, marked `Category=KnownFailure` (see H19).

Not covered: the message as the form and the import page show it (no test sends HTTP requests, audit H24), and the payment-notification path.

## Deploying it

- **Run the new script before this code is deployed, after the 20261202122204 script:** `FWU.Exam.Management.Infrastructure/Data/Migrations/20261203022724_MakeRegistrationNumberUniqueAcrossTenants.sql`. It is quick (one index on `StudentRegistrations`) and safe to run twice.
- **Duplicates are more likely in production than the old index suggests:** production never had that index, so even one tenant can hold the same number twice.
- **If it stops with error 51001**, a registration number is used by more than one registration. Nothing was changed. List them, decide which registration each number belongs to, correct the others, and run the script again:

  ```sql
  SELECT RegistrationNumber, COUNT(*) AS Registrations,
         STRING_AGG(CONCAT(Id, ' (tenant ', TenantId, ')'), ', ') AS RegistrationIds
  FROM StudentRegistrations
  WHERE RegistrationNumber IS NOT NULL
  GROUP BY RegistrationNumber
  HAVING COUNT(*) > 1;
  ```

- **What staff will notice.** In the Excel import, the Registration Number column must be blank (one is generated), or a number in the format above that no registration uses yet and no login account is named after. Other rows fail with "Row N: …" and the rest import as before. The Create and Edit forms are unchanged.
- **Watch** the log for "refusing to bind an account", "refusing to adopt it" and "Kept login name". Each points at data that collides with another student's.

## Left open

- `PermanentAddressId` is still bound on Edit, and the service updates whichever address row the posted id names. Addresses have no tenant, so a user with `students.edit` can overwrite another student's, a college's or an applicant's address. Take the id from the stored registration instead.
- The legacy link by email (an account named after the email the registration had on file) still trusts that email. An administrator who sets a registration's email to an old login email of another student, then generates a number, can rename that student's account. Require the account's current email to match as well, or rename the remaining email-named accounts once and drop the link.
- Create and Edit accept any posted `CollegeId`, and `SendRegistrationNotificationsAsync` reads the registration without scope (from the C2 document).
- Deleting a registration still leaves its login account behind. It can no longer be claimed by a new registration, but nothing disables it.
- No test sends the form or the import through HTTP.
