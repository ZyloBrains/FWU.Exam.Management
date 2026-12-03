# C10 · Re-exam marks and admissions come only from the student's own records

Re-exam forms could start with another student's marks, and a student's first exam form could take over a classmate's admission, semester enrolment and fee exemption, because neither lookup asked which student a record belonged to. Exam forms now record their student, and marks and admissions are taken only from that student's own records.

## What was wrong

**Carried-forward marks.** `ExamRegistrations` had no student column. When a re-exam form was created or a subject was added to one, three places looked for an earlier result to carry marks from: `StudentDashboardService.CreateExamRegistrationAsync`, `StudentDashboardService.ReapplyExamRegistrationAsync` and `ExamRegistrationService.UpdateRegistrationSubjectsAsync`. Each took the newest active result for the subject in any earlier schedule of the same program and semester. No student was in the filter, so the form started with whoever's result was newest: their internal marks, and their external marks for the papers not being re-sat.

**Admissions.** In `CreateExamRegistrationAsync`, when no admission was linked to the login (`StudentAdmissions.AppUserId`), the code took the first active admission with the same college and program as the student's registration, or failing that the schedule's college and program. It then wrote the student's user id into that admission's `AppUserId` if it was empty, which tied it to the wrong login for good, and put that admission's semester enrolment on the new form. `ResolveStudentAdmissionAsync`, which serves `IsStudentFeeExemptAsync`, `GetCurrentSemesterIdForStudentAsync`, `GetStudentAdmissionByUserIdAsync` and `GetSubjectOfferingsForStudentAsync`, had a similar fallback when the registration had no `StudentAdmissionId`: the newest active admission in the same college and program. A student could see a classmate's semester and get a classmate's fee exemption. The audit counted 45,541 unlinked active admissions in the dev database.

Two points the audit does not mention: `CreateExamRegistrationAsync` never looked at the registration's own `StudentAdmissionId` before guessing, and it used the guessed admission's enrolment even when that admission already belonged to another login (only the `AppUserId` write was skipped).

## What changed

**A student key on exam forms.**

- `ExamRegistration.StudentRegistrationId` (nullable) with a `StudentRegistration` navigation. `AppDbContext` adds a foreign key to `StudentRegistrations` with `DeleteBehavior.Restrict`, and an index on `(StudentRegistrationId, IsActive)` filtered to rows where the key is set.
- `StudentDashboardService.CreateExamRegistrationAsync` fills it from the student registration it loads, on every form a student creates.
- The column, the foreign key, the index and a back-fill from payment vouchers reach the database through the migration in the separate MIG commit (see [MIG](MIG-database-migration.md)).

**Marks carried only from the same student.** Two new helpers in `ExamRegistrationBinder`:

- `ResolveStudentRegistrationIdAsync(context, registration)`: the form's own key; for a form without one, the student on its `ApplicationVoucher`; otherwise null.
- `FindPreviousResultForStudentAsync(context, studentRegistrationId, subjectOfferingId, previousScheduleIds)`: the newest active result for the subject in the earlier schedules, on an active form of this student. A form counts as the student's by its key or, where the key is empty, by its voucher's student. With no student it returns null.

All three carry-forward sites now call `FindPreviousResultForStudentAsync`. `UpdateRegistrationSubjectsAsync` takes the student from the form's confirmed payment log, else from `ResolveStudentRegistrationIdAsync`. `ReapplyExamRegistrationAsync` uses the student id it is given, and `CreateExamRegistrationAsync` the student registration it loaded. What is carried is unchanged: internal marks always, external marks only for papers not being re-sat.

**Admissions only through the student's own link.** In `CreateExamRegistrationAsync` and `ResolveStudentAdmissionAsync`, when no admission is linked to the login, the only other source is the admission the student's registration points at (`StudentRegistrations.StudentAdmissionId`). The college-and-program guesses are gone. `AppUserId` is still filled on first use, but only on the student's own admission. A student with neither link has no admission: no semester enrolment on the form, no fee exemption, no current semester.

## Why this way

- The audit asked for a real student key on `ExamRegistration`. Per the comment on the property, it is set when the form is created and never inferred afterwards. The admin create and edit actions in `ExamRegistrationsController` do not bind it, so it cannot be changed there.
- `Restrict` on delete, from the comment in `AppDbContext`: "a student with exam forms cannot be deleted out from under their marks."
- In the binder, a form without the key falls back only to its payment voucher. It never works the student out from college, program or name (comment on `ResolveStudentRegistrationIdAsync`).
- The back-fill uses vouchers only. The audit suggested vouchers and enrolments; the migration leaves enrolments out on purpose, because older forms could be attached to a classmate's enrolment.
- When the student cannot be established, nothing is carried: a form starts with blank marks rather than a classmate's.
- Admissions follow the same rule. The comment in `CreateExamRegistrationAsync` says the college-and-program pick "hands a classmate's admission, semester enrolment and fee exemption to whichever student applies first, for good."

## How it was checked

7 new test cases, all `[Fact]`.

`ExamRegistrationServiceTests` (3 added). The seed has a student with an earlier regular form and a paid partial re-exam form, plus a classmate who sat the same subject in the same earlier schedule and whose result row is newer.

- `UpdateRegistrationSubjectsAsync_CarriesForwardTheStudentsOwnMarks_NotANewerClassmateResult`: the re-exam row gets the student's own marks (50, 40, 45), not the classmate's (99, 98, 97).
- `UpdateRegistrationSubjectsAsync_CarriesNothing_WhenOnlyAClassmateHasAnEarlierResult`: with no earlier result of their own, the student's new row starts empty.
- `UpdateRegistrationSubjectsAsync_UsesTheStudentKey_WhenTheEarlierFormHasNoVoucher`: an earlier form tied to the student only by `StudentRegistrationId` is still found.

`StudentAdmissionOwnershipTests` (new, 4). The seed has a student with no admission of their own and a classmate in the same college and program with an unlinked, fee-exempt admission and an active enrolment.

- `CreateExamRegistration_DoesNotAttachAClassmatesAdmission`: the new form records the student and has no semester enrolment; the classmate's admission stays unlinked.
- `CreateExamRegistration_UsesTheAdmissionTheStudentsRegistrationPointsAt`: with `StudentAdmissionId` set, the form gets that admission's enrolment and that admission is linked to the login; the classmate's is untouched.
- `FeeExemption_IsNotInheritedFromAClassmatesAdmission`: `IsStudentFeeExemptAsync` is false and `GetCurrentSemesterIdForStudentAsync` is null.
- `FeeExemption_ComesFromTheStudentsOwnAdmission`: the exemption comes from the student's own admission.

No test exercises the carry-forward inside the two `StudentDashboardService` methods.

At this commit the full suite has 365 tests, and all pass except the three `StudentDashboardServiceTests` cases that already failed on `develop` (the H19 commit marks them `Category=KnownFailure`).

## Deploying it

- **Database script first.** `FWU.Exam.Management.Infrastructure/Data/Migrations/20261202122204_AddSettlementKeyStudentLinkAndResultIndexes.sql` must run before this code is deployed. The entity now maps `ExamRegistrations.StudentRegistrationId`, so until the column exists every query that loads an exam form fails. The script also fills the column from vouchers where it can.
- **What users will notice.**
  - A re-exam form whose earlier attempt cannot be tied to the student (no student key, and no voucher with a student) starts without carried marks. Those marks have to be entered.
  - A student whose login has no linked admission, and whose registration has no `StudentAdmissionId`, no longer borrows a classmate's. Their new forms have no semester enrolment, no fee exemption is applied, and no current semester shows, until their admission is linked. How many students this affects in production is not known.
- **After the deploy.** Check forms and admission links created while the bug was live: re-exam results that may hold another student's marks, admissions whose `AppUserId` points at the wrong login, and forms carrying a classmate's semester enrolment. This change includes no script for that check.

## Left open

- The migration fills `StudentRegistrationId` only where a voucher names an existing student, so most legacy rows stay empty. For them the carry-forward relies on the voucher fallback, or finds nothing.
- `CreateExamRegistrationAsync` never loads `schedule.ExamType`, so `IsSupplementary` is always false on forms a student creates. The carry-forward in `CreateExamRegistrationAsync` and `ReapplyExamRegistrationAsync` depends on that flag, so today it does not run for those forms. `UpdateRegistrationSubjectsAsync` also checks the schedule's exam type, so the admin path does run.
- Several lookups still find a student by the account's email instead of the account link, for example `AdmitCardService.GetStudentExamRegistrationIdsAsync` and `StudentDashboardService.LoadStudentExamRegistrationIdsAsync`.
- `UpdateRegistrationSubjectsAsync` takes the student from the matched payment log before the form's own key. `FindConfirmedPaymentLogAsync` falls back to the newest completed log of the same schedule and college when the voucher's student has none; in that case the carried marks could still be a classmate's.
- Forms and admission links created while the bug was live still have to be checked.
