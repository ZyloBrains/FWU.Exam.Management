# Pre-launch audit fixes

This folder explains the fixes made for the pre-launch engineering audit of FWU Exam Management. Each fix is one commit on the branch `fix/pre-launch-audit`, and each commit adds its own document here: what was wrong, what changed, why it was done that way, how it was checked, what deploying it involves, and what is left open.

Item ids are the audit's: C for critical, H for high. Three documents are not audit items: MIG is the database migration that C4, C9, C10 and C11 share, E1 is a small bug found during a live check, and CONV is a fix to Convert to Admission found while checking H22. The audit work still open is listed in [AUDIT-REMAINING-WORK.md](../../AUDIT-REMAINING-WORK.md).

## The fixes, in commit order

| # | Item | Document |
| --- | --- | --- |
| 1 | C1 | [The confirm-email page no longer signs anyone in](C1-confirm-email-sign-in.md) |
| 2 | C2 | [Student registrations bind only to the student's own login](C2-student-account-binding.md) |
| 3 | C3 | [Exam fees can be settled only through eSewa or Khalti](C3-non-gateway-payments.md) |
| 4 | C4 | [A payment is completed once, by whichever path reaches it first](C4-payment-completed-once.md) |
| 5 | C7 | [Private by default, and the test-send pages need a permission](C7-private-by-default.md) |
| 6 | C5 | [College and faculty scope on payments, exam forms, results and admissions](C5-college-scope.md) |
| 7 | H1 | [Marks and enrolments stay in the tenant that owns them](H1-tenant-on-writes.md) |
| 8 | C9 | [Percentages between two grade bands get the right grade](C9-grade-bands.md) |
| 9 | C10 | [Re-exam marks and admissions come only from the student's own records](C10-student-own-marks-and-admission.md) |
| 10 | C11 | [Result lookups by registration can use an index](C11-results-index.md) |
| 11 | MIG | [One migration and production script for the C4, C9, C10 and C11 schema changes](MIG-database-migration.md) |
| 12 | E1 | [Entrance program drop-downs show program names](E1-entrance-program-dropdown.md) |
| 13 | C6, H15 | [Entrance applications open only in the browser that verified the voucher](C6-entrance-application-access.md) |
| 14 | C8 | [Escape student and applicant text before admin pages render it](C8-stored-script-escaping.md) |
| 15 | H19 | [Run the tests on pull requests and before every deploy](H19-ci-tests.md) |
| 16 | H22 | [Transient Azure SQL faults are retried outside application transactions](H22-sql-retries.md) |
| 17 | CONV | [Convert to Admission uses only the applicant's own records, within the admin's scope](CONV-entrance-conversion.md) |
| 18 | H9 | [Students can reach only their own results, re-total requests and address](H9-student-own-results.md) |
| 19 | H5 | [Backup and Restore is SuperAdmin-only and limited to files in the backup folder](H5-backup-restore.md) |
| 20 | H8 | [Sanitize notice HTML so a tenant admin cannot run script as a SuperAdmin](H8-notice-html.md) |
| 21 | H7 | [SMS and email can only be sent to the GumpNow gateway](H7-messaging-gateway.md) |
| 22 | H6 | [Credentials no longer reach the audit log](H6-audit-log-secrets.md) |
| 23 | H3 | [Sessions end or refresh when an account changes](H3-session-revocation.md) |
| 25 | C2 follow-up | [Registration numbers are unique across the system and never reach someone else's account](C2-registration-number-binding.md) |

The commits are in the order the work was done, which is why C7 comes before C5. The main part of H15 (the voucher lookup now filters in SQL) is in the C6 commit. Commit 24 is the index and the remaining-work list. Commit 25 closes a route left open by C2: a registration number posted by hand or imported could bind another student's account. It also makes registration numbers unique across the whole system.

## Product review fixes

These come from the product review of 3 December 2026, not from the audit, and use ids starting with R. They are on the branch `fix/product-review-result-integrity`, not yet committed. The open ones are listed in [AUDIT-REMAINING-WORK.md](../../AUDIT-REMAINING-WORK.md) under "Result integrity".

| # | Item | Document |
| --- | --- | --- |
| 1 | R1 | [Students see marks only for published results](R1-published-results-only.md) |
| 2 | R2 | [Only cleared exam forms get symbol numbers, admit cards, marks and published results](R2-cleared-forms-only.md) |
| 3 | R8 | [The admin approval step on exam forms is removed, and the college's step is called "Approved" everywhere](R8-remove-admin-approval.md) |
| 4 | R9 | [Published results carry the registration number the student is found by](R9-registration-number-on-results.md) |
| 5 | R10 | [Publishing no longer replaces results it did not publish](R10-publish-keeps-imported-results.md) |

## Interface fixes

These come from interface problems reported from 3 December 2026, and use ids starting with U. U1 is on the branch `fix/ui-toasts-top-right`, U3 on `fix/edit-registered-subjects-list`.

| # | Item | Document |
| --- | --- | --- |
| 1 | U1 | [Every message appears as a toast in the top-right corner](U1-toasts-top-right.md) |
| 2 | U3 | [Edit Registered Subjects lists every subject the student can take](U3-edit-registered-subjects-list.md) |

## Result import fixes

These come from the first upload of the old Agriculture results through the Result Import page on 4 December 2026, and use ids starting with I. I1 is on the branch `feat/result-import-students`, after the commits that add the Result Import page and link imported results to students. I2, I3 and I4 were asked for on 6 December 2026 and are on the same branch. I5, the production scripts for these pages, was asked for on 7 December 2026.

| # | Item | Document |
| --- | --- | --- |
| 1 | I1 | [A result that is already stored counts as already imported, not as an error](I1-already-imported-results.md) |
| 2 | I2 | [Only the exam offices can import results, each for its own faculties](I2-result-import-for-exam-offices-only.md) |
| 3 | I3 | [A student linked by an earlier upload is still found by the roll for another exam](I3-roll-fallback-for-linked-students.md) |
| 4 | I4 | [Export an exam's marks in the import layout, as Excel or a PDF ledger](I4-exam-marks-export.md) |
| 5 | I5 | [Production scripts for the result pages: the tables' script rolls back on failure, and the exam offices get import, export and publishing](I5-production-scripts-for-results.md) |

## Result publishing

These change the step that publishes results, and use ids starting with P. P1 was asked for on 4 December 2026 and is on the branch `feat/result-import-students`.

| # | Item | Document |
| --- | --- | --- |
| 1 | P1 | [Marksheets to check and print before results are published](P1-marksheets-before-publishing.md) |

## Exam schedule and exam form review

These come from the review of exam schedules and exam form approval on 8 December 2026, and use ids starting with S. S1 is on the branch `fix/exam-slot-save-crash`.

| # | Item | Document |
| --- | --- | --- |
| 1 | S1 | [Subject exam dates can be saved on an exam schedule](S1-exam-slot-save.md) |

## Deploying the branch

**Before the deploy**

- Run the checks in the MIG document: no grading scheme may have two bands with the same minimum.
- Check that every grading scheme has a band starting at 0% (query in the C9 document).
- Check that every active SMS and GumpNow email setting points at `https://message.gumpnow.com` (query in the H7 document). Otherwise every message fails after the deploy.
- Check the production role permissions that now decide access: `students.create`, `students.edit` and `students.delete` (C2), and `retotaling.reject`, which now controls deleting re-total requests (H9).
- Check the payment type names that students see (C3), and that at least one student category is active (CONV).
- Run `FWU.Exam.Management.Infrastructure/Data/Migrations/20261202122204_AddSettlementKeyStudentLinkAndResultIndexes.sql`, in a quiet window. The new code fails without it.
- Then run `FWU.Exam.Management.Infrastructure/Data/Migrations/20261203022724_MakeRegistrationNumberUniqueAcrossTenants.sql` (C2 follow-up). It stops with error 51001 if a registration number is used by two registrations; the C2 follow-up document has the query that lists them.

**With the deploy**

- Run `Migrations/Prod_AddPaymentReconciliationConfirmPermission.sql` (C5). Until it runs, only SuperAdmin can use Confirm Paid and Mark Failed.
- New NuGet package in the web project: `HtmlSanitizer` 11.0.74 (H8).
- New settings, all optional: `Security:SessionRecheckMinutes` (default 2, H3), `Database:RetryOnTransientFaults` (default true, H22), `Database:CommandTimeoutSeconds` (default 120, H22).

**After the deploy**

- Run `Migrations/Prod_RedactSecretsInAuditLog.sql` in a quiet window (H6), then rotate the SMS and email gateway keys and the SMTP password.
- Optionally run `Migrations/Prod_RevokeBackupRestoreFromFacultyAdmin.sql` (H5).
- Regrade and republish results graded while C9 was live, and check re-exam forms and admission links created while C10 was live. There is no tool for either yet.
- On GitHub, make the `test` job of the new CI workflow a required check on `develop` and `master` once it has run (H19).

Each document's "Deploying it" section has the details, including what users will notice.

## How the branch was checked

- Every commit was built and tested on its own, with all the commits before it. Each one compiles, and at each one every test passes except three `StudentDashboardServiceTests` that already failed on `develop`. The H19 commit marks those three `KnownFailure`, and the team has to decide what they should assert. The suite grows from 323 tests at the first commit to 566 at the last.
- Live checks ran the app against throwaway local databases built from the migrations, never against a real or shared database. Each document says which checks were run.
- No automated test sends requests through the app (audit H24), so controllers, views and permission attributes are mostly untested. Each document's "How it was checked" says what its tests do not cover.
