# Audit: remaining work

This file goes with `FWU Exam Management — Pre-Launch Engineering Audit.md`. The item numbers (C1, H11, M7 and so on) are the audit's. Each entry here says what is wrong and what to change in one or two lines; the audit section has the full reasoning and sample code. What each finished fix changed, and why, is in `docs/audit-fixes/` (start with its `README.md`).

Last updated: 3 December 2026, branch `fix/pre-launch-audit` (after the C2 follow-up commit).

Sizes are the audit's: **S** is under two hours, **M** is up to a day, **L** is several days.

## Where things stand

| Level | Fixed | Still open |
| --- | --- | --- |
| Critical (11) | C1 to C11 | One part of C11 ("Download All") |
| High (24) | H1, H3, H5, H6, H7, H8, H9, H19, H22, and the main part of H15 | H2, H4, H10, H11, H12, H13, H14, H16, H17, H18, H20, H21, H23, H24 |
| Medium (30) | None | All 30 |
| Low (8) | Half of L1 | The rest |

- **Committed, not pushed.** The fixes are on the local branch `fix/pre-launch-audit`: one commit per item, in the order the work was done, each with its document in `docs/audit-fixes/`. Nothing is pushed or merged.
- Every commit builds on its own, and at every commit all tests pass except the 3 the audit names in H19. At the last commit: 566 tests, 563 pass. The 3 are marked `KnownFailure` and wait for a decision (see 1.4).

Work through the steps in order. Step 1 comes first because a fix protects nobody until it is deployed.

---

## Step 1 · Ship what is already fixed

### 1.1 Review and commit

- [x] Create a branch from `develop` and commit the work: `fix/pre-launch-audit`, one commit per item.
- [ ] Push the branch and open a pull request into `develop`.
- [ ] Review it. Each commit holds one item and its document, so the branch can be read commit by commit. To split it into several pull requests instead, these groups share the fewest files (`EntryPoint.cs`, `Permissions.cs` and `StudentDashboardController.cs` are shared by several items):
  1. Sign-in and accounts: C1, C2, H3
  2. Payments: C3, C4
  3. College and tenant isolation: C5, H1, H9
  4. Entrance applications: C6, the entrance-to-admission conversion, H15
  5. Email and SMS: C7, H7
  6. Stored script: C8, H8
  7. Grades and results: C9, C10, C11, with the migration
  8. Operations: H5, H6, H19, H22
- [ ] Run the tests: `dotnet test tests/FWU.Exam.Management.Infrastructure.Tests --filter "Category!=KnownFailure"`

### 1.2 Database scripts for production

Run them in this order. Production has no automatic migration step (H18), so each is applied by hand.

- [ ] **Checks first.** No grading scheme may have two bands with the same minimum (query in `docs/audit-fixes/MIG-database-migration.md`). Every grading scheme needs a band starting at 0% (query in `C9-grade-bands.md`). Every active SMS and GumpNow email setting must point at `https://message.gumpnow.com` (query in `H7-messaging-gateway.md`). Check the production grants of `students.create/edit/delete` (C2) and `retotaling.reject` (H9), the payment type names students see (C3), that one student category is active (CONV), and that no registration number is used twice (query in `C2-registration-number-binding.md`).

- [x] **Applied to production on 3 December 2026** (6,783 of 394,790 exam forms linked to their student by the back-fill). **Before the deploy:** `FWU.Exam.Management.Infrastructure/Data/Migrations/20261202122204_AddSettlementKeyStudentLinkAndResultIndexes.sql`. The new code needs its columns. It is safe to run twice.
  - It stops with a clear message if two grade bands in one grading scheme start at the same percentage. Correct the bands under Exams > Grading Schemes, then run it again.
  - It rebuilds an index on `ExamSubjectResults` (about 1 million rows). Run it in a quiet window.
- [x] **Applied to production on 3 December 2026.** **Before the deploy, after the one above:** `FWU.Exam.Management.Infrastructure/Data/Migrations/20261203022724_MakeRegistrationNumberUniqueAcrossTenants.sql` (C2 follow-up). Registration numbers become unique across the system. It stops with error 51001 if a number is used by two registrations; correct them and run it again. Safe to run twice.
- [ ] **With the deploy:** `Migrations/Prod_AddPaymentReconciliationConfirmPermission.sql`. Until it runs, only a SuperAdmin can use "Confirm Paid" and "Mark Failed".
- [ ] **After the deploy:** `Migrations/Prod_RedactSecretsInAuditLog.sql`. It masks the password hashes, gateway keys and SMTP passwords that older audit rows hold. Run it in a quiet window, after the new code is live, so that no new secrets are written behind it.
- [ ] **Any time (optional):** `Migrations/Prod_RevokeBackupRestoreFromFacultyAdmin.sql`. It only hides a menu tile; the application already refuses everyone except SuperAdmin.

### 1.3 After the deploy

- [ ] **Rotate** the SMS and email gateway keys and the SMTP password. They were readable in the audit log (H6).
- [ ] **Regrade and republish** results that were graded while C9 was live. A percentage that fell between two bands got the wrong grade. There is no tool for this yet; it needs a script or a small admin action.
- [ ] **Check re-exam forms and admission links** created while C10 was live. Some forms may carry another student's marks or admission.
- [ ] **GitHub:** make the new test job (`.github/workflows/ci.yml`) a required check on `develop` and `master`. The two workflow files have not yet run on GitHub, so watch the first run.
- [ ] **Packages:** the web project has one new dependency, `HtmlSanitizer` 11.0.74 (used for notices, H8).
- New settings, all optional, with their defaults: `Security:SessionRecheckMinutes` (2), `Database:CommandTimeoutSeconds` (120), `Database:RetryOnTransientFaults` (true).

### 1.4 Decisions for the team

Each of these changes what the code should do. None can be settled by reading the code.

- [ ] **The three failing tests (H19).** Commit `0a321431` changed which re-exam schedules a student sees, and three tests in `StudentDashboardServiceTests` have failed since. Either the tests are right or the new rule is. Fix whichever is wrong, then remove the `KnownFailure` mark.
- [ ] **First passwords for students (H2).** Today it is the date of birth. Choose how a new student gets a password instead: a random one-time password by SMS or email, or a set-password link.
- [ ] **Backup and Restore (H5).** It is now SuperAdmin-only and safe from path tricks. But restore cannot work on Azure SQL, and it likely never worked, because it restores over the database it is connected to. The audit advises removing the feature.
- [ ] **Re-total requests (H9).** Deleting one now needs the `retotaling.reject` permission, so college admins can no longer delete them. A student can no longer open a re-total against a result that is not published. Confirm both are wanted.
- [ ] **Message provider (H7).** The app now sends SMS and email only to `message.gumpnow.com`. Changing provider needs a code change in `MessagingGatewayRules`. Confirm that is acceptable.
- [ ] **Converted entrance applicants.** A converted applicant gets the first active student category. Say which category it should be.
- [ ] **Fee exemption.** Anyone who can edit an admission can set `HasFeeExemption`. Say who should be allowed to.
- [ ] **PDF licence (M28).** QuestPDF runs under the Community licence. Confirm that FWU, not ZyloBrains, is the licensee, or buy a licence.

### 1.5 Loose ends in the fixed items

Small gaps that were left on purpose or found on the way. Each is a short task.

**C2 follow-up (done)**
- [x] A registration number posted by hand or imported could bind another student's account. Fixed: registration numbers are unique across the system (code and database), a new registration never takes over an existing account, imported numbers must be well formed, and the forms no longer bind the number. See `docs/audit-fixes/C2-registration-number-binding.md`.
- [ ] Found by the review of that fix: `PermanentAddressId` is still bound on the registration Edit form, and the service overwrites whichever address row the posted id names (addresses have no tenant). Take the id from the stored registration.
- [ ] Found by the review of that fix: the legacy email link trusts the email on file. An administrator who sets a registration's email to another student's old login email, then generates a number, can rename that student's account. Also require the account's current email to match.
- [ ] Deleting a registration leaves its login account active. It can no longer be claimed by a new registration, but nothing disables it.

**Payments (C3, C4)**
- [ ] Old payment rows have no `GatewaySettlementKey`, so the "credited twice" guard covers new payments only. Decide whether to fill the key for old rows.

**Grades and results (C9, C10, C11)**
- [ ] C9: the fallback used when a result has no grading scheme is unchanged. Decide what should happen in that case.
- [ ] C10: the migration fills `ExamRegistrations.StudentRegistrationId` only where a voucher names the student. In production that linked 6,783 of 394,790 exam forms; the other 388,007 have no link, so a re-exam set up from one of them starts without carried-forward marks. Look for a wider back-fill (for example through the form's semester enrolment and admission), checked against the data, before the next re-exam period.
- [ ] C10: `StudentDashboardService.CreateExamRegistrationAsync` never loads `schedule.ExamType`, so `IsSupplementary` is always false on forms a student creates.
- [ ] C10: several lookups still find a student by the account's email instead of the account link: `AdmitCardService.GetStudentExamRegistrationIdsAsync`, `StudentDashboardService.LoadStudentExamRegistrationIdsAsync`, and three places in `StudentDashboardController` and `StudentDashboardService`. Most are guarded against an empty email.
- [ ] C11: the index is in place. "Download All" admit cards still builds everything in memory; make it work in batches (**M**).

**Isolation (C5, H1)**
- [ ] H1: the tenant interceptor does not refuse a new row that arrives with another tenant's id. Other scaffolded edit screens still save the whole posted entity (this is M3).

**Entrance (C6, H15, conversion)**
- [ ] The cookie that proves a visitor verified a voucher lasts 2 hours and depends on the Data Protection key ring, which is not configured yet (H21).
- [ ] H15: the voucher lookup now filters in SQL. For a true index seek, add a stored computed column with the last six characters and index it (**S**).
- [ ] Convert to Admission has no guard against a double click, and `GenerateCollegeRollNumberAsync` is "count plus one", so two conversions at once can get the same roll number.
- [ ] `ConvertToAdmission` and `MarkUnderReview` check the role only, not a permission.
- [ ] Conversion stops with a message when the applicant's email already belongs to another student. Staff then have to fix the email by hand.

**Sessions (H3)**
- [ ] Deleting a role, and deactivating a student from the registration pages, reach signed-in users at the next two-minute check, not on their next request. Add the same call the Users pages make (`IUserAccessChangeTracker.RecordChangeAsync`) if that matters.
- [ ] With more than one server, a change made on one server reaches the others at the two-minute check.

**Email, SMS, notices, audit log (H6, H7, H8)**
- [ ] H7: the "send test" pages still use `sms.edit` and `gumpnowemail.edit`, which FacultyAdmin holds by default.
- [ ] H6: gateway keys and SMTP passwords are still stored unencrypted in their own tables, and `SmsLogs` and `GumpNowEmailLogs` still keep message text.
- [ ] H8: the notice sanitizer still allows `style` attributes and images from other sites (its defaults).

**Database retries (H22)**
- [ ] Five flows that open their own transaction are not retried: one in `ExamScheduleService`, one in `StudentDashboardService`, two in `StudentRegistrationService` and one in `SubjectOfferingService`. Each needs to be made safe to replay first.
- [ ] The command timeout is still 120 seconds. The audit asks for 30 seconds, with a longer one for exports and jobs.

**Found while documenting the fixes** (details in each document's "Left open")
- [ ] C2: `SendRegistrationNotificationsAsync` reads the registration without scope, and Create and Edit accept any posted `CollegeId`.
- [ ] C3: offline payment (bank voucher, cash, ConnectIPS) is no longer possible for exam fees; decide whether it is needed. The page script matches gateway names exactly while the server filter matches part of the name.
- [ ] C4: the entrance-exam eSewa flow (`EntranceExamApplicationService.CompleteEsewaPaymentAsync`) completes payments with its own check-then-save, not `CompletePaymentOnceAsync`. A payment held as a duplicate is checked again, and logged again, on every reconciliation run.
- [ ] C8: the new email rule refuses apostrophes (`o'brien@example.com`). `StudentDashboardController.UpdateEmail` still uses `EmailAddressAttribute`, and `EditProfile.cshtml` still uses the old pattern.
- [ ] C9: a grading scheme with no bands still falls back to the built-in scale, and a percentage above 100 now gets the top band.
- [ ] H5: if `RESTORE` fails after `SET SINGLE_USER`, nothing sets the database back to `MULTI_USER`.
- [ ] H9: the Marksheet page still shows a Retotal link for results that are not published (it now leads to 404), and the re-total list shows Delete to users without `retotaling.reject`.
- [ ] H3: after a role is deleted, its members' cached permissions can last 10 minutes.
- [ ] H1 (possible, not checked): the semester enrolment edit form does not post `StudentAdmissionId` or `SemesterInstanceId`, which carry `[Range(1, ...)]`, so saving it may always fail validation. This predates the audit work.

**Production schema (found on 3 December 2026, H18)**
- [ ] Production is missing most indexes the migrations create on `GradeDefinitions` and `StudentRegistrations`: only the primary keys and `IX_StudentRegistrations_StudentAdmissionId` exist. Missing include the foreign-key indexes, the unique index on `StudentRegistrations.Email` (the code assumes student emails are unique) and the per-tenant registration-number index. Other tables are probably similar. Compare the whole schema with a database built from the migrations (H18) and add what is missing; check for duplicate student emails first.

**Noticed on the way, not in the audit**
- [ ] `AppUser.ValidFrom` and `ValidTo` are stored and shown, but sign-in never checks them.
- [ ] `RoleController` deletes any role, including the built-in ones, and its AJAX delete writes no audit entry.
- [ ] `UserController` delete actions ignore the result of `DeleteAsync`, so a failed delete still shows "deleted successfully".
- [ ] A signed-in request without the `/tenant/{code}` prefix is sent to the login page.

---

## Result integrity (product review, 3 December 2026)

These are not audit items. The product review of 3 December 2026 found them in the path from marks entry to a published result, and advised doing them before the next result cycle. They are on the branch `fix/product-review-result-integrity`, not yet committed, each with its document in `docs/audit-fixes/`.

- [x] **R1** · Students could see grades, GPA and pass or fail on the Marksheet page before the result was published. Fixed: marks show only for published results. See `docs/audit-fixes/R1-published-results-only.md`. Left open there: re-exam forms still work out failed subjects from unpublished marks.
- [x] **R2** · Rejected and withheld exam forms got symbol numbers, centres, admit cards, attendance-sheet rows and marks (`Status >= CollegeVerified` lets 5 and 6 through), and publish had no status check. Fixed: one rule, `RegistrationStatusRules`, used at every step. See `docs/audit-fixes/R2-cleared-forms-only.md`. Left open there: confirm what "Withheld" means, and decide whether marks may be saved for pending re-exam forms (the grids list them but the save skips them).
- [ ] **R3** (S) · The marks grid moves to the next student after two characters (`_MarksEntryWizard.cshtml`), on a field that takes values such as 100 and 45.5. Remove the automatic move; keep Enter.
- [ ] **R4** (M) · "Submit" sets `IsSubmitted` but nothing refuses a later edit, and marks and grade letters can be edited or deleted after the result is published. Refuse changes to submitted marks and to published results, with a deliberate reopen step. This goes with M13 (marks validated on the server).
- [ ] **R5** (S, needs a decision) · College admins hold `resultrecords.manage`, which is the publish permission, so a college can publish its own results. Decide who may publish.
- [ ] **R6** (M, needs the exam office) · Pass rules to confirm and then correct: an absent student scores 0 and publishes as Fail; separate theory and practical pass marks apply only to re-exams; the grade denominator leaves out practical-internal marks while the total includes them; publish regrades with the schedule's grading scheme, not the one stored on the result.
- [ ] **R7** (S, found 3 December 2026 in a walkthrough on a copy of the dev database) · Symbol number generation in a faculty office can't see other offices' forms. `GetNextStartSequenceAsync` and the collision pre-check in `SymbolNumberService` go through the tenant query filter, but symbol numbers are unique across the whole system (`IX_ExamRegistrations_SymbolNumber`). So the EEO office starts at `8330001`, which OCE already holds, and generation fails with "Symbol number collision detected"; it works only with a starting sequence typed past every office's numbers. Not caused by R1 or R2: the same code is on `develop`. Production has the same unique filtered index and no duplicate symbol numbers (checked 3 December 2026), so there it fails with the error rather than saving duplicates. Fix: read the highest sequence and check collisions with `IgnoreQueryFilters()`.
- [x] **R8** · The faculty office's "Final Approve" (CollegeVerified to AdminVerified) unlocked nothing; production had 2 admin-verified forms against 110,649 college-verified. Removed at the user's request; existing admin-verified forms keep their status and stay cleared. The college's step is now called "Approved" on every screen and export. See `docs/audit-fixes/R8-remove-admin-approval.md`.
- [x] **R9** (found 3 December 2026 in the production checks for R1) · Publishing stored each result under the registration number it reached through the form's semester enrolment, which most online forms don't have (in production only 557 of the 6,808 forms students can reach led to the student's number), so students would not find a result the app published, on the Marksheet or for a re-total. Not caused by R1 or R2: it has worked this way since August. The app had never published a result in production, so nothing needs publishing again. Fixed: the number comes from the registration the form names, then its voucher's, then the enrolment. See `docs/audit-fixes/R9-registration-number-on-results.md`. Left open there: date of birth and sex still come only from the admission.
- [ ] **R10** (S, needs a decision; found 3 December 2026 in the production checks for R9) · Publishing replaces results it did not publish. All 151,100 results in production came from outside the app (created 2 August to 11 November 2026; none has `ResultRecordMasterId = 0`, which the app writes on every result it publishes), and 150,515 of them sit in a schedule and college with a cleared form. Publishing there deletes every result of the schedule and college and writes new ones from the app's marks, for cleared forms only (R2), with no warning; college admins hold the publish permission too (R5). Fix: the preview says how many of the results there did not come from the app, and publishing does not replace them unless someone deliberately chooses to. Decide whether that is a refusal or a confirmation; R4's reopen step could be the deliberate choice.

---

## Step 2 · Small fixes, one sitting each

All are **S** unless marked. They are independent, so take them in any order; this order is by risk.

- [ ] **H11** (S to M) · The daily semester-promotion job compares semester ids with semester-instance ids, so it never promotes, or promotes from the wrong schedule. Compare instance ids with instance ids in `SemesterEnrollmentService`, add a test that a promotion really happens, do not run it at start-up, and take a database lock so only one server runs it.
- [ ] **H4** · Rate limits count views of the login page and are keyed by IP, so a campus lab gets locked out, while one password tried across many accounts is never slowed. Count POSTs only, and add one IP-wide limit on login POSTs.
- [ ] **M7** · Two-factor sign-in can be switched on but login never asks for the code, because it calls `SignInAsync` directly. Send users with 2FA through `PasswordSignInAsync` and the `LoginWith2fa` page.
- [ ] **M1** · When the gateway confirms a payment the app cannot link, the last-resort record fails to save, because EF cannot translate the `Contains` call (`StudentDashboardService.cs` around line 2075). Load the few payment types and match in memory.
- [ ] **M25** · If `ESewaConfig:SkipVerification` is ever "true", every eSewa payment is accepted unchecked. Allow it in Development only.
- [ ] **M8** · "No account found with this email address" tells an attacker which emails exist, and reset links are built from the request's host. Show one neutral message, and build links from a configured site address.
- [ ] **M6** · A name that starts with `=` becomes a live formula when an admin opens a CSV export. Fix `EscapeCsv` in `Domain/Extensions/StringExtensions.cs` and the one export that does not escape quotes.
- [ ] **M2** · 10 POST actions have no anti-forgery token and `Archive(id)` changes data on a GET. Add the automatic anti-forgery filter globally and make `Archive` a POST.
- [ ] **M4** · Excel imports have no size or row limit. Add both in `SubjectCatalogsController` and `StudentRegistrationsController`.
- [ ] **L1** (the rest) · Add `UseHttpsRedirection`, and mark the `tenant_code` cookie `Secure` outside Development. The two tenant-listing pages already require sign-in.
- [ ] **M10** · There are no health endpoints. Add `/healthz/live` and `/healthz/ready` and let them through the tenant middleware. H20 needs this.
- [ ] **M16** · Three SaveChanges interceptors each rescan the change tracker and write one log line per entity. Scan once and drop the per-entity log.
- [ ] **M19** · The admin dashboard runs 17 count queries on every view. Cache the numbers for a few minutes.
- [ ] **M20** · Bulk account creation compares `UserName.ToLower()`, which scans the whole Users table for each student. Compare `NormalizedUserName` instead.
- [ ] **M18** · The login page loads a 900 KB logo, and static files get no cache header. Resize the logo and add `Cache-Control`.

---

## Step 3 · Needs a decision first

- [ ] **H2** (M) · Student passwords are the date of birth, written past the password rules, and any edit of the registration resets the password back to it. After the decision in 1.4: issue a random one-time password through the normal validators, delete the reset-to-birth-date block in `StudentRegistrationService`, and enforce "must change password" on every request, not just once after login.
- [ ] **H12** (S to M) · One delete can remove payment logs (with their exam schedule), bank vouchers (with a bank, bill title, college or academic year), or detach about a million results from their grading scheme. Change those foreign keys to `Restrict`, and decide which reference data becomes a soft delete. Note: `ExamScheduleService.DeleteExamScheduleAsync` also hard-deletes payment logs and admit cards in code.

---

## Step 4 · Data integrity

These need migrations. Until H18 is done, each one also needs its own hand-run script.

- [ ] **H10** (M) · Nothing in the database stops a second registration for the same student and schedule, a second result for the same subject, a second admit card, or a second enrolment. Remove existing duplicates first, then add the four unique indexes from the audit, and treat error 2601 as "already exists" in the create paths. The student link from C10 is in place, so the first index is now possible.
- [ ] **M3** (M) · Edit screens copy every posted property onto the entity, so each edit wipes fields the form did not post and lets a user set hidden ones such as `GradeLetter`. Copy named fields only, starting with `ExamSubjectResultService`.
- [ ] **M13** (M) · Marks are floats with no range checks; the dev database holds marks above full marks. Add validation and CHECK constraints. Changing the column type is a separate, larger job.
- [ ] **M14** (M to L) · Statuses are free text, and `ResultRecords` stores marks in `nvarchar(5)`, so a total of 1000.5 fails a whole college's publish. Widen the columns first; move statuses to enums later.
- [ ] **M12** (M) · Exam-form deadlines use the server's clock (UTC), so forms close 5 h 45 min late. The branch `feature/exam-schedule-expiry-nepal-time` started this; finish it with a `TimeProvider` and tests.
- [ ] **L6** (S to M) · Money as float, a decimal without precision, dates as text.

---

## Step 5 · Performance

Start with the first two: they are small and remove the worst risk at peak.

- [ ] **H14** (S to M) · Permissions load with blocking calls inside a `lock`, and the static grade-point cache is never cleared. Make the permission load async with `GetOrCreateAsync`, and move grade points into `IMemoryCache`, cleared when a grading scheme is saved.
- [ ] **H13** (M) · Every page costs about 10 queries, and student pages 40 to 60. Read roles from the cookie in the layout and side menu (safe now: H3 keeps the cookie's roles current), cache layout data per user, skip the 17 admin counters for students, and remove `UseFacultyResolution` if nothing reads its result.
- [ ] **M17** (M) · Provinces, districts, local levels and gateway settings are re-read on every request. Cache them.
- [ ] **M21** (M) · Lists of 5,000 ids are sent back to SQL Server as parameters. Join on the schedule instead.
- [ ] **H17** (M) · Exports and some lists load whole tables. Clamp every page size to 100, split the student export's collection includes, skip `AdjustToContents` above about 2,000 rows, and stream large CSVs.
- [ ] **H16** (M to L) · Imports, "Check All Pending" and bulk account creation run inside a web request or a `Task.Run`. Move them to a real job queue. Right away: cap the import's error list in TempData at 10 entries.
- [ ] **M9** (M) · Email and SMS are sent inline with 100-second timeouts, so the payment success page waits for SMTP. Queue notifications and shorten the timeouts.

---

## Step 6 · Delivery and operations

In this order; each one makes the next safer.

- [ ] **H18** (M to L) · Schema changes reach production by hand, and migrations live in two folders. Compare a database built from migrations with production, write one reconciling migration, move everything into one folder, then generate and apply the script in CI before each deploy.
- [ ] **M26** (M) · New permissions never reach production on their own; this audit work added two more hand-run scripts. Seed permissions idempotently at start-up or in the migration step.
- [ ] **H23** (S for logging, M for alerts) · Logs go to a local file as plain text and most `catch` blocks log nothing. Send structured logs to Application Insights, add request logging, log in the `catch` blocks on payment paths, and add alerts.
- [ ] **H21** (L) · Uploaded documents sit under `wwwroot`, public to anyone with the link, outside backups. Move them to private storage served through an authorised action, check file contents as well as extensions, move the entrance upload after the voucher check, and configure a shared Data Protection key ring.
- [ ] **H20** (M) · Every merge deploys straight to production. Deploy to a staging slot, smoke-test `/healthz/ready`, then swap. Needs H21 and M10 first.
- [ ] **M11** (M) · Tests run on SQLite, so migrations, unique-key errors and case-insensitive comparison are never exercised. Add a SQL Server test run.
- [ ] **H24** (S to start, L in full) · Payment code and controllers have almost no tests, and nothing tests through HTTP. Add a `WebApplicationFactory` project; the audit's Testing review lists the twelve tests to write first.
- [ ] **L7** (S) · Add `global.json`, align the `dotnet-ef` versions, update CI's Node version.
- [ ] **M28** (S) · Remove the scaffolding package from the published app and align the EF Core versions.

---

## Step 7 · Clean-up, after launch

None of these blocks launch. They make the code cheaper to change.

- [ ] **M22** (L) · Move payment logic out of the 2,629-line `StudentDashboardController` into one service, and bring the entrance eSewa callback into line with it.
- [ ] **M23** (M) · Three copies of the profile and email flows. Remove the scaffolded Identity "Manage" pages students should not reach (changing email there breaks sign-in by registration number).
- [ ] **M24** (L, bit by bit) · Controllers and the layout use `AppDbContext` directly. Move queries into services as files are touched.
- [ ] **M27** (M) · Three definitions of "a faculty admin's colleges", and a copied privilege guard. Keep one of each.
- [ ] **M29** (M) · Marks entry is written three times. Merge the copies.
- [ ] **M30** (L, bit by bit) · Scaffolded CRUD is copied about 40 times. Extract paging and export helpers.
- [ ] **M5** (S now, L for nonces) · The Content Security Policy allows inline script. Add `object-src`, `base-uri` and `form-action` now; nonces need the inline handlers removed first.
- [ ] **M15** (M) · The audit log has no retention job, and "created" rows store temporary ids.
- [ ] **L2** (M) · 134 places show `ex.Message` to users. Show a reference number and log the detail.
- [ ] **L3** (S) · Default passwords and test keys in seeders, an API key shown in a plain text box, an old password in git history.
- [ ] **L4** (S) · `nvarchar(max)` columns that are searched or sorted.
- [ ] **L5** (S) · Redundant indexes. Check production usage before dropping any.
- [ ] **L8** (S) · Dead code and stale files, in one clean-up pull request.
