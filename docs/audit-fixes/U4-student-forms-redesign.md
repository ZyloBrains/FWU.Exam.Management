# U4 · Student Exam Forms: find the waiting forms, review each in a drawer, approve without reloading

Student Exam Forms (`/Exams/ExamRegistrations/StudentForms`) is where an exam office or a college checks the forms students submitted and approves or rejects them. The page is redesigned around that job. Under the search bar, "Forms waiting for approval" lists the exams that have forms waiting. Below it are the forms themselves: on opening, every form waiting for approval, latest application first. Status tabs switch between pending, approved and the rest. Each form opens in a drawer beside the list, and Approve, "Approve & next" and Reject work there without reloading the page.

Asked for by the user on 4 December 2026 ("redesign the page ... easier for UI and UX"). On 5 December the user described the page they want: the exam schedules with pending forms to choose from, the academic year and level filters, and below them, listed latest first, the students to approve or reject. They pointed at the "Forms waiting for approval" card of the first version as the way to show the exams.

## What was wrong

- **Nothing to start from.** Until an academic year, a level and an exam were chosen, the page showed only "Search to view exam forms". The Pending Approval card listed the exams with pending forms, but its entries were not links.
- **Numbers that did not match.** Total Forms counted the chosen exam. Pending Approval, Payment Confirmed and Admit Cards Generated counted every form the user can see. Payment Confirmed and Admit Cards Generated also showed 0 whenever the chosen exam had no forms.
- **No way to see only the forms still to do.** The list could not be narrowed by status.
- **Search missed names.** It looked at roll number, remarks and registration number, not the student's name.
- **Two buttons for one panel.** Each row had an edit icon and an eye icon. Both opened the same panel, one with the actions and one without.
- **Approving lost the reviewer's place.** The panel opened above the list and pushed it down. Approve posted the whole page, so after each approval the page reloaded, the panel closed, and the reviewer had to find the next student again.
- **Reject asked twice and cut the reason silently.** The reason dialog was followed by a browser confirm box, and the server cut reasons at 150 characters without saying so.
- **Approve for users who may not approve.** The button showed for anyone who could open the page. The action then refused them.
- **Edit Subjects had no name in its title.** `GetEditableSubjectsAsync` never filled the student's name or registration number, so the title read "N/A · -".

## What changed

**The page** (`StudentForms.cshtml`, script `wwwroot/js/student-forms.js`):
- **Exam and search on one row.** Choosing an exam loads its forms, as before. Search now also matches the student's name (first name, last name, or the name on the voucher).
- **"Forms waiting for approval",** under the search bar, lists each exam with forms waiting, with its level, academic year and count, and the total.
  - A click opens that exam's pending forms.
  - The card stays while an exam is chosen, with that exam marked "Showing".
  - The counts follow the page: approving or rejecting a pending form lowers its exam's count and the total, and an exam with none left leaves the card.
- **Below it, the students to approve or reject.** The page opens on the Pending tab with every form waiting for approval, from all exams, with an Exam column.
  - Choosing an exam also opens on its Pending tab.
  - A search opens on All, because a student looked up by name may already be approved.
  - A tab the user picks wins, and every link keeps it. The All tab is `status=all`, so it is never taken for the default.
- **Latest applications first.** The list is sorted by the application date, newest first, and an Applied column shows the date and how long ago (marked as the order). It used to be sorted by record id, which puts a student who applied again after a rejection among the oldest forms: applying again reuses the form and only stamps a new date.
- **Status tabs.** All, Pending, Approved and Rejected always; Admin verified, Registered and Withheld only when some form has them. Each tab shows its count for the chosen exam and search. Beside the tabs: payment confirmed (x of n) and admit cards, for the same forms.
- **One row per student**, showing name and registration number, college, program and semester, payment, status and when the form was applied for. The whole row opens the form, by click or by Enter. The College column is hidden for a college admin, who only ever sees one college. An Exam column appears when the search spans exams.
- **Paging:** page numbers, and 25, 50 or 100 rows.
- **Narrow screens** get one card per student instead of the table.

**The review drawer** (`_StudentFormReview.cshtml`):
- **Header:** the student's photo, name, status, registration number and college, "3 of 25 on this page", previous and next buttons, and close.
- **A checklist** of what to look at: payment (with the amount), photo, signature, and the number of subjects (with whether an admit card exists). Missing items are red or amber.
- **The form's state:** waiting for approval; approved by whom and when; or rejected, with the reason.
- **Then:** the details, the subjects (with Edit Subjects, unchanged), and the photo and signature, which open at full size.
- **Footer:** Reject, Approve, and "Approve & next", which opens the next pending form on the page.
  - Approve and Reject are shown only to users who may approve (`examregistration.verify`), and only while the form allows them.
  - Reject is hidden once an admit card exists, because the server refuses it then.
- **Keys:** Left and Right arrows move between forms, and Esc closes the top-most dialog. Tab stays inside the open dialog, and closing returns focus to the row.
- **Toasts move** while the drawer is open, so they never cover its buttons: bottom-left on wide screens, below the drawer's header otherwise.

**Approve and reject without reloading:**
- `Verify` answers with JSON when the page calls it from the drawer. Posted as a normal form, it still redirects as before.
- The row's status and the tab counts update in place.
- Approve has no confirm box: opening the form and pressing Approve is the confirmation.
- **The Reject dialog:**
  - five common reasons to tick into the text;
  - a 150-character limit with a counter;
  - no second confirm box.

**Server:**
- `GetStudentExamFormsAsync` takes a status.
  - It returns the per-status counts and the page actually shown, moved back to the last page when the one asked for no longer exists.
  - Payment and admit-card counts now describe the chosen exam and search instead of everything in scope.
  - Search matches names.
  - It sorts by application date, newest first, then by id.
  - With the list it returns the exams with pending forms, each with its id, academic year and level, so the card can link to them. They used to be grouped by exam name only.
  - Each form carries its academic year and its exam's level (`ExamFormAdminDto.AcademicYearId`, `LevelId`), the same key the pending counts use, so the page knows which exam's count to lower after an approval.
- `StudentFormsPageViewModel.ResolveStatus` decides the tab from the `status` query parameter: "all", a status, or, when none is given, Pending (All when a search is typed).
- The page always loads its list. Before, it loaded every form the user can see and then hid them until an exam was chosen.
- `ExamFormAdminDto.Remarks` carries the rejection reason to the drawer.
- `GetEditableSubjectsAsync` fills the student's name and registration number.
- The controller checks permissions with the same policy `[RequirePermission]` uses. A super admin therefore sees Approve and Reject, which the role already allowed. The two constructor dependencies it no longer needed are removed.

## Why this way

- **Open on the work to do.** Approving forms is what the page is for. Opening on the pending forms, latest first, saves choosing a year, a level and an exam; the card narrows the list to one exam in a click, and the counts change with each approval so the card never disagrees with the tabs.
- **A drawer, not a separate page or a panel above the list.** The list stays where it was, with the open row marked, so the reviewer never loses their place. Previous and next make going through a class one keystroke per student.
- **"Approve & next", not bulk approval.** Offices check each student's form (photo, signature, subjects) before approving. Approve & next makes that fast without approving forms nobody opened. Bulk approval is a policy decision, so it is listed under Left open.
- **Tab counts before the status is applied.** All, Pending and Approved then add up for the chosen exam, and switching tabs does not change the numbers.
- **The Pending tab and paging.** Approved forms leave the Pending tab on the server, so "page 2" after clearing page 1 would skip forms. When a page has no pending forms left, the page therefore offers "Show the next pending forms", which reloads page 1 of the tab.
- **No bulk SQL or new tables.** Everything reuses the existing approve, reject and subject-edit actions. Only the read side gained counts and links.

## How it was checked

- **Tests:** nine new tests in `ExamRegistrationServiceTests`, one of them with ten cases. They cover:
  - the status narrowing the list while the tabs count every status, and each form carrying its exam's pending key;
  - the latest application first, even when it belongs to an older form applied for again;
  - finding a student by first name, last name or voucher name (with spaces around it);
  - payment counts following the chosen exam;
  - a page past the last one showing the last page;
  - the pending forms of every exam, with each exam's id, year and level for the card;
  - which tab the page opens on (Pending; All for a search; "all" and named tabs kept; unknown values ignored);
  - the drawer getting the rejection reason;
  - Edit Subjects naming the student.

  In the full Infrastructure suite 648 of 651 pass. The 3 that fail are the known `StudentDashboardServiceTests` (H19), which also fail on `develop`.
- **In a real browser, on a copy of a local database:** headless Edge, driven through its DevTools protocol, ran two passes with no script error: 35 checks on the first version, and 13 on the page as it is now. Each time the app ran from this branch against a throwaway database restored from a copy-only backup of the local development database; the copy was dropped afterwards. Approvals and rejections were made only in the copy. The checks cover:
  - **Opening the page,** as the EEO exam office with 13 forms waiting in one exam and 1 in another:
    - "Forms waiting for approval" sits between the search bar and the list, with both exams, and its total matches the Pending tab;
    - below it, all 14 pending forms, latest application first, each showing when it was applied; the table fits without sideways scrolling;
    - after an approval the exam shows 12 and the total 13, and an exam whose last pending form is approved leaves the card;
    - an exam in the card opens its pending forms, and the card stays with that exam marked "Showing";
    - a reload shows the same counts as the page did.
  - **As the EEO exam office** (faculty admin), at 1440×900:
    - an exam's list opens on its Pending tab, with the exam selected in the drop-downs;
    - a row opens its form, focus moves into the drawer, and the arrow keys and Esc work;
    - Approve & next approves the form, opens the next pending one, and moves the counts by one;
    - Reject with a common reason marks the row Rejected and shows the reason in the drawer;
    - Edit Subjects opens over the drawer with the student named, and Esc closes only it;
    - search by name finds the student and shows the Exam column;
    - toasts stay clear of the drawer's buttons at 1440 and 900 pixels wide, and return to the top-right when it closes.
  - **At 390 pixels wide:** cards replace the table, and the drawer fills the screen.
  - **As a college admin:** only their college's forms are listed, without a College column.
- **Not checked:** the page as a super admin, and an exam with more than one page of pending forms (the "Show the next pending forms" banner was checked only through the code path).

## Deploying it

- No database change, setting or script.
- `wwwroot/css/tailwind.css` is rebuilt for the new classes. The deploy rebuilds it anyway.
- What users notice:
  - the page opens on the forms waiting for approval, latest first, under a card of the exams that have them;
  - the new layout;
  - approving no longer reloads the page;
  - Approve has no "Are you sure?" box;
  - Reject no longer asks a second time;
  - a super admin now sees Approve and Reject.

## Left open

- **Bulk approval.** Approving many forms at once is not built. Whether an office may approve forms without opening each one is a decision for the exam offices.
- **Opening the page counts across every exam.** With nothing chosen, the tab counts and the payment and admit-card numbers cover every form the user can see. The old page did the same work on every load. On a very large tenant this is the first place to look if the page becomes slow.
- **Undoing an approval.** As before, an approved form can only be rejected (the student then applies again). It cannot be put back to Pending.
- **Merging with U3.** U3 (`fix/edit-registered-subjects-list`, now merged into `develop`) also changes `GetEditableSubjectsAsync` and `_StudentFormSubjectsEdit.cshtml`. The edits are in different parts of the method and should merge cleanly. The README rows will conflict in a trivial way, and `tailwind.css` should be rebuilt after merging rather than merged by hand.
