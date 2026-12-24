# G1 to G3 · Retotal results, the student portal and the fee catalogue

Three gaps found on 24 December 2026 while reviewing what the screens promise against what the backend does. In FWUEMIS a re-total (`ExamSubjectAndMarksCorrection`) changed the stored marks and the student's result; the student saw their marksheet and notices online; and every fee came from one catalogue (`FeeName`, `FeeDetail`) keyed by the office's budget code. In the application an approved re-total only changed the request row, the student menu hid the marksheet and re-evaluation pages, and the Bill Titles screen existed but nothing read it.

This change closes the three gaps. It sits on top of P1 to P7 and the Phase 0 and 3 import tooling.

## What changed

### G1 · An approved re-total changes the result

- **Approve applies the marks.** Approving a request that is under review (`RetotalRequestService.ApproveRetotalRequestAsync`) now writes the revised theory marks to the subject result (`ObtainedMarksTheory` and its confirming entry), clears any theory mark status such as Abs, regrades the row with `GradeCalculationService.AssignGrades`, and sets the request to `Completed`. The original marks and grade are kept on the request (`OriginalObtainedMarks`, `OriginalGradeLetter`) when not already recorded.
- **The computed grade wins.** The grade letter the office types is compared with the computed one; when they differ the computed grade is applied and the typed letter is noted in the admin remarks.
- **The grading scheme is pinned.** A result saved before schemes were stored per row has no `GradingSchemeId`; the service pins the one marks entry would use (the student's batch scheme on a re-exam schedule, otherwise the schedule's scheme) before regrading, so the re-total reads the same scale as the rest of the marks.
- **The published record is recomputed.** When a `ResultRecord` exists for the student, exam and college, the publish preview is run for that college and the record's theory, internal, practical and total marks, GPA, grade points and Pass/Fail are rewritten in place. Without a published record the message says the change will show once the result is published.
- **The confirmation lock is overridden, loudly.** A re-total on a confirmed form (P3) is applied, the message says so, and the `RetotalApplied` audit entry is written at Warning severity with the before and after values.
- **Approving without revised marks** records the approval only and changes no marks. A request that is not under review, or whose subject result is gone, is reported without touching marks.
- **Screens.** The approve action shows the service's message as a success or error banner; the request details page says what was applied (marks and grade before and after) or that the result was left unchanged.

### G2 · The student portal shows the marksheet, re-evaluation and notices

- **Menu.** The Marksheet and Re-evaluation items were commented out "for now"; they are shown again (`AppMenu`), behind the permissions students already hold (`student.portal.marksheet`, `retotaling.view`). The marksheet carries only published results, so a student sees nothing from marks entry before the office publishes.
- **Notices.** New permission `student.portal.notices` (group student.portal, granted to the Student role). The Students area gets a Notices list and a single-notice page, limited to notices with a published date of today or earlier in Nepal time; the tenant filter on `Notice` keeps each office's notices to its own students. The portal landing page gets a Notices card and a "Latest notices" panel with the three newest.

### G3 · Bill titles become the fee catalogue

- **Code on bill titles.** `BillTitle.Code` (optional, 50 characters): the office's budget code, for example `03/007.1`. Shown and editable on the Bill Titles screens.
- **Links on the exam schedule.** `ExamSchedule.ExamFeeBillTitleId`, `PracticalFeeBillTitleId` and `LateFeeBillTitleId`, each optional, picked on the schedule Create and Edit forms from the office's active bill titles (labelled code, name and amount).
- **One resolver.** `FeeResolver` (`IFeeResolver`) prices a schedule: a linked bill title that is active and inside its applicable and through dates supplies the amount; otherwise the flat amount typed on the schedule (`ExamFee`, `PracticalSubjectFee`, `ExtendedDateCharge`) applies as before. For a practical title without an amount its `PracticalFee` column is used. Certificate fees come from active titles of category `Certificate` whose name contains the document type, preferring the one naming the student's level.
- **Callers.** The student dashboard's exam fee, practical fee and late fee reads, the entrance application fee, and the certificate issue page (fee shown per document type) all go through the resolver. Nothing about how a payment is recorded changed.
- **Seed.** The FWUEMIS catalogue, 29 titles of tenant 1 with their codes, categories and amounts, via `Migrations/Prod_SeedBillTitles.sql` (production) and `BillTitleSeeder` (development start-up only). Inserts only: a title whose code already exists for the tenant is never touched.
- **Database.** Migration `20261224081014_AddBillTitleCodeAndScheduleFeeLinks`: the four columns, three indexes and three NO ACTION foreign keys. No existing row changes.

## Why this way

- **Re-total writes marks, not a correction table.** FWUEMIS kept a separate correction log and the operator re-ran the result. Here the subject result is the single source and publishing already recomputes from it, so the request becomes the audit trail and the marks move once. The request keeps the before values, and the audit log keeps the after values, so nothing is lost.
- **Recompute in place rather than republish.** Republishing a whole college to fix one student would also rewrite rows the office may have confirmed. The record of the one student is rewritten from the same preview code publishing uses, so the numbers agree with what a republish would produce.
- **Override the lock instead of refusing.** A re-total is the office's own correction procedure and is the reason a confirmed result would ever change. Refusing would force an unconfirm, a change and a reconfirm by hand; applying it with a Warning audit entry keeps the trail without the detour.
- **Links on the schedule, amounts kept.** Production schedules carry typed amounts and the payment flows read them. Keeping those as the fallback means nothing changes on the day the script runs; the office moves one schedule at a time to catalogue pricing by picking titles.
- **A resolver, not a join everywhere.** Four services read fees. One class holds the in-force rule and the fallback, and the tests prove it once.

## How it was checked

- `RetotalApplyTests`, 11 cases: revised marks and grade written and the request completed; original values kept when already recorded; an Abs token cleared once marks exist; the computed grade applied and the typed letter noted; a published record recomputed in place; no record says so; a confirmed form applied with a Warning; no revised marks records the approval only; not under review fails; a missing subject result changes no marks; a college admin of another college finds nothing.
- `FeeResolverTests`, 16 cases: schedule amounts without links; nothing set up gives zero; unknown schedule; a linked title in force wins; inactive, out of date or amount-less titles fall back; boundary days apply; the practical fee column; the late fee link; batch pricing; the dashboard reads go through the resolver; certificate fee by type, by level, and ignoring inactive, other-category, out-of-date and other-tenant titles; the display name of a document type.
- `StudentPortalMenuTests`, 4 cases: Marksheet and Re-evaluation shown; Notices behind its permission; every portal menu permission granted to the Student role; the permission catalogued in the student.portal group.
- Ten existing test classes were updated for the new constructor dependencies and still pass.
- The full suite with the CI filter has 936 tests at this commit, all passing. The solution builds in Release.
- The three SQL scripts were run twice each on the local copy of production: the second runs changed nothing. After them the schedule has three fee-link columns, `BillTitle` has `Code`, 29 bill titles carry a code, and `student.portal.notices` exists and is granted to Student.

## Deploying

Run in this order, each as the application's database user, before the code goes out:

1. `FWU.Exam.Management.Infrastructure/Data/Migrations/20261224081014_AddBillTitleCodeAndScheduleFeeLinks.sql`: adds the columns, indexes and foreign keys and the migration history row. No row changes.
2. `Migrations/Prod_SeedBillTitles.sql`: inserts the 29 bill titles of tenant 1 that do not yet exist by code. Stops if tenant 1 is missing.
3. `Migrations/Prod_AddStudentPortalNoticesPermission.sql`: adds the permission and the Student grant. Signed-in users get it within the permission cache window or at restart.

**Effect on existing data.** None of the scripts updates or deletes a row. Fees charged stay the same until the office links a bill title on a schedule. Published results change only when the office approves a re-total with revised marks, and then only the one student's record. The marksheet and re-evaluation pages show only what is already published.

**What to do after deploying.** On each open exam schedule, pick the exam, practical and late fee bill titles if the office wants catalogue pricing. Check that notices meant for students have a published date. For pending re-total requests, mark them under review and approve them with the revised marks: the result updates on approval.
