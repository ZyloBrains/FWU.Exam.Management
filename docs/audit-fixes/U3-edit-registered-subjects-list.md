# U3 · Edit Registered Subjects lists every subject the student can take

On Student Forms, "Edit Registered Subjects" did not show all the subjects. For the BE Civil 8th semester form of BINOD KUMAR BOHARA (EEO, schedule 11826, academic year 2022), the box opened on "GE481 RS and GIS Application to Engineering" repeated fourteen times. It could not be scrolled, so the rest of the subjects and the Save button were out of reach. Now the box lists the 12 subjects the student could choose from when applying, and the list scrolls inside the box.

Reported by the user on 4 December 2026.

## What was wrong

- **The list included old and switched-off subjects.** `ExamRegistrationService.GetEditableSubjectsAsync` listed, for a regular form, every offering of the program's semester that belongs to the schedule year's curriculum version, plus every unversioned offering. It did not check `IsActive`. For that form this was 176 rows:
  - the 20 subjects of curriculum version 20 ("BE Civil 2014"), 8 of them switched off;
  - 156 old unversioned offerings, which are 13 copies of each of 12 subjects (144 of them switched off).

  Sorted by display order, the first 14 rows were all GE481.
- **The box could not scroll.** The modal is limited to 90% of the screen height, but its form was a plain block that could not shrink. The subject list therefore overflowed the box instead of scrolling inside it. The modal is `position: fixed`, so the overflow was out of reach. In headless Edge with 30 rows on a 720px-high window, Save sat at y = 1466.
- **Not like the student's list.** When the student applies, `StudentDashboardService.GetSubjectOfferingsForScheduleAsync` offers only active offerings of the resolved curriculum version, and uses the unversioned ones only when that version has none. The edit box did neither, so the office saw a different list from the one the student chose from.

## What changed

- **`GetEditableSubjectsAsync`** builds the list with a new helper, `PickEditableOfferings`, for both regular and re-exam forms:
  - The candidate curriculum versions are unchanged. Regular forms use the schedule year's version, then unversioned. Re-exam forms use the student's batch version, then unversioned, then the schedule year's version.
  - The form keeps the version it already uses: the first candidate that holds one of its registered subjects. If none does, the first candidate with active subjects is used. Re-exam forms already worked this way. Regular forms now do too.
  - Only **active** subjects of that version are listed.
  - A subject the form is already registered for always stays in the list, ticked, even if it has been switched off since. Unticking it is then a choice the office makes, and saving never removes a subject the office could not see.
- **`_StudentFormSubjectsEdit.cshtml`:** the form fills the box (`flex flex-col flex-1 overflow-hidden`) and only the subject list scrolls (`overflow-y-auto flex-1`). The header and the Save and Cancel buttons stay in view.
- **Not changed:** saving (`UpdateRegistrationSubjectsAsync`), its checks, and the carry-forward of marks on re-exam forms.

## Why this way

- **The same list as the student's.** The office corrects what the student chose, so it should see what the student could choose from. Switched-off offerings and old copies are not choices.
- **Keep registered subjects visible.** Hiding a registered subject would untick it without anyone noticing, and saving would then deactivate its result row.
- **No stylesheet rebuild.** The usual fix needs the `min-h-0` class, which the committed `tailwind.css` does not have. `overflow-hidden` has the same effect on a flex item, since an item whose overflow is not `visible` can shrink below its content, and the class is already in the file.

## How it was checked

- **Tests:** there are three new tests in `ExamRegistrationServiceTests`, built on a regular form shaped like the reported one: version subjects (one switched off) next to switched-off unversioned copies.
  - `GetEditableSubjectsAsync_RegularForm_ListsActiveSubjectsOfResolvedVersionOnly`: only the version's active subjects are listed.
  - `..._KeepsRegisteredSubjectThatWasDeactivated`: a registered, switched-off subject is still listed and ticked.
  - `..._StaysOnUnversionedList_WhenFormUsesIt`: a form registered on unversioned subjects keeps that list, without the switched-off copies.

  All three fail on `develop` and pass with the fix. The existing tests for this method, including the cross-cohort re-exam ones, pass unchanged. In the full Infrastructure suite 633 pass, and the 3 that fail are the known `StudentDashboardServiceTests` (H19), which also fail on `develop`.
- **The reported form, read-only against the local database:** form 959256 resolves to curriculum version 20. With the fix, the list is version 20's 12 active subjects, and the 11 the student paid for are ticked; CE483 is the unticked one. These are the same 12 the apply page offers.
- **Layout, in headless Edge:** the modal markup was rendered before and after the fix with the committed `tailwind.css`, 30 rows, at 1280×720. Before, the rows ran off the bottom and Save was out of reach. After, the list scrolls inside the box and Save stays visible.
- **Not checked:** the page was not opened in the running app, because that needs a signed-in EEO session on a real form.

## Deploying it

- Code only: no database change, no setting, no script. Saving is unchanged, so nothing is written differently.
- What users notice: the edit box is shorter and has no repeated subjects. Offerings switched off under Subject Offerings no longer appear, unless the form is already registered for them.

## Left open

- **Old unversioned offerings in EEO data.** BE Civil semester 8 still has 156 unversioned offerings next to curriculum version 20. They no longer reach this box, but any screen that lists offerings without checking `IsActive` would still show them. Cleaning them up is a data change for the office to decide.
- **Saving does not require an active subject.** `UpdateRegistrationSubjectsAsync` accepts any offering of the program, semester and version, switched off or not. The box no longer offers switched-off subjects, so only a hand-made request could add one.
