# R2 · Only cleared exam forms get symbol numbers, admit cards, marks and published results

An exam form's status runs Pending (1), CollegeVerified (2), AdminVerified (3), Registered (4), Withheld (5), Rejected (6). Most of the exam pipeline let a form through with `Status >= CollegeVerified`, which also lets Withheld and Rejected through, and publishing had no status check at all. One rule now decides which forms are cleared to sit the exam, and every step after verification uses it.

R items come from the product review of 3 December 2026. The list is in [AUDIT-REMAINING-WORK.md](../../AUDIT-REMAINING-WORK.md), under "Result integrity".

## What was wrong

| Step | Check before | Let through |
| --- | --- | --- |
| Symbol numbers (`SymbolNumberService`) | `>= CollegeVerified` | Withheld, Rejected |
| Exam centre distribution, its counts and list (`ExamCenterDistributionService`) | `>= CollegeVerified` | Withheld, Rejected |
| Admit cards, single and bulk (`AdmitCardService`, `AdmitCardsController.Generate`) | `>= CollegeVerified` | Withheld, Rejected |
| Attendance sheet (`AttendanceSheetService`) | `>= CollegeVerified` | Withheld, Rejected |
| Subject triplicate (`SubjectTriplicateService`) | `>= CollegeVerified` | Withheld, Rejected |
| Saving theory, practical and internal marks (`TheoryMarksService`, `PracticalMarksService`, `CollegeAdminMarksService`) | `>= CollegeVerified` | Withheld, Rejected |
| Publishing results (`PublishResultsService`) | none | every active form: no status, Pending, Withheld, Rejected |
| "Registered" count on the exam schedule page (`ExamScheduleService`) | `>= CollegeVerified` | Withheld, Rejected |

So a rejected student could get a symbol number, an exam centre and an admit card, appear on the attendance sheet, have marks saved, and have a result published. The marks-entry grids already left out Withheld and Rejected forms, but the save took marks for any form id posted to it.

## What changed

- **New `RegistrationStatusRules`** (`FWU.Exam.Management.Domain/Constants/RegistrationStatusRules.cs`). A form is *cleared* when it is CollegeVerified, AdminVerified or Registered. The rule has three forms that agree with each other: `IsCleared(status)` for code, `Cleared` as an expression for database queries, and `ClearedStatuses` as a list.
- **Every step in the table** now uses `Cleared` or `IsCleared` instead of comparing statuses. The admit card error now says the form "has not been approved by the college, or it is withheld or rejected".
- **Publishing** publishes cleared forms only. Publishing already deletes every result record for the schedule and college and writes them again, so publishing again also removes a result that was published earlier for a form that is not cleared.
- **The publish preview** says how many forms are left out and why: "N exam forms are not included because they are awaiting college approval, withheld or rejected. Their results are not published, and publishing removes any result published for them before." (`PublishResultsPreviewDto.NotClearedCount`.)

Not changed: the marks-entry *grids*. They still list Pending forms (see below).

## Why this way

- **A list, not a comparison.** The statuses are not ordered by how far a form has got: Withheld and Rejected are numbered after Registered. Any `>=` on them is a trap, so the rule names the allowed statuses.
- **One place.** Eleven checks in nine files said the same thing in different ways. A change to the rule, for example if Withheld should be allowed to sit the exam, is now one edit.
- **A plain predicate in SQL.** `Cleared` compares with constants, so SQL Server gets a predicate on the status column instead of a list parameter. `ExamRegistrations` has about 395,000 rows in production.
- **Pending forms in the marks grids are kept on purpose.** Existing tests (`GetStudents_OnPartialSchedule_IncludesPendingRegistrationsWithPinnedRows` in the theory, practical and internal marks tests) say: "A re-exam form stays Pending until the college verifies it, but the student already holds a pinned marks row and must appear in the list." I first narrowed the grids as well, those tests failed, and I put the grids back as they were.
- **Saving keeps its old handling of Pending.** The old save check, `>= CollegeVerified`, already skipped Pending forms, so the new rule changes nothing for them; it only stops Withheld and Rejected.
- **Republishing removes results for forms that are not cleared.** Keeping them would leave a published result for a rejected form, which is the problem being fixed. The preview warns before it happens.

## How it was checked

`RegistrationStatusRulesTests`, 12 cases:

- `IsCleared_AndTheQueryForm_AgreeOnEveryStatus`, for status 0 and each of the six statuses: `IsCleared`, the compiled `Cleared` expression and `ClearedStatuses` give the same answer.
- `SymbolNumbers_GoOnlyToClearedForms`: one form in each status; symbol numbers go to the three cleared forms only.
- `TheoryMarks_AreNotSavedForAWithheldOrRejectedForm`, for Withheld and for Rejected: marks posted for that form are not stored, while marks for a verified form in the same post are.
- `PublishPreview_ListsOnlyTheClearedForm_AndCountsTheOthers`: a cleared form and a pending, a withheld and a rejected form; the preview lists one student and counts three left out.
- `Publish_WritesOnlyTheClearedForm_AndRemovesAnOlderRecordForARejectedOne`.

With the old checks put back in `SymbolNumberService` and `TheoryMarksService` for one run, the symbol-number test and both marks tests fail; with the fix they pass.

The full suite has 606 tests; 603 pass, and the other 3 are the known `StudentDashboardServiceTests` failures marked `KnownFailure` (H19).

Not covered by a test: centre distribution, admit cards, attendance sheet, subject triplicate, the practical and internal marks saves, and the schedule page count. Each uses the same rule, and the rule itself is tested. The publish preview's new notice was not seen in a browser.

In the local development database, all 230,531 older exam forms are Registered and all have a published result; only 35 newer forms are Pending or CollegeVerified. So this change would remove no published result there.

## Deploying it

- No database change and no settings.
- **Check production first.** This query counts active exam forms by status, with how many have a symbol number and a published result. Forms with status 0, 1, 5 or 6 lose their published result when their schedule and college are published again, and from now on get no symbol number, admit card or marks.

```sql
SELECT x.Status, COUNT(*) AS Forms, SUM(x.Published) AS WithPublishedResult, SUM(x.HasSymbol) AS WithSymbolNumber
FROM (
  SELECT er.Status,
         CASE WHEN rr.Id IS NOT NULL THEN 1 ELSE 0 END AS Published,
         CASE WHEN ISNULL(er.SymbolNumber, '') <> '' THEN 1 ELSE 0 END AS HasSymbol
  FROM ExamRegistrations er
  OUTER APPLY (SELECT TOP 1 r.Id FROM ResultRecords r
               WHERE r.ExamScheduleId = er.ExamScheduleId
                 AND r.CollegeId = er.CollegeId
                 AND r.SymbolNumber = er.SymbolNumber) rr
  WHERE er.IsActive = 1
) x
GROUP BY x.Status
ORDER BY x.Status;
```

- **Production, checked 3 December 2026** (counts from the later of two runs that day): no form is Withheld (5) or Rejected (6). Forms with status 0 (52,420) and Pending (86,588) have no symbol number. CollegeVerified forms (110,649, of which 654 have a symbol number), AdminVerified (2) and Registered (145,155, of which 126,870 have a result matching their symbol number) are all cleared. So this change takes no form out of the current exam cycle, and no result that matches its form by symbol number belongs to a form that is not cleared.
- **Forms with grades that are not cleared:** 2,049 with status 0 and 2,021 Pending. Publishing now leaves them out; before, it published them. The query above cannot show whether any of them already holds a published result, because it matches on symbol number and they have none. If one does, publishing its schedule and college again removes it. Publishing in fact replaces every result of the schedule and college, and all of production's results came from outside the app (checked 3 December 2026 for R9), so no exam that already has results should be published again until R10 is settled.
- What users will notice:
  - Withheld and rejected students no longer get symbol numbers, an exam centre or admit cards, and are not on the attendance sheet or subject triplicate.
  - Marks typed for them are not saved. Their rows do not appear in the marks grids anyway.
  - The publish preview leaves out pending, withheld and rejected forms and says how many.
  - The "Registered" count on the exam schedule page no longer counts withheld and rejected forms.
- Symbol numbers, admit cards and centres already given to withheld or rejected forms stay where they are. This change stops new ones; it does not take back old ones.

## Left open

- **What "Withheld" means needs confirming.** Nothing in the workflow sets it; an administrator can only set it by editing a form. This change treats it as "not allowed to sit", like the marks grids already did. If it means "sits the exam but the result is held back", withheld forms should get symbol numbers and admit cards but not a published result. Changing that is one line in `RegistrationStatusRules` plus a separate check in publishing.
- **Pending re-exam forms appear in the marks grids, but their marks are not saved.** The save skips them without saying so (before this change as well as after). Decide whether marks may be entered before the college verifies a re-exam form; if not, the grid should say so; if so, the save must accept them.
- Other status checks were left alone because they answer different questions:
  - The student profile lock (`StudentDashboardService`) counts Withheld as a verified form.
  - Semester promotion (`SemesterEnrollmentService`) counts any form that is not Rejected as "submitted", Withheld included. Promotion is broken anyway (H11).
  - The Excel import and subject-assignment paths in `CollegeAdminMarksService` accept only `Registered`, a status no workflow sets. Those methods have no callers.
- Already-issued symbol numbers, centres and admit cards for withheld or rejected forms are not removed.
