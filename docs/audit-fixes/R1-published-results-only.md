# R1 · Students see marks only for published results

The student Marksheet page showed grades, grade points, GPA and a pass or fail outcome taken straight from marks entry, for exams whose result had not been published. It now shows marks only for published results; an exam with no published result is listed as "Not published" with nothing else on it.

R items come from the product review of 3 December 2026, not from the pre-launch audit. The list of them is in [AUDIT-REMAINING-WORK.md](../../AUDIT-REMAINING-WORK.md), under "Result integrity".

## What was wrong

A result is published when a `ResultRecord` exists for the student's registration number and the exam schedule. `StudentDashboardController.Marksheet` and `MarksheetPrint` built a marksheet for each published result, and then a second one for every other exam form the student had:

- Its subjects came from `ExamSubjectResults`, the rows marks entry writes.
- Once a subject's marks were submitted (`IsSubmitted`), the page showed its grade letter and Pass or Fail.
- The theory and practical grade points showed for every subject with a grade letter, submitted or not.
- The page computed a GPA and an overall Pass or Fail from those rows and offered the sheet for download with the university's header.

So a student could read their grades while marks entry was still under way, before anyone had checked or published them, and could print a sheet that looked like a result.

The Marksheet link is commented out of the student menu, but students hold `student.portal.marksheet` by default and the page opens by its address (`/Students/StudentDashboard/Marksheet`).

## What changed

- **New `StudentMarksheets.Build`** (`FWU.Exam.Management.Web/Helpers/StudentMarksheets.cs`). Both actions now call it; the two copies of the building code in the controller are gone.
  - For a published result it builds the same marksheet as before.
  - For an exam form with no published result it adds one entry that names the exam (schedule, semester, program, symbol number) with `IsPublished = false`, no subjects, no GPA, and `Result = "Not published"`.
- **`MarksheetViewModel.IsPublished`** tells the view which kind it has.
- **`Marksheet.cshtml`**: an unpublished entry shows a "Not published" badge and the line "The result for this exam has not been published yet." It has no subject count, no Download button and no print page.
- **`MarksheetPrint`** returned the view by its default name when the student had no registration number, and no view called `MarksheetPrint` exists. It now returns the `Marksheet` view there as well.

## Why this way

- **One definition of "published".** H9 already uses "a `ResultRecord` exists for this registration number and schedule" for re-total requests (`GetOwnPublishedSubjectResultAsync`). The marksheet now follows the same rule.
- **The exam stays listed.** A student who sat an exam can see that the result is awaited, which is better than an empty page.
- **Nothing from marks entry on an unpublished entry.** The view cannot show what the model does not carry, so the rule is enforced where the model is built, not by hiding columns in the view.
- **One builder for both actions.** The two copies had already drifted apart. A plain static method can also be tested without a database or a signed-in user.

## How it was checked

`StudentMarksheetsTests`, 5 cases, on objects in memory:

- `UnpublishedExam_IsListedWithoutMarksGradesOrOutcome`: a form with submitted, graded subjects and no result record gives one entry with no subjects, no GPA and "Not published".
- `PublishedExam_ShowsSubjectsAndThePublishedOutcome`
- `OnlyThePublishedExamCarriesMarks_WhenAStudentHasBoth`
- `SeveralFormsForOneUnpublishedExam_GiveOneEntry`
- `ScheduleFilter_KeepsOnlyThatExam_PublishedOrNot`

The full suite has 594 tests; 591 pass, and the other 3 are the known `StudentDashboardServiceTests` failures marked `KnownFailure` (H19).

Not checked: the page was not opened in a running app. The view compiles, but its new markup has not been seen in a browser, and nothing tests the two controller actions.

## Deploying it

- No database change and no settings.
- What students will notice: an exam without a published result no longer shows grades or a Download button.
- **Check first** whether any exam's marks were meant to be visible without being published. This query lists exam schedules that have graded subject results and no result records at all; after the deploy, students of those schedules see "Not published" until the results are published.

```sql
SELECT es.Id, es.ExamScheduleName, COUNT(DISTINCT er.Id) AS FormsWithGrades
FROM ExamSchedules es
JOIN ExamRegistrations er ON er.ExamScheduleId = es.Id AND er.IsActive = 1
JOIN ExamSubjectResults esr ON esr.ExamRegistrationId = er.Id
                           AND esr.IsActive = 1 AND esr.GradeLetter IS NOT NULL
WHERE NOT EXISTS (SELECT 1 FROM ResultRecords rr WHERE rr.ExamScheduleId = es.Id)
GROUP BY es.Id, es.ExamScheduleName
ORDER BY FormsWithGrades DESC;
```

- **Production, checked 3 December 2026:**
  - Six exams have graded subject results and no result records: the 2nd and 4th semester 2026 Regular exams of UG Civil, Computer and Architecture (schedules 1195 to 1205), with 411 forms with grades between them.
  - A student reaches only the exam forms their payment voucher names: 6,808 active forms. For 5,945 of them the Marksheet finds a result by the student's registration number, and they show as before. The other 863 show "Not published"; at least 322 of those have grades that show today.
  - Publishing stores the registration number it reaches through the form's semester enrolment, and only 557 of those 6,808 forms lead to the student's number that way. So a result published now is stored without the registration number of most online students, and their Marksheet keeps showing "Not published" after publication. That is R9 in `AUDIT-REMAINING-WORK.md`.

## Left open

- **Re-exam forms still read unpublished marks.** `GetFailedSubjectOptionsForStudentAsync` and `GetFailedSubjectOfferingIdsForSemesterAsync` in `StudentDashboardService` work out a student's failed subjects from `ExamSubjectResults` without asking whether the result is published, so a re-exam form can reveal a fail early. Decide whether re-exam forms should wait for publication.
- **A published marksheet shows today's marks.** Its subjects come from the current `ExamSubjectResults`, which can still be edited after publication, while the GPA and outcome come from the published record. Locking marks after publication is R4.
- A `ResultRecord` with no `ExamScheduleId` is skipped, as before, so such a result appears on no marksheet.
- The Marksheet and Re-evaluation links are still commented out of the student menu (`AppMenu.cs`). They can be switched back on once R9 is deployed; before that, a result the app publishes is stored without the registration number of most online students, who would see "Not published" for it. (Production's existing results all came from outside the app and carry the students' numbers; see the R9 document.)
