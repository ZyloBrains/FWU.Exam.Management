# Audit: remaining work

This file goes with `FWU Exam Management — Pre-Launch Engineering Audit.md`. The item numbers (C1, H11, M7 and so on) are the audit's. Each entry here says what is wrong and what to change in one or two lines; the audit section has the full reasoning and sample code. The per-fix write-ups that were in `docs/audit-fixes/` were removed from the repo on 27 December 2026; they stay in git history before that date. Interface findings (`UX-` ids) are in `docs/UX-UI-AUDIT.md`.

Last updated: 23 December 2026, `develop` at `2f3e94ee` (after pull request #317, "perf/week1-speed-and-safety"). Every tick below was checked against the code on `develop` or against a read-only check of production on the date given; an item is left open when it could not be verified.

Sizes are the audit's: **S** is under two hours, **M** is up to a day, **L** is several days.

## Where things stand

| Level | Fixed | Still open |
| --- | --- | --- |
| Critical (11) | C1 to C11 | One part of C11 ("Download All" still builds every admit card in memory) |
| High (24) | H1, H3, H5, H6, H7, H8, H9, H14, H19, H22, most of H4, H13 and H15, the id comparison in H11, the page size clamp in H17 | H2, H10, H12, H16, H18, H20, H21, H23, H24, and the rest of H4, H11, H13, H15, H17 |
| Medium (30) | M1, M18, M19, M25, most of M2, the deadline half of M12 | The other 24, and the rest of M2 and M12 |
| Low (8) | Most of L1 | L2 to L8, and `UseHttpsRedirection` from L1 |

All audit work is merged into `develop` and deployed. The branch `fix/pre-launch-audit` went in as pull request #291 on 3 December 2026, the result-integrity branch as #297, and the December follow-ups as #299 to #317. Production has had every December schema change and permission since 10 December 2026 (see Step 1).

The test suite stood at 773 passing tests at #317, not counting the 3 `KnownFailure` tests (see 1.4).

### Shipped since the 3 December version of this file

- **3 Dec, #291:** the audit fixes C1 to C11, H1, H3, H5 to H9, H15, H19, H22, and the C2 follow-up.
- **3 Dec, #297:** result integrity R1, R2, R8, R9, R10.
- **4 to 7 Dec, #299 to #306:** toasts (U1), Edit Registered Subjects (U3), the Result Import page with I1 to I5 and P1, marks export as Excel and PDF ledger (I4), college code and gender in result files.
- **11 Dec, #308:** first UX fixes: marks entry Save Draft and leave-page guard (UX-MRK-01), payment action dialog (UX-PAY-01), Bulk Enroll selection (UX-REG-01), entrance application form repair (UX-ENT-01, UX-ENT-02), payment history and reconciliation detail pages.
- **18 Dec, #309 to #316:** the end-to-end functionality audit. Payment guards and deadline check, re-exam marks saved to the right subject row, result lookups scoped, enrolment edit and delete, full exports, registration edits, promotion lookup (H11 comparison), slot saving, grading scheme edit, symbol number checks (R7), user, role and tenant delete guards, `page=0` crashes.
- **23 Dec, #317:** faculty middleware removed and layout queries cut (H13 part), async permission load and grade points out of the static cache (H14), dashboard counts cached (M19), logo and static caching (M18), `SkipVerification` Development-only (M25), Nepal clock for form deadlines (M12 part), login rate limit counts POSTs only (H4 part), "Pay Now" hidden while a payment is under verification (UX-STU-01), static System Status card removed (UX-DSH-02), placeholder reports hidden (UX-RPT-01), M1.

---

## Step 1 · Ship and operate what is already fixed

### 1.1 Review and merge

- [x] Branch `fix/pre-launch-audit`, one commit per item, pushed and merged as #291.
- [x] Tests run in CI on every pull request and before each deploy (`.github/workflows/ci.yml`, H19).

### 1.2 Database scripts for production

Production has no automatic migration step (H18), so each script is applied by hand. A read-only check on 10 December 2026 found all of these in place:

- [x] `20261201173304` lockout columns on `Users`.
- [x] `20261202122204_AddSettlementKeyStudentLinkAndResultIndexes.sql` (applied 3 December; 6,783 of 394,790 exam forms linked to their student).
- [x] `20261203022724_MakeRegistrationNumberUniqueAcrossTenants.sql` (C2 follow-up, applied 3 December).
- [x] `20261204052119` result import tables, and `ExamSchedules.MinElectiveSubjects`.
- [x] `Migrations/Prod_AddPaymentReconciliationConfirmPermission.sql`: `paymentreconciliation.confirm` granted to SuperAdmin and FacultyAdmin.
- [x] `Migrations/Prod_GrantResultImportAndPublishPermissions.sql`: `results.import` and `results.export` granted to SuperAdmin and FacultyAdmin; `resultrecords.manage` is FacultyAdmin-only in production (CollegeAdmin does not hold it, unlike the dev seeders).
- [x] `Migrations/Prod_RedactSecretsInAuditLog.sql`: on 10 December `AuditLogs` had 0 rows with an unmasked secret and 5,595 masked rows, so there is nothing left for it to do.
- [ ] `Migrations/Perf_AddMissingLookupIndexes.sql` (from #317, 23 December): five non-unique indexes on student email, user name, user email, admit card by exam form, and results by schedule and college. **Not run.** Changes no rows, safe to run twice; run it by hand in a quiet window after the backup is verified. Production is on Azure SQL Basic tier with 394,845 exam forms, 669,172 subject results and 151,100 result records, so this is the cheapest speed gain available.
- [ ] `Migrations/Prod_AddPaymentHistoryPermission.sql` (`paymenthistory.view`): not confirmed on production. Check before assuming the Payment History page is reachable there.
- [ ] `Migrations/Prod_RevokeBackupRestoreFromFacultyAdmin.sql` (optional): not confirmed. It only hides a menu tile; the application already refuses everyone except SuperAdmin.

### 1.3 After the deploy

- [ ] **Rotate** the SMS and email gateway keys and the SMTP password. They were readable in the audit log before H6. Not confirmed as done.
- [ ] **Resolve the 31 payments waiting for verification** (count from 23 December). Since #317 those students see "Payment under verification. Do not pay again" instead of "Pay Now", so staff must clear them.
- [x] **Regrade results graded while C9 was live:** nothing to do. The R9 and R10 checks found the application had never published a result in production; all 151,100 result records were imported from outside it.
- [ ] **Check re-exam forms and admission links** created while C10 was live. Some forms may carry another student's marks or admission. Not done.
- [ ] **GitHub:** make the `test` job of `ci.yml` a required check on `develop` and `master`. On 23 December the branch-protection API returned nothing for `develop`, so no protection is configured.
- [x] **Packages:** `HtmlSanitizer` 11.0.74 is in the web project and deployed.
- Settings, all optional, with their defaults: `Security:SessionRecheckMinutes` (2), `Database:CommandTimeoutSeconds` (120), `Database:RetryOnTransientFaults` (true).

### 1.4 Decisions for the team

Each of these changes what the code should do. None can be settled by reading the code.

- [ ] **The three failing tests (H19).** Commit `0a321431` changed which re-exam schedules a student sees, and three tests in `StudentDashboardServiceTests` (lines 202, 246 and 413) still carry `[Trait("Category", "KnownFailure")]`. Either the tests are right or the new rule is. Fix whichever is wrong, then remove the mark. CI skips them until then.
- [ ] **First passwords for students (H2).** Still the date of birth. The branch `fix/student-first-password` was created on 18 December but has no commits. Choose how a new student gets a password: a random one-time password by SMS or email, or a set-password link.
- [ ] **Backup and Restore (H5).** SuperAdmin-only and path-safe, and `MULTI_USER` is now restored after a failed `RESTORE`. But restore cannot work on Azure SQL, and it likely never worked, because it restores over the database it is connected to. The audit advises removing the feature.
- [ ] **Re-total requests (H9).** Deleting one needs `retotaling.reject`, so college admins can no longer delete them, and a student cannot open a re-total against an unpublished result. Confirm both are wanted.
- [ ] **Message provider (H7).** The app sends SMS and email only to `message.gumpnow.com`. Changing provider needs a code change in `MessagingGatewayRules`. Confirm that is acceptable.
- [ ] **Converted entrance applicants.** A converted applicant gets the first active student category. Say which category it should be.
- [ ] **Fee exemption.** Anyone who can edit an admission can set `HasFeeExemption`. Say who should be allowed to.
- [ ] **PDF licence (M28).** QuestPDF runs under the Community licence. Confirm that FWU, not ZyloBrains, is the licensee, or buy a licence.
- [x] **Who may publish results (R5).** Settled by the production grants: `resultrecords.manage` goes to FacultyAdmin only, so only the exam offices (and SuperAdmin) can publish or open Marksheets. Do not grant it to CollegeAdmin to show colleges the Marksheets; the same permission unlocks Publish.

### 1.5 Unmerged branches

Work that exists but is on no open pull request (none were open on 23 December). Each needs a decision to finish, merge or drop.

- [ ] `tranferStudent` (on origin, 15 commits, last 16 December): student transfer between programs, tenant-aware, with controller tests. Several merges from `develop` already; re-merge before review.
- [ ] `feat/tenant-admin-setup` (on origin, 6 commits, 4 December): create an exam office with its faculty in one step (T2), let an office's own admin set up payments, curriculum and student categories (T1), keep uploads out of `dotnet watch` (U2). Also carries a copy of the U1 toast commit that is already merged.
- [ ] `feat/student-forms-redesign` (on origin, 3 commits, 5 December): redesigned Student Exam Forms page with a "Forms waiting for approval" list, with tests. `feat/edit-subjects-after-admit-card` points at the same commits.
- [ ] `origin/feat/unlock-students` (4 commits, 1 December): Locked Accounts page with unlock action and a `RoleGate` on menu items.
- [ ] `docs/project-documentation-dec-2026` (local only, 15 December): `docs/PROJECT-DOCUMENTATION.md`, the markdown export of the project documentation. Not pushed.
- [ ] `feature/marks-ledger` (local, 2 commits): unit tests for a marks ledger. Probably superseded by I4; check before dropping.

### 1.6 Loose ends in the fixed items

Small gaps that were left on purpose or found on the way. Each is a short task.

**C2 follow-up**
- [x] Registration numbers are unique across the system; a new registration never takes over an existing account; forms no longer bind the number.
- [x] `PermanentAddressId` on the registration Edit form is now taken from the stored registration, not the posted value (`StudentRegistrationService`, 18 December).
- [ ] The legacy email link trusts the email on file. An administrator who sets a registration's email to another student's old login email, then generates a number, can rename that student's account. Also require the account's current email to match.
- [ ] Deleting a registration leaves its login account active. It can no longer be claimed by a new registration, but nothing disables it.

**Payments (C3, C4)**
- [ ] Old payment rows have no `GatewaySettlementKey`, so the "credited twice" guard covers new payments only. Decide whether to fill the key for old rows.

**Grades and results (C9, C10, C11)**
- [ ] C9: the fallback used when a result has no grading scheme is unchanged. Decide what should happen in that case.
- [ ] C10: the migration filled `ExamRegistrations.StudentRegistrationId` only where a voucher names the student (6,783 of 394,790 forms in production). A re-exam set up from an unlinked form starts without carried-forward marks. Look for a wider back-fill through the form's semester enrolment and admission, checked against the data, before the next re-exam period.
- [x] C10: `StudentDashboardService` now loads `schedule.ExamType`, so `IsSupplementary` is set on forms a student creates.
- [ ] C10: several lookups still find a student by the account's email instead of the account link (`AdmitCardService.GetStudentExamRegistrationIdsAsync`, `StudentDashboardService.LoadStudentExamRegistrationIdsAsync`, and places in `StudentDashboardController` and `StudentDashboardService`). Most are guarded against an empty email.
- [ ] C11: the index is in place. "Download All" admit cards (`AdmitCardsController.DownloadAll`) still builds everything in memory; make it work in batches (**M**).

**Isolation (C5, H1)**
- [ ] H1: the tenant interceptor does not refuse a new row that arrives with another tenant's id. Some scaffolded edit screens still save the whole posted entity (M3); the 18 December audit fixed the enrolment, grading scheme and registration ones.

**Entrance (C6, H15, conversion)**
- [ ] The cookie that proves a visitor verified a voucher lasts 2 hours and depends on the Data Protection key ring, which is not configured yet (H21).
- [ ] H15: the voucher lookup filters in SQL. For a true index seek, add a stored computed column with the last six characters and index it (**S**). Not done.
- [ ] Convert to Admission has no guard against a double click, and `GenerateCollegeRollNumberAsync` is "count plus one", so two conversions at once can get the same roll number.
- [ ] `ConvertToAdmission` and `MarkUnderReview` still check `[Authorize(Roles = Role.BackOfficeRoles)]` only, not a permission.
- [ ] Conversion stops with a message when the applicant's email already belongs to another student. Staff then have to fix the email by hand.

**Sessions (H3)**
- [ ] `RecordChangeAsync` is called from the Users and Tenants pages and the password pages. Deleting a role, and deactivating a student from the registration pages, still reach signed-in users at the next two-minute check, not on their next request.
- [ ] With more than one server, a change made on one server reaches the others at the two-minute check.

**Email, SMS, notices, audit log (H6, H7, H8)**
- [ ] H7: the "send test" pages still use `smtp.edit`, `sms.edit` and `gumpnowemail.edit`, which FacultyAdmin holds by default.
- [ ] H6: gateway keys and SMTP passwords are still stored unencrypted in their own tables, and `SmsLogs` and `GumpNowEmailLogs` still keep message text.
- [ ] H8: `NoticeHtml.CreateSanitizer` removes form tags and adds `mailto` and `tel`, but keeps the defaults for `style` attributes and images from other sites.

**Database retries (H22)**
- [ ] Five flows that open their own transaction are not retried: one in `ExamScheduleService`, one in `StudentDashboardService`, two in `StudentRegistrationService` and one in `SubjectOfferingService`. Each needs to be made safe to replay first.
- [ ] The command timeout is still 120 seconds (`EntryPoint.cs`). The audit asks for 30 seconds, with a longer one for exports and jobs.

**Found while documenting the fixes** (details in each document's "Left open")
- [ ] C2: `SendRegistrationNotificationsAsync` reads the registration without scope, and Create and Edit accept any posted `CollegeId`.
- [ ] C3: offline payment (bank voucher, cash, ConnectIPS) is no longer possible for exam fees; decide whether it is needed. The page script matches gateway names exactly while the server filter matches part of the name.
- [ ] C4: the entrance-exam eSewa flow (`EntranceExamApplicationService.CompleteEsewaPaymentAsync`) completes payments with its own check-then-save, not `CompletePaymentOnceAsync`. A payment held as a duplicate is checked again, and logged again, on every reconciliation run.
- [ ] C8: the new email rule refuses apostrophes (`o'brien@example.com`). `EditProfile.cshtml` still uses the old pattern.
- [ ] C9: a grading scheme with no bands still falls back to the built-in scale, and a percentage above 100 gets the top band.
- [x] H5: `BackupRestoreService` now sets the database back to `MULTI_USER` after a failed `RESTORE`.
- [ ] H9: the re-total list still shows Delete to users without `retotaling.reject`. (The Marksheet page now hides the Retotal link for unpublished results.)
- [ ] H3: after a role is deleted, its members' cached permissions can last 10 minutes.
- [x] H1: the semester enrolment edit form was fixed in the 18 December audit (#311).

**Production schema (H18)**
- [ ] Production is missing most indexes the migrations create on `GradeDefinitions` and `StudentRegistrations`; other tables are probably similar. `Perf_AddMissingLookupIndexes.sql` (1.2) adds the five that matter most for speed. The full comparison with a database built from the migrations is still H18.

**Noticed on the way, not in the audit**
- [ ] `AppUser.ValidFrom` and `ValidTo` are stored and shown, but sign-in never checks them.
- [x] `RoleController` refuses to delete a built-in role and writes an audit entry for each delete (18 December, #313).
- [x] `UserController` now reports a failed `DeleteAsync` instead of "deleted successfully" (18 December, #313).
- [ ] A signed-in request without the `/tenant/{code}` prefix is sent to the login page.
- [ ] An exam schedule can never be deleted from the application once a student has registered (found 23 December 2026). `ExamScheduleService.DeleteExamScheduleAsync` refuses while any `ExamRegistrations` row exists and says "Delete the registrations first", but `ExamRegistrationService.DeleteExamRegistrationAsync` only sets `IsActive = false` and never removes the row, and the form's subject rows in `ExamSubjectResults` block the delete too. Test schedules therefore pile up as Inactive. Decide: either let the schedule delete remove inactive forms that have no marks and no completed payment, or change the message to say the schedule can only be deactivated.

---

## Result integrity (product review, 3 December 2026)

These are not audit items. The product review of 3 December 2026 found them in the path from marks entry to a published result. R1, R2, R8, R9 and R10 are merged (#297); their write-ups were removed from the repo on 27 December 2026 and stay in git history.

- [x] **R1** · Marks show only for published results. Left open: re-exam forms still work out failed subjects from unpublished marks.
- [x] **R2** · One rule, `RegistrationStatusRules`, decides which forms get symbol numbers, admit cards, marks and published results. Left open: confirm what "Withheld" means, and decide whether marks may be saved for pending re-exam forms (the grids list them but the save skips them).
- [ ] **R3** (S) · The marks grid moved to the next student after two characters. #308 reworked the grid's keyboard handling (Save Draft, Enter to move, leave-page guard); confirm in the browser that typing a third character no longer jumps rows.
- [ ] **R4** (M) · "Submit" sets `IsSubmitted` but nothing refuses a later edit, and marks and grade letters can be edited or deleted after the result is published. No guard exists in the services. Refuse changes to submitted marks and to published results, with a deliberate reopen step. This goes with M13 and is also the only way to replace imported results (R10).
- [x] **R5** · Settled in production: see 1.4.
- [ ] **R6** (M, needs the exam office) · Pass rules to confirm and then correct: an absent student scores 0 and publishes as Fail; separate theory and practical pass marks apply only to re-exams; the grade denominator leaves out practical-internal marks while the total includes them; publish regrades with the schedule's grading scheme, not the one stored on the result.
- [x] **R7** · `SymbolNumberService` reads the highest sequence and checks collisions with `IgnoreQueryFilters()`, so a faculty office no longer collides with another office's numbers (18 December, #314).
- [x] **R8** · Admin approval step removed; the college's step is "Approved" everywhere.
- [x] **R9** · Published results carry the registration number the student is found by. Left open: date of birth and sex still come only from the admission.
- [x] **R10** · Publishing refuses while the schedule has results the app did not publish. Left open: no way to replace such results (R4's reopen step could provide one).

---

## Step 2 · Small fixes, one sitting each

All are **S** unless marked. They are independent, so take them in any order; this order is by risk.

- [ ] **H11** (S to M) · The promotion job now compares semester-instance ids with semester-instance ids (`SemesterEnrollmentService`, 18 December). Still open: `SemesterPromotionBackgroundService` runs the job as soon as the app starts and then once a day, with no database lock, so two servers run it twice. Add a test that a promotion really happens, skip the start-up run, and take an application lock.
- [x] **H4** (first half) · Rate limits count submitted forms only, on login, account recovery and password reset (#317).
- [ ] **H4** (second half) · One password tried across many accounts is still never slowed. Add one IP-wide limit on login POSTs.
- [ ] **M7** · Two-factor sign-in can be switched on but login never asks for the code: nothing in the web project calls `PasswordSignInAsync`. Send users with 2FA through it and the `LoginWith2fa` page.
- [x] **M1** · The last-resort payment record loads the active payment types and matches in memory (`CreatePaymentRequestLogWithSubjectsAsync`).
- [x] **M25** · `ESewaConfig:SkipVerification` works in Development only (#317).
- [ ] **M8** · "No account found with this email address." is still shown on Forgot Password, Resend Email Confirmation and Reset Password, and reset links are built from the request's host. Show one neutral message, and build links from a configured site address.
- [ ] **M6** · `EscapeCsv` in `Domain/Extensions/StringExtensions.cs` still passes a leading `=`, `+`, `-` or `@` through, so a name becomes a live formula in Excel. Prefix those with an apostrophe, and fix the one export that does not escape quotes.
- [ ] **M2** · Nearly every POST action now carries `[ValidateAntiForgeryToken]`, but there is no global filter, and `SubjectOfferingsController.Archive(id)` still changes data on a GET. Add `AutoValidateAntiforgeryToken` globally and make `Archive` a POST.
- [ ] **M4** · Excel imports in `SubjectCatalogsController` and `StudentRegistrationsController` have no size or row limit. Result import has both (`ResultImportsController`); copy its `RequestSizeLimit` and row cap.
- [ ] **L1** (the rest) · Add `UseHttpsRedirection`. The `tenant_code` cookie is already `Secure` when the request is HTTPS, and the two tenant-listing pages require sign-in.
- [ ] **M10** · There are no health endpoints. Add `/healthz/live` and `/healthz/ready` and let them through the tenant middleware. H20 needs this.
- [ ] **M16** · Three SaveChanges interceptors (`Infrastructure/Interceptor/`) each rescan the change tracker and write one log line per entity. Scan once and drop the per-entity log.
- [x] **M19** · Dashboard counts are cached for 2 minutes per user and tenant and skipped for students (#317).
- [ ] **M20** · `BulkUserCreationService` still compares `UserName.ToLower()`, which scans the whole Users table for each student. Compare `NormalizedUserName` instead.
- [x] **M18** · Login logo resized to 512 px; `/images` and `/lib` cached for one day (#317).

---

## Step 3 · Needs a decision first

- [ ] **H2** (M) · Student passwords are the date of birth, written past the password rules, and any edit of the registration resets the password back to it. After the decision in 1.4: issue a random one-time password through the normal validators, delete the reset-to-birth-date block in `StudentRegistrationService`, and enforce "must change password" on every request, not just once after login.
- [ ] **H12** (S to M) · One delete can remove payment logs (with their exam schedule), bank vouchers (with a bank, bill title, college or academic year), or detach about a million results from their grading scheme. Change those foreign keys to `Restrict`, and decide which reference data becomes a soft delete. Note: `ExamScheduleService.DeleteExamScheduleAsync` also hard-deletes payment logs and admit cards in code.

---

## Step 4 · Data integrity

These need migrations. Until H18 is done, each one also needs its own hand-run script.

- [ ] **H10** (M) · Nothing in the database stops a second registration for the same student and schedule, a second result for the same subject, a second admit card, or a second enrolment. Remove existing duplicates first, then add the four unique indexes from the audit, and treat error 2601 as "already exists" in the create paths. The student link from C10 is in place, so the first index is now possible.
- [ ] **M3** (M) · Edit screens copy every posted property onto the entity. The 18 December audit fixed enrolments, grading schemes and registrations; the rest still wipe fields the form did not post and let a user set hidden ones such as `GradeLetter`. Copy named fields only, starting with `ExamSubjectResultService`.
- [ ] **M13** (M) · Marks are floats with no range checks; the dev database holds marks above full marks. Add validation and CHECK constraints. Changing the column type is a separate, larger job.
- [ ] **M14** (M to L) · Statuses are free text, and `ResultRecords` stores marks in `nvarchar(5)`, so a total of 1000.5 fails a whole college's publish. Widen the columns first; move statuses to enums later.
- [ ] **M12** (M) · `NepalClock` (#317) now decides exam-form and entrance deadlines and the late fee. Still open: stored dates and "generated on" lines still use the server's clock, and `DateTime.Now` remains in five service files. Finish with a `TimeProvider` and tests. The branch `feature/exam-schedule-expiry-nepal-time` is superseded.
- [ ] **L6** (S to M) · Money as float, a decimal without precision, dates as text.

---

## Step 5 · Performance

Production is on Azure SQL Basic tier, so these matter at peak. Run the index script in 1.2 first.

- [x] **H14** · Permission load is one async query cached for 10 minutes; grade points are read from the loaded grading scheme (#317).
- [ ] **H13** (M) · Done in #317: the faculty middleware is gone, the layout skips the student search for admin roles, reads only name columns, and reuses the cached roles. Still open: measure the per-page query count again; student pages were 40 to 60 queries.
- [ ] **M17** (M) · Provinces, districts, local levels and gateway settings are still re-read on every request. Cache them. (`IMemoryCache` is used only in `FacultyResolver`, `ExamResultImportService`, `DashboardController` and `UserController`.)
- [ ] **M21** (M) · Lists of 5,000 ids are sent back to SQL Server as parameters. Join on the schedule instead.
- [ ] **H17** (M) · Done in #319: `PagingArgumentsFilter` clamps every page size to 100, and the six lists that offer "All" (admit cards, exam schedules, student registrations, provinces, districts, local levels) declare `[MaxPageSize(ShowAll)]` and keep 9,999. Still open: exports and those "All" lists load whole tables (Exam Schedules "All" renders 28 MB of HTML for 4,346 rows). Split the student export's collection includes, skip `AdjustToContents` above about 2,000 rows, stream large CSVs, and page or export the "All" lists instead of rendering them.
- [ ] **H16** (M to L) · Imports and "Check All Pending" run inside a web request, and bulk account creation runs in `Task.Run` (`BulkUserCreationService`). Move them to a real job queue. Right away: cap the import's error list in TempData at 10 entries.
- [ ] **M9** (M) · Email and SMS are sent inline, so the payment success page waits for SMTP. Queue notifications and shorten the timeouts.

---

## Step 6 · Delivery and operations

In this order; each one makes the next safer.

- [ ] **H18** (M to L) · Schema changes reach production by hand, and migrations live in two folders (`Infrastructure/Data/Migrations` and `Migrations/`). Compare a database built from migrations with production, write one reconciling migration, move everything into one folder, then generate and apply the script in CI before each deploy.
- [ ] **M26** (M) · New permissions never reach production on their own; December added three more hand-run scripts. Seed permissions idempotently at start-up or in the migration step.
- [ ] **H23** (S for logging, M for alerts) · Logs go to a local file as plain text and most `catch` blocks log nothing. Send structured logs to Application Insights, add request logging, log in the `catch` blocks on payment paths, and add alerts.
- [ ] **H21** (L) · Uploaded documents sit under `wwwroot`, public to anyone with the link, outside backups. Move them to private storage served through an authorised action, check file contents as well as extensions, move the entrance upload after the voucher check, and configure a shared Data Protection key ring.
- [ ] **H20** (M) · Every merge to `master` deploys straight to production (`master_examsv2.yml`). Deploy to a staging slot, smoke-test `/healthz/ready`, then swap. Needs H21 and M10 first.
- [ ] **M11** (M) · Tests run on SQLite, so migrations, unique-key errors and case-insensitive comparison are never exercised. Add a SQL Server test run.
- [ ] **H24** (S to start, L in full) · Payment code and controllers have few tests, and nothing tests through HTTP. Add a `WebApplicationFactory` project; the audit's Testing review lists the twelve tests to write first.
- [ ] **L7** (S) · Add `global.json` (none exists), align the `dotnet-ef` versions, update CI's Node version.
- [ ] **M28** (S) · `Microsoft.VisualStudio.Web.CodeGeneration.Design` is still referenced by the web project; remove it from the published app and align the EF Core versions.

---

## Step 7 · Clean-up, after launch

None of these blocks launch. They make the code cheaper to change.

- [ ] **M22** (L) · Move payment logic out of `StudentDashboardController` into one service, and bring the entrance eSewa callback into line with it.
- [ ] **M23** (M) · Three copies of the profile and email flows. Remove the scaffolded Identity "Manage" pages students should not reach (changing email there breaks sign-in by registration number).
- [ ] **M24** (L, bit by bit) · Controllers and the layout use `AppDbContext` directly. Move queries into services as files are touched.
- [ ] **M27** (M) · Three definitions of "a faculty admin's colleges", and a copied privilege guard. Keep one of each.
- [ ] **M29** (M) · Marks entry is written three times. Merge the copies.
- [ ] **M30** (L, bit by bit) · Scaffolded CRUD is copied about 40 times. Extract paging and export helpers.
- [ ] **M5** (S now, L for nonces) · The Content Security Policy allows inline script and has no `object-src`, `base-uri` or `form-action`. Add those now; nonces need the inline handlers removed first.
- [ ] **M15** (M) · The audit log has no retention job, and "created" rows store temporary ids.
- [ ] **L2** (M) · Many places show `ex.Message` to users. Show a reference number and log the detail.
- [ ] **L3** (S) · Default passwords and test keys in seeders, an API key shown in a plain text box, an old password in git history.
- [ ] **L4** (S) · `nvarchar(max)` columns that are searched or sorted.
- [ ] **L5** (S) · Redundant indexes. Check production usage before dropping any.
- [ ] **L8** (S) · Dead code and stale files, in one clean-up pull request.

---

## UX and UI audit (11 December 2026)

`docs/UX-UI-AUDIT.md` lists 185 findings (5 Critical, 67 High, 90 Medium, 23 Low) and a six-phase roadmap. The scores were 4.5/10 for UX, 5.5/10 for UI and 2.5/10 for accessibility; the system does not meet WCAG 2.1 AA. Status by phase:

- **Phase 0, stop the harm (week 1):** about half done. Shipped: UX-STU-01 Pay Now under verification, UX-DSH-02 System Status card, UX-RPT-01 placeholder reports (#317); UX-MRK-01 Save Draft and leave guard, UX-PAY-01 payment dialog, UX-REG-01 Bulk Enroll, UX-ENT-01 and UX-ENT-02 entrance form, and the payment history and reconciliation detail pages (#308). Still open from the quick-wins list (section 8 of the audit): items 3, 4, 7 to 30, among them restoring `deleteRecord` on two lists, Active ticked by default on Create forms, `Layout = null` on nine PrintPdf views, confirmations on retotal Approve and Reject and on "Create All Matching", Delete hidden on built-in roles in the view, the two "Clear All" links, the "?" sort glyphs and replacement characters, 49 raw property-name labels, `user-scalable=no` on sign-in pages.
- **Phase 1, foundations (weeks 2 to 4):** not started. Shared confirmation dialog, persistent message region, submit guard, pager, sortable header, filter bar, page header with breadcrumb, form field, status badge, print layout, colour and type tokens, shell accessibility.
- **Phase 2, high-volume work (weeks 4 to 8):** not started beyond the Phase 0 items. Marks entry keyboard model and validation, exam form approval, symbol numbers and distribution, admit card printing, student import, profile completion, entrance flow. The unmerged `feat/student-forms-redesign` branch (1.5) overlaps with UX-EXM-01.
- **Phase 3, orientation; Phase 4, rollout; Phase 5, verify and clean:** not started.
