# H10 · New rows cannot repeat a key that should be unique; the old ones are reported, not touched

Nothing stopped a second active exam form for the same student and exam, a second active result for the same form and subject, a second active admit card for a form, or a second enrolment for the same admission and semester. A copy of production from 23 December 2026 held 916 students with two or more active forms for one exam (1,767 extra forms), 59 forms with two active admit cards, and no duplicate active results or enrolments.

This is the first item of Phase 1 of the 12-week plan, under its hard rule: no row that is already in the database is changed or deleted.

## What changed

**The create paths look first and say "already exists".**

- `ExamRegistrationService.CreateExamRegistrationAsync` (the exam office's create page) refuses a form when the student already has an active form for that exam. It now returns `(Success, Error)` and the page shows the reason, which also replaced the fixed "college you manage" message.
- `StudentDashboardService.CreateExamRegistrationAsync` runs when a payment is confirmed. It now returns without creating anything, with a warning in the log, when the student already has an active form for that exam. A payment confirmed twice, or a form the office created by hand, no longer gives the student a second form. The subject list it saves is also de-duplicated.
- `ExamSubjectResultService.CreateExamSubjectResultAsync` (the results CRUD page) refuses a second active row for the same form and subject, and returns `(Success, Error)`.
- `AdmitCardService.GenerateAdmitCardAsync` and `CreateAdmitCardAsync` throw "An active admit card already exists for this exam form" instead of adding one. Bulk generation already skipped forms that had a card.
- Enrolments already checked for an existing row on all three paths; nothing to add there.

Every one of these also catches the database's duplicate-key error (SQL Server 2601 and 2627, recognised by `UniqueViolation.IsUniqueViolation`) and gives the same "already exists" answer, so two requests at the same moment cannot both get through.

**Four unique indexes, for new rows only.** Migration `20261223134940_AddUniqueIndexesForNewRows`, with its re-runnable script beside it:

| Index | Table | Key | Filter |
| --- | --- | --- | --- |
| `UX_ExamRegistrations_Student_Schedule_NewRows` | ExamRegistrations | StudentRegistrationId, ExamScheduleId | active, student set, Id above threshold |
| `UX_ExamSubjectResults_Form_Offering_NewRows` | ExamSubjectResults | ExamRegistrationId, SubjectOfferingId | active, Id above threshold |
| `UX_HallTickets_ExamRegistration_NewRows` | HallTickets (admit cards) | ExamRegistrationId | active, Id above threshold |
| `UX_SemesterEnrollments_Admission_Instance_NewRows` | SemesterEnrollments | StudentAdmissionId, SemesterInstanceId | Id above threshold |

The threshold is read when the script runs: the table's highest Id if the table holds duplicates under that key, otherwise 0. So the old duplicates neither block the index nor need removing, and a clean table gets the index on every row. The indexes are created by dynamic SQL and are not in the EF model; later migrations leave them alone. A check after each `CREATE INDEX` stops the script if the index is not there.

**A read-only report for the exam office.** Reports > Duplicate Records (`/Reports/Reports/Duplicates`, permission `reports.duplicates`, SuperAdmin and FacultyAdmin) lists the rows that exist more than once under each key, grouped and shaded by key, with a link to each row's own page and an Excel download with one sheet per kind. A college admin who has the permission sees only their own college. The page says in so many words that it changes nothing: deactivating the wrong row of a pair is done on that row's page, where the audit log records it.

## Why this way

- **Existing rows stay as they are.** The indexes skip them by Id; the report only reads them. Which of two forms is the real one is a decision for the exam office, not for a script.
- **What the index does and does not stop.** Where a table already holds duplicates, the index only contains rows added after the release, so it stops two *new* rows from repeating each other: the case two simultaneous requests produce, which code alone cannot catch. A new row that repeats an *old* row is stopped by the code check, which looks at every active row. On a copy of production: a new admit card for a form that already had one was accepted by the index and refused by the code; a new enrolment repeating an old one was refused by the index itself, because that table had no duplicates and got the index on all rows. Once the exam office has deactivated the extra old rows, the two partial indexes can be dropped and recreated, and will then cover every row; that is a one-line change to the threshold.
- **Active rows only.** The app treats `IsActive = 0` as deleted, and "Edit Registered Subjects" retires a result row and adds a fresh one. Keying on active rows keeps that working and matches what the report counts.
- **Dynamic SQL in the migration.** The threshold cannot be a constant in the model: the development database (a production copy) and production have different highest Ids. Keeping the indexes out of the model also means `has-pending-model-changes` stays clean.
- **`(Success, Error)` instead of `bool`.** The create page had one fixed message for every failure. With two reasons it has to say which.

## How it was checked

- `DuplicateRecordsTests`, 10 tests: the office's create refuses a second active form and allows one after the first is inactive or for another exam; the student path creates no second form or voucher; the results create refuses a second active row and allows another subject; admit card generation and create refuse a second active card and allow one after the first is inactive; the report lists each kind, counts active rows only, orders rows by key, fills in the schedule name, admit card flag and result count, shows a college admin only their own college, and is empty on a clean database; `IsUniqueViolation` recognises the database's duplicate-key error and nothing else.
- `CollegeScopeIsolationTests` updated for the new return type. The full suite: 783 pass; the 3 `KnownFailure` tests were not run.
- **Scripts on a copy of production** (restored from a copy-only backup of the local copy, then dropped): the index script ran twice; the first run created the four indexes with thresholds 875,729 (forms), 0 (results), 771 (admit cards) and 0 (enrolments), the second run did nothing. The permission script ran twice; the second run added nothing. Row counts and `CHECKSUM_AGG` of the four data tables were identical before and after; only `Permissions` (+1) and `RolePermissions` (+2) changed. Inside rolled-back transactions: a new duplicate enrolment was refused with error 2601; a new admit card and a new form repeating an *old* row were accepted by the index (see above), which is why the code checks exist.
- **In the browser** (signed in as the seeded SuperAdmin on the local copy): Reports shows the new card; Duplicate Records lists 916 students with 2,683 forms and 59 forms with 118 admit cards, 0 results and 0 enrolments, which match direct SQL counts; the page is 3 MB and took 4.2 seconds; the Excel download has four sheets with the same rows. No errors in the log.
- Not seen in the browser: the "already exists" messages on the create pages, which the tests cover at the service.

## Deploying it

1. Back up the database.
2. Run `FWU.Exam.Management.Infrastructure/Data/Migrations/20261223134940_AddUniqueIndexesForNewRows.sql` with `sqlcmd -I` (filtered indexes need `QUOTED_IDENTIFIER ON`; the script also sets it). It scans ExamSubjectResults (about 670,000 rows) once, so run it in a quiet window. It prints the threshold of each index. Safe to re-run.
3. Run `Migrations/Prod_AddDuplicateRecordsReportPermission.sql`. Until it runs, only SuperAdmin can open the report (the seeders do not run in production).
4. Deploy the code. Deploying the code before the scripts is also safe: the code checks work without the indexes.

What users will notice: the exam office's create page and the results CRUD page can now say "already exists"; Reports has a Duplicate Records card. Students see nothing new.

## Left open

- The 916 students and 59 forms in the report need a person to choose the right row of each pair. When that is done, recreate the two partial indexes with threshold 0 so they cover every row.
- Admin-created forms carry no student link (the create page does not post `StudentRegistrationId`), so neither the check nor the index can tell two such forms apart. Linking forms to students is the C10 back-fill item.
- The bulk enrolment path reports a race as a failed request rather than "already exists". It checks first, so this needs two requests for the same students at the same moment.
