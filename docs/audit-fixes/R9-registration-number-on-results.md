# R9 · Published results carry the registration number the student is found by

Publishing stored each result under the registration number it reached through the exam form's semester enrolment. Most forms that students apply for online have no enrolment, so their results were stored with no registration number, and the student could not find them. Publishing now takes the number from the student the form names.

R items come from the product review of 3 December 2026; this one was found the same day, in the production checks for R1. The list is in [AUDIT-REMAINING-WORK.md](../../AUDIT-REMAINING-WORK.md), under "Result integrity".

## What was wrong

- A student finds their results by the registration number of their own registration. The Marksheet loads the result records that carry it (`StudentDashboardService.GetResultRecordsAsync`), and a re-total request is accepted only when a result record carries it for that exam (`GetOwnPublishedSubjectResultAsync`, H9).
- Publishing (`PublishResultsService`) stored the number of the registration it reached through the form's semester enrolment: form, then `SemesterEnrollment`, then its `StudentAdmissionId`, then the `StudentRegistrations` row with that admission. It has worked this way since August 2026.
- A form the student applies for online (`StudentDashboardService.CreateExamRegistrationAsync`) gets an enrolment only when the student has an admission and an active enrolment for the schedule's semester. It always names the student's registration, though: in `ExamRegistrations.StudentRegistrationId` and on its voucher (`ApplicationVouchers.StudentRegistrationId`).
- In production on 3 December 2026, students could reach 6,808 active exam forms (the ones their voucher names). Only 557 of them led to the student's registration number through the enrolment. A result published for any of the other 6,251 would have been stored without the student's number: the Marksheet would not show it, and the student could not ask for a re-total. It had not happened yet, because the app had never published a result in production (see Deploying it).

Students have no other way to see a result in the app; no page looks results up by symbol number. The publish preview would have shown the problem: its registration column reads "-" when it finds no number.

## What changed

- `PublishResultsService.GetRegistrationNumber` takes the number from, in order:
  1. the registration the form names (`ExamRegistrations.StudentRegistrationId`);
  2. the registration its voucher names (`ApplicationVouchers.StudentRegistrationId`);
  3. the registration reached through the semester enrolment, as before.

  A registration without a number is skipped.
- The preview loads the named registrations in one query, like its other lookups. Its registration column now shows the number that will be stored.

## Why this way

- **The student's own registration, not one found on the way.** The Marksheet and re-total requests identify the student by their registration. An online form names it directly, set from the student's payment; the enrolment path reaches it only through an admission, which most online applicants don't have.
- **The form first, then the voucher.** For an online form they name the same registration. The form's link is the one C10 added for lookups like this; the voucher is a second source for any form the C10 back-fill missed.
- **The enrolment stays as the last source.** Forms entered by a college or brought over from the old system may name no student; for them nothing changes.
- **Only the number.** Name, date of birth and sex on the result still come from the admission (see Left open).

## How it was checked

`PublishResultsRegistrationNumberTests`, 4 cases. Each publishes one college-verified form and reads the number stored on its result:

- `OnlineForm_WithoutAnEnrolment_IsStoredUnderItsOwnStudent`: the form names REG1 and has no enrolment; REG1 is stored.
- `Form_ThatNamesNoStudent_IsStoredUnderTheStudentItsVoucherNames`: only the voucher names REG1; REG1 is stored.
- `TheStudentTheFormNames_WinsOverItsEnrolment`: the form names REG1 and its enrolment leads to REG2; REG1 is stored.
- `Form_ThatNamesNoStudentAtAll_FallsBackToItsEnrolment`: neither names a student; REG2 is stored, through the enrolment.

With the old lookup put back for one run, the first three fail (the first two store no number, the third stores REG2) and the fourth passes. With the fix all four pass.

The full suite, with the filter CI uses (it leaves out the 3 known `StudentDashboardServiceTests` failures, H19), has 625 tests, and all pass.

Not checked: a publish in the running app, and a student then seeing the result on the Marksheet. The tests check the stored number, which is what both lookups match on.

## Deploying it

- No database change and no settings.
- **Nothing needs publishing again.** The app writes `ResultRecordMasterId = 0` on every result it publishes, and on 3 December 2026 production had none: every result there came from outside the app (see the check below). If the app publishes anything before this is deployed, this lists the exams and colleges to publish again after the deploy, so their results get the students' numbers:

```sql
SELECT r.ExamScheduleId, es.ExamScheduleName, r.CollegeId, COUNT(*) AS Results,
       SUM(CASE WHEN ISNULL(r.RegistrationNumber, '') = '' THEN 1 ELSE 0 END) AS WithoutRegistrationNumber
FROM ResultRecords r
JOIN ExamSchedules es ON es.Id = r.ExamScheduleId
WHERE r.ResultRecordMasterId = 0
GROUP BY r.ExamScheduleId, es.ExamScheduleName, r.CollegeId
HAVING SUM(CASE WHEN ISNULL(r.RegistrationNumber, '') = '' THEN 1 ELSE 0 END) > 0
ORDER BY r.ExamScheduleId, r.CollegeId;
```

- Publishing again computes each result from the current marks and leaves out forms that are not cleared (R2). If marks changed after the first publication, the result changes with them (R4).
- **Don't publish an exam that already has results from outside the app.** Publishing deletes every result of the schedule and college before it writes new ones, so it would replace them with results computed from the app's marks. R10 makes publishing refuse there.

- **Production, checked 3 December 2026:** all 151,100 results came from outside the app, created between 2 August and 11 November 2026; none has `ResultRecordMasterId = 0`. Every one carries a registration number and 151,092 of them belong to a student, so students can find them. That is why the results the Marksheet finds for 5,945 of the 6,808 forms students can reach match no form by symbol number and college, which publishing always writes. 150,515 of the results sit in a schedule and college with a cleared form, where a publish would replace them. This query splits the results into app-published and the rest:

```sql
SELECT x.Source, COUNT(*) AS Results,
       SUM(x.NoRegNo) AS WithoutRegistrationNumber,
       SUM(x.StudentsRegNo) AS WithAStudentsRegistrationNumber,
       SUM(x.Republishable) AS Republishable,
       MIN(x.CreatedDate) AS FirstCreated,
       MAX(x.CreatedDate) AS LastCreated
FROM (
  SELECT CASE WHEN r.ResultRecordMasterId = 0 THEN 'published in the app' ELSE 'other' END AS Source,
         CASE WHEN ISNULL(r.RegistrationNumber, '') = '' THEN 1 ELSE 0 END AS NoRegNo,
         CASE WHEN EXISTS (SELECT 1 FROM StudentRegistrations sr
                           WHERE sr.RegistrationNumber = r.RegistrationNumber)
              THEN 1 ELSE 0 END AS StudentsRegNo,
         CASE WHEN EXISTS (SELECT 1 FROM ExamRegistrations er
                           WHERE er.ExamScheduleId = r.ExamScheduleId
                             AND er.CollegeId = r.CollegeId
                             AND er.IsActive = 1
                             AND er.Status IN (2, 3, 4))
              THEN 1 ELSE 0 END AS Republishable,
         r.CreatedDate
  FROM ResultRecords r
) x
GROUP BY x.Source;
```

## Left open

- Publishing could replace results that came from outside the app, with no warning. R10 now refuses it.
- Name, date of birth and sex on a published result still come only from the student's admission (the name falls back to the voucher, then the user account). A result for a student without an admission has no date of birth or sex, although their registration holds both.
