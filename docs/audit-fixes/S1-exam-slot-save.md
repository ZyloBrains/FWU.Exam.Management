# S1 · Subject exam dates can be saved on an exam schedule

On an exam schedule's Details page, the subject timetable ("Save All Subjects") could not be used. The Exam Center and Batch dropdowns were always empty, and every save that had a date failed with a null reference. Now both dropdowns are filled: the centers come from the schedule, the batches from its academic year. Saving adds or updates each subject's exam date, center, times and remarks.

Found in the review of exam schedules and exam form approval on 8 December 2026.

## What was wrong

- **Saving crashed.** `ExamScheduleService.SaveExamSlotsAsync` loaded the schedule with `FindAsync`, then read `schedule.SemesterInstance!.SemesterId` and `.AcademicYearId`. `FindAsync` loads no navigation properties and the app has no lazy loading, so `SemesterInstance` was null. Every save threw: EF reports "An exception was thrown while attempting to evaluate a LINQ query parameter expression", with a `NullReferenceException` inside. This has been the case since 21 August 2026 (merge `5769d257`).
- **The dropdowns were empty.** Since `d79122cf` (17 August 2026), `ExamSchedulesController.Details` has put `SelectList` objects in `ViewBag.ExamCenters` and `ViewBag.Batches`. `Details.cshtml` reads them `as List<SelectListItem>`. A `SelectList` is not a `List`, so the cast gave null and the view fell back to an empty list. Before that commit the controller passed lists.
- **Together, the page did nothing.** A new subject slot needs both a center and a batch, so none could be added. Any save with a date crashed before reaching that check anyway. The local database has no exam slots at all.
- **Why the tests did not catch it.** The test helper seeds through the same context the service uses. The seeded semester instance was still tracked, so EF attached it to the schedule, and a missing `Include` went unseen. There was no test for `SaveExamSlotsAsync` either.

## What changed

- **`SaveExamSlotsAsync`** loads the schedule with `Include(e => e.SemesterInstance)`. If the schedule has no semester instance, it returns an error message instead of crashing. Everything after that is unchanged.
- **`ExamSchedulesController.Details`** passes `List<SelectListItem>` again, which is what the view reads.
- **Not changed:** the view, the date checks (an exam date must fall between the schedule's Start Date and End Date), and which subjects the page lists.

## Why this way

- **`Include` rather than another query.** The method needs two values from the semester instance, and one join gets both. The semester number is still looked up with the same `Semesters` query as before. `GetExamScheduleDetailsAsync` uses that query too, so the subjects accepted on save stay the subjects shown on the page.
- **Fix the controller, not the view.** The view is the only reader of these two values and was written for lists. Restoring lists leaves the page itself untouched.

## How it was checked

- **Tests:** the new `ExamScheduleSlotTests` has five tests. Each one clears the change tracker before acting, because a web request starts with an empty context.
  - `SaveExamSlotsAsync_AddsSlot_WhenScheduleIsNotYetLoaded`: the slot is stored with the posted center, batch, date, times, remarks and tenant.
  - `SaveExamSlotsAsync_UpdatesExistingSlot_WhenScheduleIsNotYetLoaded`: a new date is saved. A center and batch left at "-- Select --" keep the stored values, and missing times fall back to the schedule's.
  - `SaveExamSlotsAsync_RejectsDateAfterScheduleEnd_AndSavesNothing`
  - `SaveExamSlotsAsync_ReturnsError_WhenScheduleDoesNotExist`
  - `Details_FillsExamCenterAndBatchDropdowns`: both ViewBag values are lists holding the schedule's center and the year's batch.

  On `develop`, four of the five fail: three with the null reference, and the dropdown test on the type. All five pass with the fix. The "does not exist" test passes on both, as it should. In the full Infrastructure suite 764 pass. The 3 that fail are the known `StudentDashboardServiceTests` (H19), which also fail on `develop`.
- **Live check:** the app was run from this branch against a throwaway copy of the local database. The copy was restored from a copy-only backup and dropped afterwards. In the copy only, one exam center was added to schedule 11828 ("UG Sixth Test Semester 2026", EEO), and a password was set for the SuperAdmin. Signed in as SuperAdmin, on that schedule's Details page:
  - The batch dropdown lists "2023", the center dropdown lists the new center, and the page shows 7 subjects.
  - Saving one subject's date, center and times shows "Exam subjects saved: 1 added, 0 updated." The row then shows its center and date, plus the remove button.
  - Changing the date and saving again shows "0 added, 1 updated."
  - The remove button shows "Subject removed from exam schedule.", and no slot is left.
  - The app log has no errors.
- **Not checked:** the page as a faculty admin. The save goes through the same code for every role with `examschedules.edit`.

## Deploying it

- Code only: no database change, no setting, no script. Nothing stored changes at deploy. Slots are written only when someone saves a timetable.
- What users notice:
  - The Exam Center and Batch dropdowns have choices, and "Save All Subjects" works.
  - A schedule's center list stays empty until exam centers are created for that schedule on the Exam Centers page, as before.
  - Once a subject has a slot, it counts as in use: deleting that subject offering, or the curriculum version it belongs to, now meets the existing "in use" checks. Until now those checks never found a slot.

## Left open

- **Exam dates must fall inside the form-filling window.** The save check and the date picker both limit exam dates to the schedule's Start Date and End Date. Students see those same dates as the window for filling exam forms (`StudentDashboardService`). So an exam held after the form deadline cannot be entered. Splitting the schedule into form dates and exam dates is a separate change, and it needs a migration.
- **Error messages name the subject by its internal offering id**, for example "Subject '20221' exam date … is after the schedule end date", not by its code.
- **The timetable is shown only on this page.** Admit cards and student pages do not read exam slots.
