# UX and UI audit: FWU Examination Management System

| | |
|---|---|
| Date | 2026-12-11 |
| Code reviewed | `develop` at `0b5abbae` |
| Scope | All 446 Razor views (about 67,400 lines), the shared shell, the menu definition, and the controllers and services behind the screens where a finding depended on them |
| Standard | WCAG 2.1 AA, Nielsen's ten heuristics, common enterprise list and form conventions |
| Out of scope | New features, changes to business rules, security and data-integrity defects already tracked in `AUDIT-REMAINING-WORK.md` (cross-referenced by id where they touch the interface) |

## How to read this report

**Method.** This is a static review of the code. The application was not run, so nothing here was observed in a browser or with a screen reader. Every finding is one of two kinds:

- **Verified in code**: the markup, script or controller line was read and the behaviour follows from it.
- **Browser check**: the code strongly suggests the behaviour, but the rendered result has to be confirmed. These are marked *(browser check)*.

Contrast ratios were computed from the Tailwind v4 colour values in the compiled stylesheet. Click counts were derived from the markup and the redirect targets in the controllers.

**Roles.** The system has four built-in roles (SuperAdmin, FacultyAdmin, CollegeAdmin, Student) plus custom roles. The personas in the brief map onto them as follows: Faculty Member, Department Staff and Examination Staff are FacultyAdmin or CollegeAdmin accounts, or custom roles; University Administrator is FacultyAdmin; System Administrator is SuperAdmin. Menu sizes quoted per role come from the seeded permission map; production grants may differ.

**Constraints respected.** Recommendations change presentation, wording, layout, feedback and navigation only. Where a finding touches a rule or needs a small server change to fix properly, the recommendation is limited to making the current behaviour visible, and the item is listed in [Appendix E](#appendix-e-findings-that-touch-logic) for the owners to decide.

**Conventions.**

- Severity: **Critical** (wrong money, wrong records or lost work for many users, or a public task that cannot be completed), **High** (frequent task blocked, slowed badly or likely to go wrong), **Medium** (friction, inconsistency or an accessibility failure with a workaround), **Low** (polish).
- Effort: **S** under 1 day, **M** 1 to 3 days, **L** more than 3 days.
- Finding ids use the prefix `UX-` so they do not collide with the existing C, H, M, L, R, U, I and P ids.
- Paths are relative to `FWU.Exam.Management.Web/` unless they start with another project name.

---

## 1. Executive summary

The system has a sound base: one menu definition drives the sidebar and the Ctrl+K command palette, actions are consistently hidden by permission, most lists have a separate card layout for small screens, status badges carry text as well as colour, and the student portal is built for phones. Several screens are well made and should be the models for the rest (see [Appendix F](#appendix-f-what-works-well-and-should-be-kept)).

The interface was produced by scaffolding about 25 modules from one template and then letting each drift. The result is that the same task behaves differently from screen to screen, and four weaknesses repeat everywhere:

1. **Feedback disappears.** Every server message is a toast that vanishes after 4 to 6 seconds. Batch results, import errors and the reason a delete was blocked cannot be re-read.
2. **Work is lost on error.** Many long forms come back empty or partly empty after a server-side rejection, and the marks entry grid has no way to save without submitting.
3. **Risky actions are one generic click away.** There are 109 browser `confirm()` dialogs; 36 say only "Are you sure you want to delete this record?". None names the record. Payment confirmation, database restore and tenant deletion all use the same pattern.
4. **Steps of one job are separate destinations.** Registration, admission and enrollment are not linked; schedule, forms, symbol numbers, centres and admit cards are not linked. Users re-select the same schedule or re-find the same student several times.

Five findings can cause wrong money or wrong records and should be fixed first:

- Students see **"Pay Now" while their payment is under verification** (`UX-STU-01`). The controller computes the flag that should prevent this; the view never reads it.
- **Marks entry cannot be saved without submitting**, has no leave-page warning, and one click on a subject card wipes typed marks (`UX-MRK-01`).
- **"Confirm Paid" and "Mark Failed" run through browser dialogs** that do not restate student, invoice or amount; Mark Failed has no confirmation step at all (`UX-PAY-01`).
- **Bulk Enroll submits students the user can no longer see**, carried over from earlier filters (`UX-REG-01`).
- The **public entrance application form** calls a script library its layout never loads and has broken step markup (`UX-ENT-01`, `UX-ENT-02`) *(browser check)*.

Accessibility is the weakest dimension. Across 446 views there are 10 `aria-label` attributes, no dialog roles, no table header scopes on 905 header cells, 351 labels not tied to an input, and a default secondary text colour that measures 2.6:1 against white. The system does not meet WCAG 2.1 AA today. Most of the gap closes with a small set of shared components rather than screen-by-screen work.

The recommended order is: a first week of safety and correctness fixes, then about three weeks building shared components (confirmation dialog, persistent messages, pager, sortable header, page header, form field, date input), then the high-volume workflows, then navigation and dashboards. Section 11 has the roadmap.

**Catalogue size:** 185 findings in Appendix A: 5 Critical, 67 High, 90 Medium, 23 Low. 77 are rated S (under a day of work) and a further 38 are rated S to M.

---

## 2. Overall UX score: 4.5 / 10

| What supports the score | What holds it down |
|---|---|
| Core tasks can be completed; permission-aware menus; empty states on most lists | Lost input after server errors on the longest forms |
| Student portal journeys are short (sign-in to admit card: 3 screens, 3 to 4 taps) | High-volume staff work is one record at a time (500 form approvals is about 1,500 clicks and 500 page reloads) |
| Some pre-flight screens show counts before a bulk action (admit card generation, symbol number preview, "Check All Pending") | Feedback is transient; consequences of bulk and destructive actions are not stated |
| | Multi-step jobs are not linked; list filters and page are lost after every save |
| | Controls that look live but cannot work (two Delete buttons, an unsaveable Edit form, seven placeholder reports) |

## 3. Overall UI score: 5.5 / 10

| What supports the score | What holds it down |
|---|---|
| Clean, current visual base (Tailwind cards, consistent list skeleton, Font Awesome icons) | Ten different accent colours for the same "Create New" button; in the setup modules Edit buttons are amber in 8, blue in 9, cyan in 3 |
| Text status badges; consistent spacing inside the scaffolded modules | 49 field labels are raw property names ("PasswordForCreditorPfx", "NoticeContent") |
| | Encoding damage on live screens: a literal "?" as the sort arrow in 18 lists, replacement characters on 8 pages |
| | 219 uses of 8 to 11 px text; twelve heading variants; four page-header patterns; sign-in pages built on a different CSS framework |

## 4. Accessibility score: 2.5 / 10

Not conformant with WCAG 2.1 AA. Failing success criteria found in code:

| Criterion | Evidence |
|---|---|
| 1.3.1 Info and relationships | 0 of 905 `<th>` have `scope`; 0 captions on 140 tables; 351 labels without `for`; headings skip from h1 to h3 |
| 1.4.3 Contrast (minimum) | `text-gray-400` on white 2.60:1 (595 uses in 159 files); `text-gray-300` 1.47:1 (172 uses); white on amber-500 2.15:1 (51 uses); white on teal, green, cyan, emerald and orange 600 between 3.2 and 3.7:1 |
| 1.4.4 Resize text | `user-scalable=no` on Login, Forgot Password and Reset Password |
| 1.4.11 Non-text contrast | Input borders 1.24:1 and 1.41:1 against their backgrounds |
| 2.1.1 Keyboard | Row navigation on `tr onclick`; clickable divs; custom checkbox buttons; file inputs hidden with `class="hidden"` |
| 2.4.1 Bypass blocks | No skip link |
| 2.4.3 Focus order | Collapsed submenu links stay focusable; no focus management in drawers, modals or the palette |
| 3.3.1, 3.3.2 Error identification, labels | 0 `aria-invalid`, 0 `aria-describedby`; 135 of 922 inputs have no programmatic name; errors in the marks grid are colour only |
| 4.1.2 Name, role, value | 10 `aria-label` in 7 files across the whole application; 0 `role="dialog"`; 0 `aria-expanded`; 0 `aria-current`; 91 `javascript:void(0)` anchors |

What is already right: all 52 images have `alt`, toasts use `aria-live` and respect reduced motion, status is never colour-only on badges, and the browser's default focus ring is left in place on almost every control.

## 5. Mobile experience score: 5 / 10

| What supports the score | What holds it down |
|---|---|
| Student portal is card-based with large targets and a sticky total bar on fee payment | Root font size drops to 14 px below 768 px, so `text-xs` (4,803 uses) renders at 10.5 px |
| 55 of 93 table views switch to a card layout on small screens | 31 table views only scroll sideways; 7 have no small-screen handling at all (including Apply Again and Marksheet for students) |
| Off-canvas sidebar; bottom sheet for payment method | Re-exam students get unlabelled Theory and Practical checkboxes on phones |
| | Fixed-height shell with `h-screen` and no `dvh` units: content may be cut by the mobile browser bar *(browser check)* |
| | Public entrance form: five-step header does not shrink; pinch-zoom disabled on sign-in |

## 6. Navigation score: 4.5 / 10

| What supports the score | What holds it down |
|---|---|
| One menu source (`Navigation/AppMenu.cs`) for sidebar and palette, with search aliases | No breadcrumbs on any page; back arrows return to an unfiltered list |
| Sections hidden when the user has no permitted item | SuperAdmin sees 18 sections and about 80 links; FacultyAdmin 14 and about 51 |
| | Section header is two controls: the title opens a landing page that repeats the submenu, a separate 32 px chevron expands it |
| | Hand-written landing pages have drifted from the menu (Results shows 3 of 5 items) |
| | Staff on custom roles land on the Student dashboard |
| | Live screens with no menu entry; menu entries that lead to Access Denied |

---

## 7. Top 20 UX problems

Each entry gives the fields requested in the brief. Related catalogue ids are in brackets.

### 1. Students are invited to pay twice

- **Module:** Student Portal, Exam Forms. **Severity:** Critical. [`UX-STU-01`]
- **Description:** `Areas/Students/Views/StudentDashboard/ExamForms.cshtml:126-132` shows "Pay Now" whenever the form is unpaid. The controller sets `IsPaymentUnderVerification` (line 370, with a comment about double charges) but the view never reads it.
- **Why it affects users:** a student whose gateway callback is pending sees the same button as someone who has not paid, and pays again.
- **Recommended improvement:** replace the button with an amber "Payment under verification. Do not pay again." state that links to Payment History.
- **Effort:** S. **Expected impact:** removes the main cause of duplicate payments and the reconciliation work that follows.

### 2. Marks entry cannot be saved without submitting, and typed marks are easy to lose

- **Module:** Grading and Marks (`Areas/Exams/Views/Shared/_MarksEntryWizard.cshtml`). **Severity:** Critical. [`UX-MRK-01`]
- **Description:** the only save call is `submitSave(true)`. There is no draft button, no autosave and no leave-page warning (`beforeunload` appears nowhere in the application). Clicking a subject card or changing a dropdown resets the grid.
- **Why it affects users:** a teacher entering 100 marks loses all of them to one stray click, a session timeout or a closed tab.
- **Recommended improvement:** expose the existing non-submit save as "Save draft" (the service already distinguishes the two), warn before leaving or switching subject with unsaved marks, and show "Saved at 14:32".
- **Effort:** M. **Expected impact:** removes the largest source of lost work for teaching staff.

### 3. Payment decisions are confirmed in generic browser dialogs

- **Module:** Payments, Payment Reconciliation and Payment History details. **Severity:** Critical. [`UX-PAY-01`, `UX-PAY-02`]
- **Description:** "Confirm Paid" uses `confirm()` then `prompt()`; "Mark Failed" uses only an optional-reason `prompt()`, so OK commits it; "Verify" says only "Verify this payment with the gateway?" although it can create a registration, notify the student or close the payment. None restates student, invoice or amount (`Areas/Payments/Views/PaymentReconciliation/Index.cshtml:270-471`).
- **Why it affects users:** stuck payments appear as several near-identical rows for a student who retried. A wrong-row click cannot be caught by the dialog.
- **Recommended improvement:** one in-page dialog that restates student, invoice, amount, gateway and exam, states the consequence, requires a remark for Confirm Paid and uses a verb-labelled button ("Confirm Rs. 1,500.00 as paid"). Disable buttons while the request runs and update the row in place.
- **Effort:** M. **Expected impact:** fewer wrong manual confirmations; clearer audit trail.

### 4. Bulk Enroll submits students who are no longer on screen

- **Module:** Students, Semester Enrollments, Bulk Enroll. **Severity:** Critical. [`UX-REG-01`]
- **Description:** ticked students are kept in `sessionStorage` (`BatchCreate.cshtml:362`) and re-added as hidden inputs on submit (418-420). The store is cleared only on submit, not when a filter changes. The confirmation says "Enroll the selected students into the selected semester?" with no count and no semester name.
- **Why it affects users:** students picked under one programme are enrolled together with the ones visible now, with no sign on screen.
- **Recommended improvement:** tie the stored selection to the current filter set and clear it on any filter change; show "N selected (M not on this page)" with review and clear; put count, semester and enrollment type in the confirmation.
- **Effort:** S to M. **Expected impact:** prevents wrong enrollments that are slow to find and undo.

### 5. The public entrance application form is structurally broken

- **Module:** Entrance (public, `Areas/Exams/Views/Entrance/ApplyStep.cshtml`). **Severity:** Critical if confirmed *(browser check)*. [`UX-ENT-01` to `UX-ENT-06`]
- **Description:** the page uses `_PaymentLayout`, which does not load Select2, yet the script calls `.select2('destroy')` (line 693), so District and Local Level may never populate. A stray `}` prints in step 1, `#step1` is never closed, College is posted twice, "Previous" hides nothing, and `validateSingleField` is called but not defined. The upload accepts several files but one is saved. A server error returns the applicant to step 1 with address and files lost.
- **Why it affects users:** applicants are anonymous, often on phones, and have already paid when they reach this form.
- **Recommended improvement:** repair the markup, use native selects on this page, make steps really hide and show with focus moved to the step heading, open the step that contains the first error, and state the one-file rule.
- **Effort:** M. **Expected impact:** unblocks the one public-facing data-entry flow.

### 6. Exam forms are approved strictly one at a time

- **Module:** Examination, Student Exam Forms. **Severity:** High. [`UX-EXM-01`]
- **Description:** each approval is review icon, Approve, browser confirm, full page reload. There is no status filter, page size is fixed at 25, and approved rows stay in the list (`StudentForms.cshtml`: 0 checkboxes).
- **Why it affects users:** 500 forms is about 1,500 clicks, 500 reloads and 19 page changes for a college admin.
- **Recommended improvement:** add a Status filter defaulting to Pending, a page-size control, and make Approve keep the panel open and advance to the next pending form. A multi-select "Approve selected (N)" would cut this further but changes how the approval is exercised; see Appendix E.
- **Effort:** M (filter and approve-and-next) or L (multi-select). **Expected impact:** the largest time saving available for college staff.

### 7. Errors vanish and typed data is lost

- **Module:** Cross-cutting. **Severity:** High. [`UX-XC-02`, `UX-XC-03`]
- **Description:** all TempData messages are toasts (4 s, 6 s for errors); `_AlertMessages` renders nothing. 104 of 106 validation summaries are `ModelOnly`. Registration, exam schedule, exam centre, grading scheme, entrance and student profile forms come back with part or all of the input gone after a server error.
- **Why it affects users:** the user cannot re-read what went wrong and must re-enter a long form to try again.
- **Recommended improvement:** a persistent inline message region for errors and batch results (toasts only for simple success); re-render forms with posted values; a full summary at the top with focus on the first error.
- **Effort:** M for the shared parts, L to roll out to every form. **Expected impact:** fewer abandoned or duplicated entries.

### 8. Destructive actions hide behind one unnamed confirmation

- **Module:** Cross-cutting; worst in Backup and Restore, Tenants, Student Registrations, Roles, Centre Distribution. **Severity:** High. [`UX-XC-01`, `UX-ADM-01`, `UX-ADM-02`, `UX-REG-06`, `UX-EXM-09`]
- **Description:** 109 `confirm()` calls in 94 files. Database restore, tenant delete (which also removes the tenant's faculties), registration delete (which also removes guardians, qualifications, vouchers, payment logs and the admission) and "Reset all assignments?" all use it. Better Delete pages with dependency counts exist for 45 modules but 43 are not linked.
- **Why it affects users:** Enter on the default button is enough to destroy data the dialog never described.
- **Recommended improvement:** one accessible confirmation dialog that names the record, lists what goes with it and uses a danger-styled, verb-labelled button. For restore and cascading deletes, require typing the name.
- **Effort:** M for the component, L to roll out. **Expected impact:** prevents the costliest mistakes in the system.

### 9. Assistive technology and keyboard users cannot operate most screens

- **Module:** Cross-cutting. **Severity:** High. [`UX-A11Y-01` to `UX-A11Y-06`]
- **Description:** see section 4. Icon-only actions rely on `title`, back arrows have no name, modals are plain divs, tables have no header semantics, rows navigate on click only.
- **Why it affects users:** screen-reader users hear "link, link, link" on every row; keyboard users cannot reach row navigation, custom checkboxes or hidden file inputs; low-vision users cannot read hint text.
- **Recommended improvement:** fix in the shared components (icon button, table header, modal, form field, colour tokens) so that every screen inherits it.
- **Effort:** L overall; most of the gain comes from the shared components, which are M each. **Expected impact:** moves the system most of the way to WCAG 2.1 AA.

### 10. The marks grid invites wrong marks and reports success when marks were not saved

- **Module:** Grading and Marks. **Severity:** High. [`UX-MRK-02` to `UX-MRK-08`]
- **Description:** inputs are `type="number"`, so arrow keys and the mouse wheel change the value; focus jumps after two characters (existing item R3), so 100 or 7.5 cannot be typed straight through; only "over full marks" is validated, negative values pass; clearing a cell does not clear the saved mark; students whose forms are not verified are shown but skipped; the success toast counts rows, not marks; Submit flags every row including blanks and locks nothing (existing item R4), with a confirmation that states no counts.
- **Why it affects users:** a teacher cannot trust that what is on screen is what was stored.
- **Recommended improvement:** text inputs with `inputmode="decimal"`, arrow keys moving between rows, no auto-advance, range validation with a jump-to-error link, a summary that says "92 saved, 3 blank, 5 skipped (form not verified)", and a confirmation that states those counts.
- **Effort:** M. **Expected impact:** fewer mark corrections after publication.

### 11. Multi-step jobs are not connected

- **Module:** Examination pipeline; Students pipeline. **Severity:** High. [`UX-EXM-02`, `UX-REG-09`]
- **Description:** schedule, forms, symbol numbers, centre distribution and admit cards are five menu pages; the schedule is selected four times in about 24 clicks, and existing cross-links point to the wrong page or drop the schedule. Registration, admission and enrollment are three unlinked screens; 13 fields are typed twice and the student is searched for three times.
- **Why it affects users:** the user must know the order and carry the context in their head.
- **Recommended improvement:** carry the schedule id on every cross-link and add a step strip on Schedule Details; add "Admit this student" on Registration Details and "Enroll in semester" on Admission Details using the prefill the admission form already supports.
- **Effort:** M each. **Expected impact:** shorter runs and fewer wrong-schedule mistakes.

### 12. Dashboards show inventory counts, and some staff get the wrong one

- **Module:** Dashboard. **Severity:** High. [`UX-DSH-01`, `UX-DSH-02`, `UX-NAV-04`]
- **Description:** admin dashboards list counts of faculties, users, roles and so on in cards that are not links. The college admin dashboard has no link to the approval queue. The SuperAdmin "System Status" card ("Backup System: Up to date") is static markup. Any user whose first role is not one of the four built-in ones gets the Student dashboard.
- **Why it affects users:** the first screen after sign-in tells nobody what needs doing, and gives false assurance about backups.
- **Recommended improvement:** make each card a link to its list, add shortcuts to existing queues by permission, remove the static status card, and choose the dashboard by role precedence with a neutral staff landing built from the permitted menu.
- **Effort:** M. **Expected impact:** every sign-in starts one step closer to the task.

### 13. Seven of nine reports produce nothing

- **Module:** Reports. **Severity:** High. [`UX-RPT-01`]
- **Description:** College Payments, Subject Count, Summary, Tabulation Triplicate, Program Wise Student, Marks Foil and Bank Voucher List only refill their dropdowns; "Generate Report" reloads the same prompt (`Areas/Reports/Controllers/ReportsController.cs`).
- **Why it affects users:** staff retry filters, assuming they chose wrongly.
- **Recommended improvement:** hide these from the menu and landing page, or show them as disabled "Not available yet" tiles with no Generate button.
- **Effort:** S. **Expected impact:** removes a recurring dead end.

### 14. Export labels do not match what is exported

- **Module:** Cross-cutting lists. **Severity:** High. [`UX-XC-08`]
- **Description:** Admissions and Enrollments say "(All)" but export page 1 at 10 rows; Colleges says "(Current Page)" but exports everything; Registration Excel ignores all filters and writes raw id columns; Admit Cards and Exam Registrations exports drop some active filters; the Exam Schedules CSV has a "Level" header with no matching value, shifting later columns.
- **Why it affects users:** a 10-row file labelled "All" gets forwarded as the full list.
- **Recommended improvement:** one rule: export exactly the filtered set on screen, and say so with the count ("Export 312 filtered records").
- **Effort:** M. **Expected impact:** exports can be trusted.

### 15. Printing happens inside the application shell

- **Module:** Cross-cutting print and "PDF" export. **Severity:** High *(browser check)*. [`UX-SH-01`, `UX-XC-09`]
- **Description:** nine PrintPdf views do not set `Layout = null`, so they render inside the sidebar and header. The shell is `h-screen overflow-hidden` with an inner scroll area and has no print styles, so `window.print()` from a page inside it is likely to print one screen. "Print All" marksheets is affected. The menu item is labelled "PDF" but opens an HTML page in the same tab; seven of those neither print nor offer a way back.
- **Why it affects users:** official documents print with menus around them or cut off.
- **Recommended improvement:** one print layout with header, generated-on line, a screen-only Print and Back bar and repeating table headers; add print rules to the shell; rename the item "Print" and open it in a new tab.
- **Effort:** S for the nine views, M for the shared layout. **Expected impact:** reliable printouts.

### 16. Users lose their place

- **Module:** Navigation. **Severity:** High. [`UX-NAV-01`, `UX-NAV-02`, `UX-NAV-03`, `UX-NAV-08`]
- **Description:** no breadcrumbs anywhere; the sidebar section title and its chevron do different things; every Create, Edit, toggle and delete redirects to page 1 of the unfiltered list; "Back to List" drops filters; two lists keep their state only in script variables.
- **Why it affects users:** working through a filtered batch means re-applying the filter after every record.
- **Recommended improvement:** a page-header partial with breadcrumb and a back link that carries a return URL; make the whole section row a toggle; generate landing pages from the menu definition.
- **Effort:** M. **Expected impact:** large reduction in repeated filtering.

### 17. List controls are unreliable

- **Module:** Cross-cutting lists. **Severity:** Medium. [`UX-XC-05`, `UX-XC-06`, `UX-XC-07`]
- **Description:** the sort direction indicator is a literal "?" in 18 lists; the default sort is never highlighted; sorting is a row of pills detached from the columns; the Rows selector sits inside `if (totalPages > 1)` in 50 of 70 lists and disappears after choosing a large size; "Clear All" on Semester Enrollments and Exam Registrations re-sends the current filters; filter panels start collapsed with active filters hidden.
- **Why it affects users:** a filtered list looks like a full one, and the user cannot tell how it is sorted.
- **Recommended improvement:** one pager partial that is always visible, sortable column headers with an arrow icon and `aria-sort`, one filter bar with removable chips and a Clear that clears.
- **Effort:** S for the glyphs and the Clear links, M for the partials. **Expected impact:** consistent, predictable lists.

### 18. Controls that look live but cannot work

- **Module:** Colleges, Semester Enrollments, College Admin Assignments, Exam Schedules, Entrance schedules. **Severity:** High. [`UX-REG-02`, `UX-ADM-06`, `UX-EXM-03`, `UX-ENT-10`]
- **Description:** the Delete icons on the Colleges and Semester Enrollments lists call `deleteRecord`, which neither view nor any shared script defines. College Admin Assignments Edit renders a required Subject select with only a placeholder. The Schedule Details subject grid casts its option lists to the wrong type, so its Batch and Centre dropdowns fall back to empty *(browser check)*. The entrance schedule form has two identical Semester fields and no Program field.
- **Why it affects users:** the user clicks, nothing happens, and no message explains why.
- **Recommended improvement:** restore the handlers and option lists; where a screen is not meant to be used, remove its entry points.
- **Effort:** S each. **Expected impact:** removes silent failures.

### 19. Dates and times cannot be trusted at a glance

- **Module:** Cross-cutting; Payments; Audit Log. **Severity:** Medium. [`UX-XC-10`, `UX-PAY-03`, `UX-ADM-08`, `UX-DSH-05`]
- **Description:** BS and AD entry differs per screen (AD free text with an "MM-DD-YYYY" placeholder on one form, a native date input on its sibling, BS hidden on Create and shown on Edit, both typed by hand with no conversion on the entrance schedule). Payment and audit timestamps are UTC with no zone label, 5 h 45 min off Nepal time, and payment rows omit the year. Two dashboards compare an AD date string with BS strings, so the fallback status always reads "Upcoming".
- **Why it affects users:** wrong birth dates reach admit cards; finance staff cannot match a row to a gateway statement.
- **Recommended improvement:** one date control (enter in either calendar, show the other read-only) and one display helper for date-times (Nepal time, with year and a zone label). The storage side is existing item M12.
- **Effort:** M to L. **Expected impact:** fewer date errors and faster reconciliation.

### 20. Setup forms work against the administrator

- **Module:** System Configuration, Academic Setup. **Severity:** High for secrets, Medium otherwise. [`UX-CFG-01`, `UX-XC-12`, `UX-XC-14`]
- **Description:** editing an SMTP or gateway configuration requires retyping every secret, because the field renders empty and is required. Labels are raw property names in 25 files. "Active" is unticked by default on many Create forms because no model is passed, so new records save inactive *(browser check)*; the admission Create form has no Active field at all, so new admissions do not appear in Bulk Enroll.
- **Why it affects users:** toggling a port can break email or payments; new records seem to vanish.
- **Recommended improvement:** "Saved. Leave blank to keep the current value." on secret fields, human labels with one line of help, Active ticked by default.
- **Effort:** S per form. **Expected impact:** safer configuration changes; fewer "where did my record go" questions.

---

## 8. Quick wins (under 1 day each)

Safety and correctness first:

1. Show "Payment under verification" instead of "Pay Now" (`UX-STU-01`).
2. Clear the Bulk Enroll stored selection on filter change and put count and semester in the confirmation (`UX-REG-01`).
3. Restore `deleteRecord` on the Colleges and Semester Enrollments lists (`UX-REG-02`).
4. Add the Active checkbox, ticked, to admission Create; tick Active by default on the other Create forms (`UX-REG-03`, `UX-XC-14`).
5. Hide or disable the seven placeholder reports (`UX-RPT-01`).
6. Remove the static "System Status" card (`UX-DSH-02`).
7. Add `Layout = null` to the nine PrintPdf views that lack it (`UX-XC-09`).
8. Close the import modal and disable Commit after "Confirm Import" (`UX-RES-01`).
9. Add a confirmation to retotal Approve and Reject and stop Enter from approving (`UX-RES-02`).
10. Add a confirmation with count and filters to "Create All Matching (N)" users (`UX-ADM-07`).
11. Hide Delete on built-in roles; restore the commented-out validation summary on Role Create (`UX-ADM-03`).
12. Point the tenant trash icon at the existing Delete page with dependency counts (`UX-ADM-02`).
13. Fix the two "Clear All" links that keep the filters (`UX-XC-07`).
14. Fix the entrance schedule form: one Program select instead of the duplicated Semester block (`UX-ENT-10`).
15. Wrap the four `?? "-"` expressions on Entrance Details in parentheses (`UX-ENT-11`).
16. Remove `multiple` from the entrance document input and state the one-file rule (`UX-ENT-03`).

Clarity and polish:

17. Replace the "?" sort indicators and the replacement characters with icons (`UX-XC-06`, `UX-XC-11`).
18. Replace the 49 raw property-name labels (`UX-XC-12`).
19. Remove `user-scalable=no` from the three sign-in pages (`UX-A11Y-07`).
20. Remove the inert dashboard search boxes or make them open the palette (`UX-DSH-03`).
21. Make dashboard stat cards links to their lists (`UX-DSH-01`, first part).
22. Rename Examination "Payment Verification" to "Exam Fee Payments" and its detail page to "Payment details"; add voucher number and date (`UX-NAV-06`).
23. Show Theory and Practical text on the re-exam checkboxes on phones (`UX-STU-03`).
24. Add help text and the resend-verification link to Forgot Password; drop the raw exception text (`UX-AUTH-01`).
25. Show a "Password changed, please sign in" message after the forced change; align the length hint (`UX-AUTH-02`).
26. Enable type-ahead on the schedule pickers and add programme, semester and year to the option text (`UX-EXM-12`).
27. Carry the schedule id on the three pipeline links and fix the wrong target (`UX-EXM-02`, first part).
28. Drop the second confirmation on form rejection and refresh the row (`UX-EXM-13`).
29. Give Approve a style that contrasts with its blue header (`UX-EXM-13`).
30. Add a header card identifying the student to Enrollment Edit, Details and Delete (`UX-REG-10`).
31. Link "Open in Reconciliation" to Payment History Details (`UX-PAY-06`).
32. Use the list's status wording on Reconciliation Details (`UX-PAY-05`).
33. Change the reconciliation empty state to "No payments match your filters" when filters are active (`UX-PAY-09`).
34. Make the report filter's Clear reload the same report; mark Exam Schedule required (`UX-RPT-03`).
35. Add "Manage subjects" to Curriculum Version Details (`UX-SUB-02`).
36. Add a skip link, `aria-label` on the shell's icon buttons, `aria-expanded` on the sidebar chevron and `aria-current` on the active menu link (`UX-A11Y-01`, `UX-A11Y-06`, shell part).
37. Raise `text-gray-400` body and hint text to gray-600 through one shared class, starting with hints that carry instructions (`UX-A11Y-02`, first pass).
38. Add a shared script that disables the submit button and shows a busy label on post (`UX-XC-04`).
39. Add one-line "secret saved, leave blank to keep" guidance on configuration Edit forms once the keep-existing behaviour is agreed (`UX-CFG-01`, see Appendix E).
40. Label audit and payment timestamps with their zone until the display helper exists (`UX-PAY-03`, `UX-ADM-08`, interim).

## 9. Medium improvements (1 to 3 days each)

1. Shared confirmation dialog component, accessible, naming the record and its consequences (`UX-XC-01`); apply first to payments, restore, tenant, registration and bulk exam actions.
2. Persistent inline message region for errors and batch results (`UX-XC-02`).
3. Marks entry: Save draft, leave-page guard, saved-at indicator (`UX-MRK-01`).
4. Marks entry: input type, keyboard model, validation and result summary (`UX-MRK-02` to `UX-MRK-06`).
5. Marks entry: sticky header and action bar, row highlight, denser rows (`UX-MRK-07`).
6. Student Exam Forms: Status filter, page size, approve-and-next (`UX-EXM-01`, first part).
7. Payment actions dialog and in-place row updates (`UX-PAY-01`, `UX-PAY-02`).
8. Entrance application form repair (`UX-ENT-01` to `UX-ENT-04`).
9. Entrance payment outcome pages that persist across refresh (`UX-ENT-06`, `UX-STU-02`).
10. Student profile completion: client-side file checks, persistent errors, return to Exam Forms (`UX-STU-05`).
11. Pager partial, always visible, same size options everywhere (`UX-XC-05`).
12. Sortable column header partial with `aria-sort` (`UX-XC-06`).
13. Filter bar partial with chips and Clear (`UX-XC-07`).
14. Export scope rule and labels (`UX-XC-08`).
15. Shared print layout and shell print rules (`UX-SH-01`, `UX-XC-09`).
16. Page-header partial with breadcrumb and return-URL back link (`UX-NAV-01`, `UX-NAV-08`).
17. Sidebar: single toggle per section, landing pages generated from the menu (`UX-NAV-02`, `UX-NAV-03`).
18. Dashboard routing by precedence and a staff landing page (`UX-NAV-04`); queue shortcuts by permission (`UX-DSH-01`, `UX-DSH-04`).
19. Exam pipeline step strip on Schedule Details (`UX-EXM-02`).
20. Registration to Admission to Enrollment links and prefill (`UX-REG-09`).
21. Symbol Number Generation as one form with one Preview and a confirmation that restates the series (`UX-EXM-05`).
22. Exam schedule Create and Edit from one partial; keep Batch Year and Semester after errors (`UX-EXM-04`, `UX-EXM-10`).
23. Student import panel with template, rules and a persistent result (`UX-REG-07`).
24. Permission matrix: sticky Save bar, change count, leave warning, live status filter (`UX-ADM-04`).
25. Audit Log: record and field names in the row, filters kept through Details (`UX-ADM-08`).
26. Accessible modal behaviour for existing overlays (`UX-A11Y-03`).
27. Colour and type tokens: one primary, 12 px floor, 16 px mobile root (`UX-VIS-01`, `UX-VIS-02`).
28. Admit cards: require a schedule and show the count before "Download All"; one multi-page print view for the filtered set (`UX-EXM-07`).

## 10. Major improvements (more than 3 days each)

1. Roll the shared confirmation, message, pager, sort, filter and page-header components out to all list and form views (about 70 lists and 93 forms).
2. Form field component (label, required marker, help, error, `aria-describedby`) and its rollout; restore posted values after server errors on every long form (`UX-XC-03`, `UX-A11Y-04`, `UX-XC-13`).
3. One date component for BS and AD and one date-time display helper, applied everywhere (`UX-XC-10`).
4. Table semantics and keyboard access across all tables: `scope`, captions, real links instead of row click, icon button names (`UX-A11Y-01`, `UX-A11Y-05`).
5. Paging, search and in-place row save for Symbol Numbers and Centre Distribution (`UX-EXM-06`).
6. Small-screen layouts for the 38 table views that have none (`UX-RSP-01`).
7. Navigation regrouping of the 18 sections into about seven task groups, using the same links (`UX-NAV-05`).
8. Glossary and wording pass across the application (`UX-XC-16`).
9. Sign-in pages moved to the application's design system (`UX-VIS-05`).
10. Multi-select approval for exam forms, if the owners accept the change in how the action is exercised (`UX-EXM-01`, second part; Appendix E).
11. Accessibility verification with a browser, keyboard and screen reader after the component work, and fixes for what it finds.
12. Removal of dead and duplicate views, styles and scripts (`UX-XC-19`, `UX-ADM-15`).

## 11. Prioritized redesign roadmap

| Phase | Duration | Goal | Contents | Done when |
|---|---|---|---|---|
| 0. Stop the harm | Week 1 | No screen invites wrong money or wrong records, and no control silently fails | Quick wins 1 to 16; start entrance form repair | A student under verification cannot reach Pay Now; Bulk Enroll shows what it will submit; every visible button does something |
| 1. Foundations | Weeks 2 to 4 | One implementation of each repeated pattern | Confirmation dialog, persistent messages, submit guard, pager, sortable header, filter bar, page header with breadcrumb, form field, status badge, print layout, colour and type tokens, shell accessibility (skip link, names, focus handling) | Components exist, are documented in a short pattern page, and are applied to one reference module end to end (suggest Faculty or Levels) |
| 2. High-volume work | Weeks 4 to 8 | The daily jobs of teachers, college staff and finance are safe and fast | Marks entry (medium items 3 to 5), exam form approval (6), payment actions (7), symbol numbers and distribution, admit card printing, student import, profile completion, entrance flow | Marks can be saved as draft; approving a form is one action with no page reload; every payment action restates what it will do |
| 3. Orientation | Weeks 8 to 10 | Users always know where they are and what is next | Dashboards, pipeline step strips, record cross-links, sidebar toggle, generated landing pages, return URLs, menu regrouping | Each role's dashboard links to its queues; a filtered list survives Edit and Back |
| 4. Rollout and consistency | Weeks 10 to 14 | Every module uses the shared patterns | Apply components to remaining lists and forms; date component; export rule; glossary; small-screen layouts for operational tables | No native `confirm()` left; no list without the shared pager and headers |
| 5. Verify and clean | Weeks 14 to 16 | Confirmed WCAG 2.1 AA on the main journeys; less code to drift | Browser, keyboard and screen-reader testing; fixes; removal of dead views and duplicated includes; sign-in pages on the design system | Test record for the ten main journeys at 360, 768, 1366 and 1920 px |

Durations are indicative and depend on team size. Phases 0 and 1 are independent of each other and can overlap. Phase 2 items that need only a quick win (for example the Pay Now state) do not wait for Phase 1.

---

## Appendix A: Findings catalogue

Columns: id, severity, issue (with evidence), why it affects users, recommended improvement, effort, expected impact.

### A.1 Shell and navigation

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-NAV-01 | High | No breadcrumb or location trail on any of 446 views. Deep pages rely on an unnamed back arrow. | Users cannot tell which section a Details or Edit page belongs to, especially after arriving from the palette. | Page-header partial: breadcrumb from the menu definition (section, item, record), title, actions. | M | High: orientation on every page |
| UX-NAV-02 | Medium | Section header is two controls: the title links to a landing page, a 32 px chevron expands the submenu (`Views/Shared/_SideMenu.cshtml:220-238`). The landing page repeats the submenu. | Extra page load; small target; users do not expect a title and its arrow to differ. | Make the whole row a toggle with `aria-expanded`; move descriptions into the submenu or palette. | M | Medium: one click and one load saved per navigation |
| UX-NAV-03 | Medium | Hand-written landing pages drifted from the menu: Results lists 3 of 5 items; Reports shows nine tiles with no permission check; Payments description is out of date. | Users with partial permissions reach Access Denied from a visible link. | Generate every landing page from `AppMenu.Sections` with the sidebar's visibility filter. | M | Medium: no dead ends |
| UX-NAV-04 | High | Dashboard chosen by `roles.FirstOrDefault()`; anything other than the four built-in roles gets the Student view (`Controllers/DashboardController.cs:23, 91`). | Finance or exam staff on custom roles see "N/A" cards and student links as their home page. | Resolve by precedence; give other staff a neutral landing built from their permitted menu sections. | S to M | High for affected staff |
| UX-NAV-05 | Medium | SuperAdmin sees 18 sections and about 80 links, FacultyAdmin 14 and about 51. Collapsed sidebar shows icons with no tooltip; Exam Centers and Location share one icon. | Scanning cost on every navigation; the collapsed rail is guesswork. | Regroup the same links into about seven task groups; tooltips on the collapsed rail; unique icons. | L | Medium |
| UX-NAV-06 | Medium | Two "Payment Verification" modules. The Examination one is a read-only list whose detail page is titled "Verify Voucher" and omits the voucher number. | Staff open the wrong one or look for a Verify button that does not exist. | Rename to "Exam Fee Payments" and "Payment details"; show voucher number and date. | S | Medium |
| UX-NAV-07 | Medium | Live screens with no menu entry (College Admin Assignments, `InternalMarks/Create`, `Admin/ManagePermissions`, My Subjects). Menu items shown for `*.view` where the controller needs `*.edit` (three test-send pages). Reports controller needs `reports.summary` at class level. | Screens are found by URL only, or the menu leads to Access Denied. | Match menu visibility to the controller's requirement; link or retire the orphan screens. | S to M | Medium |
| UX-NAV-08 | High | Every Create, Edit, toggle and role save redirects to the unfiltered first page. "Back to List" drops filters. Registrations and Admit Cards keep list state only in script variables. | Working through a filtered batch means re-filtering after each record. | Carry a return URL through Edit, Details and Cancel; mirror AJAX list state in the URL. | M | High for batch work |
| UX-NAV-09 | Low | Page title falls back to "Admin Dashboard"; sign-in pages are all titled "FWU - EMIS"; the layout adds a second `h1` on small screens above the page's own. | Tabs and history entries are indistinguishable; duplicate heading for screen readers. | Descriptive titles; render the heading once. | S | Low |
| UX-SH-01 | High | Shell is `h-screen overflow-hidden` with an inner scroll area, no print rules and no `dvh` units. Pages that call `window.print()` inside it (27 calls in 25 files) are likely to print one screen. *(browser check)* | Marksheets and reports print cut off; mobile browser bar may cover the bottom of the page. | Print rules that release height and hide chrome; `100dvh`; print layout for documents. | S to M | High for printed documents |
| UX-SH-02 | Medium | Header date and several "generated on" lines use server `DateTime.Now` (existing item M12). | Wrong date near midnight Nepal time. | Use the shared date-time helper once it exists. | S | Low to Medium |
| UX-SH-03 | Medium | Content area is `max-w-full`; none of the 93 Create and Edit views has a maximum width. | At 1920 px, labels and inputs stretch across the screen; detail rows push label and value to opposite edges. | Cap forms and detail pages at about 1,000 px; keep lists full width. | S | Medium on large monitors |

### A.2 Cross-cutting patterns

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-XC-01 | High | 109 browser `confirm()` in 94 files; 36 are the identical "Are you sure you want to delete this record?". 6 `prompt()` in payment views. | The dialog never names the record or the consequence; Enter confirms. | One accessible confirmation dialog: record name, what is affected, verb-labelled button. | M, then L rollout | High |
| UX-XC-02 | High | All TempData messages are toasts (4 s, 6 s errors) (`Views/Shared/_ToastMessages.cshtml`); `_AlertMessages` is a no-op still called from many views. | Batch counts, import errors and blocked-delete reasons cannot be re-read. | Persistent inline region for errors and batch results; toasts for simple success only. | M | High |
| UX-XC-03 | High | After a server-side error many forms lose input (Registration, Exam Schedule, Exam Centre, Grading Scheme, Entrance, Profile). 104 of 106 summaries are `ModelOnly`. Four Create or Edit views load no validation scripts; Exam Registrations and Exam Subject Results forms have no field messages. | Long forms must be re-entered; the cause is often invisible. | Re-render with posted values; full summary at the top; focus the first error. | L | High |
| UX-XC-04 | Medium | Submit buttons are disabled on post in 15 files out of 273 post forms. | Double submissions on slow links; no sign that work is in progress. | Shared script: disable and show a busy label once the form is valid. | S | Medium |
| UX-XC-05 | Medium | Pager, totals and Rows selector are inside `if (totalPages > 1)` in 50 of 70 lists. Default sizes are 10, 25 or 50 by list; several have Previous and Next only; "All" is 9999. | After choosing 100 rows the selector disappears; no jump to page. | One pager partial, always visible, same options, numbered pages. | M | Medium |
| UX-XC-06 | Medium | Sorting is a "Sort by" pill row in 26 lists; 18 show a literal "?" as the direction; the default sort is not highlighted (case mismatch); no sortable column headers. | Users cannot see or predict the sort. | Sortable headers with arrow icon and `aria-sort`. | S for glyphs, M for headers | Medium |
| UX-XC-07 | Medium | Three filter models (instant, select then Search, reload on change). Panels start collapsed with active filters hidden. "Clear All" keeps filters (`Areas/Students/Views/SemesterEnrollments/Index.cshtml:156-159`, `Areas/Exams/Views/ExamRegistrations/Index.cshtml:109`). | A filtered list looks complete; the only way out is to reset each select. | One filter bar partial, chips for active filters, a real Clear. | S for Clear, M for partial | Medium |
| UX-XC-08 | High | Export scope labels do not match output (details in Top 20 item 14). | Wrong or partial files are trusted. | Export the filtered set; label with the count. | M | High |
| UX-XC-09 | Medium | "PDF" opens an HTML page in the same tab. Nine PrintPdf views render inside the shell (Notices, Admit Cards, Entrance, Exam Centers, Exam Registrations, Exam Schedules, Grading Schemes, Result Records, Retotal Requests). Seven others have no print trigger and no way back. | Users expect a file; printouts include menus. | Rename "Print"; new tab; shared print layout. | S to M | Medium |
| UX-XC-10 | Medium | BS and AD entry and display differ by screen (see Top 20 item 19). 44 native date inputs in 24 files; Nepali date handling in 19. | Mis-entered dates; mental conversion. | One date control used everywhere. | L | Medium to High |
| UX-XC-11 | Medium | Replacement characters or "?" in place of symbols on College Programs Delete, Programs Delete and Details, SMTP Details (masked password shown as eight replacement characters), three PrintPdf views, Exam Types Details, Notices list. | Looks broken; status ticks unreadable. | Replace with icons or escapes; save files as UTF-8. | S | Medium |
| UX-XC-12 | Medium | 49 labels in 25 files are raw property names (26 distinct), in Academic Years, Boards, ConnectIPS, Levels, Notices, Programs, SMTP, Location, Banks, Bill Titles, Payment Types. | Reads as unfinished; unclear what to enter. | Human labels with a one-line hint. | S | Medium |
| UX-XC-13 | Medium | Required markers in 66 of 93 forms; a legend in 2. Markers disagree with what is enforced (Registration marks three address fields the server ignores and omits DOB (BS), which is required). | Users skip required fields or fill optional ones. | One marker style and legend; markers generated from the rule. | S to M | Medium |
| UX-XC-14 | Medium | "Active" renders unticked on many Create forms because no model is passed (Programs, Levels, Boards, Countries, Genders, Ethnicities, Academic Years, SMTP, SMS, Provinces, Exam Schedules). *(browser check)* | New records save inactive and seem to disappear from pickers. | Tick by default. | S | Medium |
| UX-XC-15 | Medium | 45 Delete pages exist; 43 modules delete by AJAX and never link them. Some pages add a second confirm on top of their own warning. | The informative version is unreachable; maintenance cost. | Use the pages' content in the shared dialog, then remove them. | M | Medium |
| UX-XC-16 | Medium | Terminology drift: Exam Registration, Student Exam Form, exam form; Approved, Verified, CollegeVerified; Batch Year, Academic Year; Level used for Program; Admit Card, Admission Card; Retotal, Re-evaluation; Pay Now, Pay Exam Fee, Register. | Training and support cost; users doubt whether two words mean two things. | Agree a glossary and apply it; render statuses through one badge partial. | M to L | Medium |
| UX-XC-17 | Low | Internal ids, enum names and exception text reach users ("App User ID", "Admission ID", "Checked By" as a number box, "UnderReview", `ex.Message`; existing item L2). | Meaningless or alarming text. | Names instead of ids; display labels; friendly error mapping. | S to M | Low to Medium |
| UX-XC-18 | Low | Dependent selects show "Loading..." and never recover if the request fails; no empty-result state. | Stuck forms on unstable connections. | Disable while loading; "Could not load, retry"; "None found". | S | Low |
| UX-XC-19 | Low | 88 views re-include Select2 already loaded by the layout; 146 views carry their own `style` block; `site.css` lines 91 to 412 (Excel grid) and `.form-card` are unused. | Source of the drift recorded above. | Remove duplicates as each view adopts the shared components. | M | Low directly |

### A.3 Visual design

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-VIS-01 | Medium | "Create New" uses 10 hues by module; Edit is amber, blue, cyan or teal; red is used for neutral cards as well as Failed and Delete; Search is amber, blue, emerald or indigo. | Colour carries no meaning, so danger does not stand out. | One primary, one neutral secondary, red for destructive or failed only. | M | Medium |
| UX-VIS-02 | Medium | `text-xs` 4,803 times in 337 files; 219 uses of 8 to 11 px; root font 14 px below 768 px. | Secondary text is 10.5 px on phones. | 16 px mobile root; 12 px floor; drop `text-xs sm:text-sm` for body text. | S to M | Medium |
| UX-VIS-03 | Low | Twelve `h1` variants, four header and back patterns, three card styles; headings skip h2. | Screens feel unrelated. | Page-header partial; h2 for card titles. | M | Low |
| UX-VIS-04 | Low | Submit labels: 39 "Update", 39 "Create", "Save", "Save changes", "Save Changes", "Save Permissions"; button order varies; Cancel styled as primary on Role Edit. | Users hunt for the primary action. | Form footer partial: "Save" primary, "Cancel" secondary, fixed order. | S | Low |
| UX-VIS-05 | Low | Sign-in pages use Bootstrap and Bootstrap Icons with 100 to 170 lines of inline CSS each; footer says 2025; Confirm Email has a third look. | First impression differs from the application. | One auth layout on the application's styles. | M | Low |
| UX-VIS-06 | Low | Status shown as pill, pill with dot, icon only (College Admin Assignments), or raw enum; Inactive is red in one place and gray in another. | Same state looks different. | One badge partial. | S | Low |

### A.4 Accessibility

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-A11Y-01 | High | 10 `aria-label` in 7 files. Icon-only row actions rely on `title`; back arrows and the modal close buttons have no name (4.1.2, 2.4.4). | Screen readers announce unnamed links; touch users never see `title`. | Icon button partial that requires a label including the record name. | M | High |
| UX-A11Y-02 | High | Contrast failures listed in section 4 (1.4.3, 1.4.11). Custom `#b0bedb` and `#7a8aa8` on payment details. | Hints that carry instructions are the hardest text to read. | Tokens: gray-600 for content, gray-500 minimum for hints on white, darker fills under white text, visible input borders. | S to M | High |
| UX-A11Y-03 | High | No `role="dialog"`, `aria-modal`, focus trap, Esc or focus return on any modal, drawer, bottom sheet or the palette; collapsed submenu links remain in the tab order (2.4.3, 4.1.2). | Focus moves behind overlays; keyboard users tab through hidden links. | One modal behaviour applied to all overlays; `hidden` or `inert` on collapsed content. | M | High |
| UX-A11Y-04 | High | 351 labels not bound; 135 inputs with no name; placeholders used as labels; 0 `aria-invalid` or `aria-describedby` (1.3.1, 3.3.1, 3.3.2). | Clicking a label does nothing; errors are not announced. | Form field component; fieldset and legend for grouped inputs. | L | High |
| UX-A11Y-05 | Medium | No `scope`, caption or `aria-sort` on any table; rows navigate through `tr onclick`; 21 views put `onclick` on non-interactive elements (1.3.1, 2.1.1). | Table cells are read without their headers; row navigation is mouse only. | `scope="col"`; make the primary cell a link; remove row click. | M to L | Medium |
| UX-A11Y-06 | Medium | No skip link (2.4.1); 91 `javascript:void(0)` anchors; custom checkbox buttons with no role or state (Subject Offerings, College Programs); file inputs hidden with `class="hidden"` (Result Import, Controller Signature) (2.1.1). | Keyboard users cannot reach or operate these controls. | Skip link; buttons for actions; native checkboxes; visually hidden but focusable file inputs. | M | Medium |
| UX-A11Y-07 | Medium | `maximum-scale=1, user-scalable=no` on Login, Forgot Password, Reset Password (1.4.4). | Low-vision users cannot zoom the sign-in form. | Remove both tokens. | S | Medium |
| UX-A11Y-08 | Medium | No `aria-current` on the active menu item or page number; no `aria-expanded` anywhere; error toasts expire before they can be re-read (2.2.1 in spirit). | State is not conveyed. | Add the attributes in the shared partials; persistent errors. | S | Medium |
| UX-A11Y-09 | Low | Nepali text is not marked with `lang="ne"` (3.1.2); `-webkit-tap-highlight-color: transparent` on all elements; reduced-motion honoured only by toasts. | Wrong pronunciation; no tap feedback. | Mark Nepali spans; restore tap highlight; honour reduced motion globally. | S | Low |
| UX-A11Y-10 | Low | Two controls remove the outline with no replacement (`Areas/Core/Views/AuditLog/Index.cshtml:45`, the palette input) (2.4.7). Only 11 of 1,834 links and buttons define their own focus style. | Focus is invisible on those two; elsewhere it depends on the browser default over coloured fills. | A shared `focus-visible` ring. | S | Low |
| UX-A11Y-11 | Medium | Row action icons are about 28 px; checkboxes 16 px; sidebar chevron 32 px. | Mis-taps on touch screens, next to destructive actions. | 44 px targets for touch; space between Edit and Delete. | S to M | Medium |

### A.5 Dashboards

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-DSH-01 | High | Admin dashboards are entity counts in non-link cards (some with a hover shadow). College admin has no link to Student Exam Forms; SuperAdmin shortcuts are all "New X" forms; counts repeat in lists below. | Nothing on the first screen is actionable. | Cards link to lists; shortcuts to existing queues by permission; schedules panel first for college admins; remove repeats. | M | High |
| UX-DSH-02 | High | "System Status" (Database, API, Identity, Backup: "Up to date") is static markup (`Views/Dashboard/SuperAdmin.cshtml:164-198`). | False assurance about backups. | Remove the card. | S | High |
| UX-DSH-03 | Medium | "Search anything..." inputs on two dashboards have no form or script. | Users type and nothing happens. | Remove, or make a button that opens the Ctrl+K palette. | S | Medium |
| UX-DSH-04 | Medium | Quick actions are not permission-filtered (for example `Views/Dashboard/CollegeAdmin.cshtml:181-224`). | Access Denied from the home page. | Build them from permitted menu items. | S to M | Medium |
| UX-DSH-05 | Medium | Schedule status fallback compares an AD date string with BS strings (`CollegeAdmin.cshtml:123-129`, `Student.cshtml:256-262`). | Finished schedules read "Upcoming" when only BS dates exist. | Derive from AD dates; otherwise show "Dates not set". | S | Medium |
| UX-DSH-06 | Low | Counts have no thousands separator; "0 active" is green with a tick. | Harder to read; zero looks healthy. | Format numbers; neutral style for zero. | S | Low |
| UX-DSH-07 | Medium | Student dashboard on phones: three info tiles, full subject list, schedules, then Quick Access; copy mentions marksheets, which are hidden. | The actions are at the bottom of a long page. | Quick Access or a "next step" card first on small screens; fix the copy. | S | Medium |

### A.6 Student portal

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-STU-01 | Critical | "Pay Now" shown while payment is under verification (Top 20 item 1). | Double payment. | Verification state instead of the button. | S | High |
| UX-STU-02 | High | Payment outcome pages show their explanation and ids from one-time TempData or a toast; a refresh shows "-". Exam Forms says "keep your payment receipt" though no receipt exists. | Students on poor connections lose the only record of what happened. | Render the explanation and values in the page; keep them across refresh; point to Payment History. | M | High |
| UX-STU-03 | High | Below 768 px the fee table header is hidden, leaving re-exam rows with two bare 16 px checkboxes (`PayExamFee.cshtml:18`). *(browser check)* | A wrong tick changes the paper registered and the fee. | Text inside each label; chip-sized targets. | S | High |
| UX-STU-04 | High | Apply Again is a five-column table inside `overflow-hidden` with no horizontal scroll (`ApplyAgain.cshtml:114`). *(browser check)* | Fee and Practical columns are likely cut off on phones. | Reuse the card rows from Pay Exam Fee. | M | High for re-applicants |
| UX-STU-05 | High | Profile completion: photo up to 500 KB and signature up to 100 KB with no client check; all errors in one toast; redirect discards edits and files (`Controllers/ProfileController.cs:572-575`); after saving the student lands on My Profile, not Exam Forms. | Phone photos exceed the limits; first-time students loop. | Check on selection with inline message; persistent summary; keep values; return to where they came from. | M | High for first-time students |
| UX-STU-06 | Medium | Pay Exam Fee: gateway buttons stay active after tapping; browser confirm; Khalti errors lost in a reload. | Repeated taps create repeated attempts. | Disable and show "Connecting to Khalti..."; in-page confirm; inline errors. | S | Medium |
| UX-STU-07 | Medium | "Pay Now" opens "Pay Exam Fee", which is really the exam form with subject selection; success says "Exam Form Submitted!"; no back link. | The label hides that subjects must be chosen. | One vocabulary ("Fill exam form"); back link. | S | Medium |
| UX-STU-08 | Medium | Pay Exam Fee on phones: errors only as a top toast; no "1 of 2 electives selected"; names truncated; totals shown three times. | The student cannot see what is missing. | Inline error at the elective section; wrap names; one summary. | S to M | Medium |
| UX-STU-09 | Medium | Payment Failed: "Try Again" depends on TempData some paths never set; raw query string shown as "Diagnostic Info" at 11 px. | Dead end after a failure. | Fall back to Exam Forms; hide diagnostics behind "Details". | S | Medium |
| UX-STU-10 | Medium | "Admit Card Pending" has no explanation or date though release dates are in the view model; a rejected form says "review your details" with no link. | Students contact the college to ask when. | One line of explanation, the expected date, an Edit profile link. | S | Medium |
| UX-STU-11 | Medium | Apply Again always shows payment method cards beside "Payment already confirmed"; no old, new and difference summary. | Students think they must pay again. | Show the section only when an amount is due. | S to M | Medium |
| UX-STU-12 | Low | Roll number, amount and invoice repeated on cards; "Email Not Verified" and "Two-Factor Off" badges with no action; "Rs", "Rs." and the Nepali symbol mixed; BS deadline next to AD dates. | Noise; unanswered prompts. | Remove repeats; make badges actionable or drop them; one currency format. | S | Low |
| UX-STU-13 | Medium | Hidden screens (existing item H9): Marksheet "Download" opens print; phone cards drop grades; Retotal says "pay the fee" with no pay action and mixes Retotal and Re-evaluation. | Would mislead if re-enabled as is. | Fix before re-enabling. | M | Medium, later |

### A.7 Sign-in and account

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-AUTH-01 | High | Password reset is email only; errors give no next step; the raw exception is appended; the login error mentions resending verification but offers no link. | Students who sign in by registration number have no route back in. | Help text naming whom to contact; resend link; friendly error. | S | High |
| UX-AUTH-02 | Medium | Forced password change gives no reason, has no show toggle, signs the user out silently; hint says 8 characters, attribute says 6. | Students think the change failed. | Banner, toggles, confirmation on the Login page, one rule. | S | Medium |
| UX-AUTH-03 | Medium | "Invalid login attempt." is a 6 s toast; `@section Scripts` is never rendered with `Layout = null`, so client validation does not load on four pages. | Error vanishes; empty submits round-trip. | Persistent inline alert with `role="alert"`; `required` attributes. | S | Medium |
| UX-AUTH-04 | Low | Tenant selection is headed "Admin Login" and labels every tenant "Admin". | Students doubt they are in the right place. | Neutral wording. | S | Low |
| UX-AUTH-05 | Medium | User Create validates 6 characters while the policy needs 8 with mixed classes; both password fields clear on failure; no reveal or generate. | A round-trip to learn the rule. | Reuse the Reset Password control; state the rule. | S | Medium |

### A.8 Entrance (public flow and staff screens)

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-ENT-01 | Critical | Select2 called on a layout that does not load it (`ApplyStep.cshtml:693`; `_PaymentLayout.cshtml`). *(browser check)* | Required address fields may not be fillable; step script may stop. | Native selects on this page, or load the library. | S | High |
| UX-ENT-02 | High | Stray `}` at line 161; `#step1` unclosed; `CollegeId` posted twice (lines 142 and 166); "Previous" hides nothing; `validateSingleField` undefined. | Confusing steps; the chosen college may be ignored. | Repair markup; one College field; real step show and hide with focus management. | M | High |
| UX-ENT-03 | High | Document input has `multiple` and asks for four documents; one file is bound and saved. | Applicants believe four were submitted. | Single file with a clear "one PDF, up to 2 MB" rule. | S | High |
| UX-ENT-04 | High | Server error re-renders at step 1 with later steps hidden; address and files lost; summary is `ModelOnly`. | Errors are invisible on a form of about 50 fields. | Open the step with the first error; full summary; restore values; say files must be re-attached. | M | High |
| UX-ENT-05 | High | Chosen payment method is ignored (always eSewa); reloading the redirect page falls back to Rs 1000 and auto-submits. | Applicants are sent somewhere they did not choose, or pay against no record. | List only the method that works; on missing data show "This payment link expired" and do not auto-post. See Appendix E. | S to M | High |
| UX-ENT-06 | High | Every payment failure redirects to Verify Payment with a 6 s toast. | Applicants who paid cannot tell what happened. | Persistent failure page: what happened, whether money was taken, reference, next step. | M | High |
| UX-ENT-07 | Medium | Verify Payment asks for code, name and phone again; inputs blank after an error; "transaction code", "voucher code" and "voucher number" all used. | Retyping and uncertainty. | Prefill after payment; keep values; one term. | S | Medium |
| UX-ENT-08 | Medium | Required markers disagree with validation; names appear uppercase by CSS but save as typed; dates are free text; "Upload Bank Voucher" in an online-paid flow; Cancel beside Next with no confirmation. | Avoidable errors on a long form. | Align markers; real uppercase or none; date control; remove the stray upload; confirm Cancel. | M | Medium |
| UX-ENT-09 | Low | Confirmation says to save the Application ID but offers no copy or print; "Back to Home" goes to the staff and student login. | Lost reference; dead end. | Copy and print; link to the programme list. | S | Low |
| UX-ENT-10 | High | Staff schedule form: two identical Semester selects, both empty; no Program field (`ScheduleForm.cshtml:34-47`). BS and AD typed by hand with no sync. | Staff cannot choose the programme. | One Program select; reuse the schedule form's date sync. | S | High |
| UX-ENT-11 | Medium | Application review: Approve and Reject below about eight cards; every action returns to unfiltered page 1; four fields print the literal text `?? "-"`; status shows enum names. | About six clicks per application including re-filtering. | Sticky action bar; return with filters; fix the expressions; display labels. | S | Medium |

### A.9 Examination operations

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-EXM-01 | High | One-at-a-time approval (Top 20 item 6). | About 1,500 clicks per 500 forms. | Status filter, page size, approve-and-next; multi-select if agreed. | M to L | High |
| UX-EXM-02 | High | Pipeline pages not linked; "Assign" on admit card generation goes to Centre Distribution; two links drop the schedule (`Generate.cshtml:100`, `ExamCenterDistribution/Index.cshtml:62`, `StudentForms.cshtml:49`). | Schedule selected four times in about 24 clicks. | Carry the id; fix the target; step strip on Schedule Details; "Next" links on completion cards. | M | High |
| UX-EXM-03 | High | Schedule Details: option lists cast to `List<SelectListItem>` while the controller supplies `SelectList` (`Details.cshtml:189-190`). *(browser check)* A failed save redirects and discards all dates and centres, with the error truncated to three messages in a toast. | Subject dates cannot be scheduled, or are lost on error. | Bind the right type; re-render with posted values and row errors. | M | High |
| UX-EXM-04 | High | Schedule Create and Edit: Batch Year has no `name` and Semester re-renders empty after an error; every database error is reported as "code already exists". | Two dependent dropdowns re-picked; wrong cause given. | Post and restore both; errors in the summary. | M | High |
| UX-EXM-05 | High | Symbol Number Generation: prefix, academic years, start and digits, and Generate are four forms; Generate posts hidden values from the last preview; confirm says only "Generate symbol numbers for N student(s)?". | An edit without its own button press is silently ignored; a wrong series covers a whole schedule. | One form, one Preview, Generate disabled when inputs changed; confirmation restates schedule, prefix, first and last number. | M | High |
| UX-EXM-06 | High | Symbol Numbers and Centre Distribution render every student in one table with a form per row; each row save reloads and loses position. | Slow at scale; no way to find a student. | Paging, search, in-place save. | L | High |
| UX-EXM-07 | High | Admit cards in bulk are a ZIP of one PDF per student; "Download All" runs with whatever filters are set, with no count or busy state; the row action "Download" opens a print page. | Printing a college's cards means opening hundreds of files; an unfiltered click zips everything. | Require a schedule and show the count; one multi-page print view; rename the row action "Print". | M | High |
| UX-EXM-08 | Medium | Exam Registrations list: 10 per page, Previous and Next only, no page size, sort parameters with no control. | Unusable at volume without filters. | Shared pager and headers. | S | Medium |
| UX-EXM-09 | High | "Reset all assignments?" sits inside the green "Distribution Complete" card and also discards manual moves; "Unassign all ... can be regenerated anytime" does not say numbers may differ. | One click undoes a schedule's centre plan. | Shared dialog naming schedule, count and what is lost; move Reset away from the success card. | M | High |
| UX-EXM-10 | Medium | Schedule Create has five sections; Edit is a flat 21-field grid in another order; three fields exist only on Edit; required markers unreliable; Semester disabled with no hint. | A second trip to Edit; inactive schedules by accident. | One form partial; helper text under Semester. | M | Medium |
| UX-EXM-11 | Medium | Schedule Edit fetches the elective minimum on load and writes it into the field (`Edit.cshtml:221-228`). *(browser check)* | Editing another field may change the elective rule unnoticed. | Auto-fill only when programme or semester changes. | S | Medium |
| UX-EXM-12 | Medium | Schedule pickers have search switched off and list every schedule by id. | Long scrolls several times per run. | Enable search; richer option text. | S | Medium |
| UX-EXM-13 | Medium | Review panel: Approve is the same blue as its header while Reject is solid red; rejection asks twice and leaves the row showing "Pending". | The most-used button is least visible; misleading list. | Contrasting Approve; drop the second confirm; refresh the row. | S | Medium |
| UX-EXM-14 | Medium | Admit Cards list keeps filters in script variables; the redirect after generation passes a schedule the action ignores. | Lands on all cards after generating for one schedule. | Read and write filters in the URL. | S | Medium |
| UX-EXM-15 | Medium | Exam Centre form: ticked colleges cleared after an error; "Venue Colleges *" not validated; two long checkbox lists with no filter. | Rebuilding a centre's college list. | Preserve ticks; inline validation; filter box and select-all. | S | Medium |
| UX-EXM-16 | Medium | Centre Distribution rows show symbol number and college but not the student; Move is icon only. | Staff cannot find a named student. | Add name and registration number; search; labelled button. | S | Medium |
| UX-EXM-17 | Low | Admit card generation with no eligible forms shows a red "0 out of 0 ... missing symbol numbers"; Pending is green and Already Generated amber. Student Forms desktop table has no payment column though phone cards do; the review action is a pencil labelled "Edit"; pending chips are not links. | Misread state. | Neutral empty state; swap colours; add column; label "Review"; link chips. | S | Low |
| UX-EXM-18 | Low | Reason a schedule cannot be deleted is a `title` on a gray icon; Details mixes date formats; "Publish Results" is the first, green action on every schedule. | Touch and keyboard users never learn why. | Visible helper text; one format; de-emphasise until relevant. | S | Low |

### A.10 Grading and marks

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-MRK-01 | Critical | No draft save, autosave or leave warning; subject card click resets the grid (Top 20 item 2). | Lost marks. | Save draft, guard, saved-at indicator. | M | High |
| UX-MRK-02 | High | "Submit All" flags every row including blanks, locks nothing (existing item R4); confirm says "This will submit the entered marks for all students at once. Continue?" with no counts. | The word "submit" promises a finality that does not exist. | Confirmation with entered, blank and skipped counts; wording that matches the behaviour. See Appendix E. | S to M | High |
| UX-MRK-03 | High | `type="number" step="0.5"`: arrow keys and wheel change the value; only Enter moves on; focus auto-advances after two characters (existing item R3). *(wheel: browser check)* | Marks altered without typing; 100 and 7.5 cannot be typed through. | Text input with `inputmode="decimal"`; Up, Down and Enter move between rows; no auto-advance. | M | High |
| UX-MRK-04 | High | Only "over full marks" is validated; negatives pass; the warning toast does not say which rows. | Wrong marks saved; errors hard to find in 100 rows. | Range check; "3 errors, go to first" link; inline row message. | S to M | High |
| UX-MRK-05 | High | Clearing a cell does not clear the saved mark; rows for unverified forms are shown but skipped; the success toast counts rows. | Screen and database disagree behind a success message. | Result summary by outcome; mark skipped rows as read-only with the reason. See Appendix E. | S to M | High |
| UX-MRK-06 | High | Partial failure is reported in a toast using internal ids. | The teacher cannot tell which students failed. | Persistent list with student names and reasons; highlight those rows. | M | High |
| UX-MRK-07 | High | About six students per screen at 1366 by 768; nothing sticky; Submit above the grid; no current-row highlight; name far from the input. *(browser check)* | Constant scrolling; row slips. | Denser rows; sticky header and action bar; highlight the focused row. | S to M | High |
| UX-MRK-08 | High | Mark inputs have no accessible name; invalid state is a red border only; column hints are 10 px gray-400. | Screen-reader users hear "spin button" per cell. | `aria-label` "Theory marks for {name}"; text or icon for errors; readable hints. | S | High |
| UX-MRK-09 | Medium | Order fixed by name; no search, jump or sort. | Paper sheets are usually in roll or symbol order. | Sort by symbol number or name; search box. | S to M | Medium |
| UX-MRK-10 | Medium | Four or five cascading selects on each visit; nothing remembered; Theory mode does not prefill a college admin's college. | Repeated setup per subject. | Remember the last selection; prefill; auto-select single options. | S to M | Medium |
| UX-MRK-11 | Medium | No progress ("62 of 100 entered") on subject cards or the grid; college and schedule not shown on the grid; no loading, error or empty states. | No sense of completion or context. | Counts and context line; states for load, failure and none. | M | Medium |
| UX-MRK-12 | High | `InternalMarks/Create` is a second, different internal-marks screen, reachable only by URL; after saving it redirects to an empty page. | Users of it re-pick five selects per subject. | Redirect to the wizard, or remove. | S to M | High for its users |
| UX-MRK-13 | Low | Marks grid on phones and tablets is a wide table. | Entry on tablets is awkward. | Stacked rows below 1024 px if tablet entry is expected. | M | Low |

### A.11 Results

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-RES-01 | High | Result import: the modal stays open after "Confirm Import" and Commit is re-enabled. *(effect of a second commit: browser check)* | Users click again, unsure the import ran. | Close the modal; disable Commit; show a persistent result. | S | High |
| UX-RES-02 | High | Retotal review: Approve is the form's default action with no confirmation, so Enter approves; Reject has none either; the buttons are shown by role but enforced by permission. | A decision on a student's result made by a keystroke. | Confirmation naming the student and subject; no default submit; show by permission. | S | High |
| UX-RES-03 | High | Publish Preview does not summarise grade differences or missing registration numbers before the publish button; browser confirm; the only sign of success is a 4 s toast. | Publishing is the least reversible step and the least explained. | Checklist above the button ("3 students with differences, 2 missing numbers"); shared dialog; persistent "Published on" banner. | M | High |
| UX-RES-04 | High | Grading Scheme form posts rows as comma-joined lists, so a blank remark shifts later rows; programmes lost after an error; hint says "Hold Ctrl/Cmd" on a Select2 control. | Grade bands saved against the wrong rows. | Index the row inputs; restore selections; correct the hint. | M | High |
| UX-RES-05 | Medium | Result Records: the College filter is not applied. | The list ignores a visible control. | Apply it or remove it. | S | Medium |
| UX-RES-06 | Medium | Import page: the file input is `class="hidden"`; after an error the file must be re-chosen; row errors are below long tables; primary controls sit below explanatory cards. | Keyboard users cannot choose a file; errors are buried. | Focusable input; errors first; reorder the page. | M | Medium |
| UX-RES-07 | Medium | Exam Subject Results Create and Edit have no field messages; override fields are unexplained. | Invalid input silently returns the form. | Validation spans; one line of help per override. | S to M | Medium |
| UX-RES-08 | Medium | Preview shows "Fail" for any value that is not exactly "Pass"; GPA colour uses a fixed 2.0. | Absent or withheld would read as Fail. | Show the stored value; colour from the scheme or none. | S | Medium |
| UX-RES-09 | Medium | Grading Schemes, Result Records and Retotal lists: page size fixed at 10, sort not exposed, few filters. | Slow scanning. | Shared pager and headers. | M | Medium |
| UX-RES-10 | Low | Marksheets Index and Publish Preview are near-duplicate lists; selects auto-submit; no search within the table. | Two places for one job. | Link them clearly; explicit Load; search. | M | Low |

### A.12 Payments

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-PAY-01 | Critical | Money actions in browser dialogs (Top 20 item 3). | Wrong-row confirmation. | In-page dialog restating the payment. | M | High |
| UX-PAY-02 | High | "Verify" does not state its outcomes; on any non-success the row is not refreshed and keeps its buttons; three label sets for the same actions; the button "Failed" reads like a status. | An amount-mismatch warning vanishes in 6 s and "Confirm Paid" is the next visible option. | One label per action; outcomes in the dialog; update the row with the gateway message. | M | High |
| UX-PAY-03 | High | Timestamps stored in UTC and printed raw: no zone, no year on list rows, no BS date; date filters compare against UTC (existing item M12). | Rows cannot be matched to a student's report or a gateway statement. | One display helper: Nepal time with year and zone; same offset for filters. | M | High |
| UX-PAY-04 | Medium | "Check All Pending" is one long request behind a fixed spinner; the summary drops the per-item reason, so a mismatch is just "Failed". | Staff cannot tell which need manual review. | Progress text; Reason column; on transport error say the run may still be going. | S to M | Medium |
| UX-PAY-05 | Medium | Reconciliation Details labels status 0 "Pending" where the list says "Failed", and has no gateway history. | The decision screen has the least information. | Reuse the Payment History Details layout. | S | Medium |
| UX-PAY-06 | Medium | "Open in Reconciliation" from the lookup pages returns Not Found for settled payments. | The happy path ends in an error page. | Link to Payment History Details. | S | Medium |
| UX-PAY-07 | Medium | Lookup pages render "Rs. 0", "refunded: No" and a red "Mismatch" when the lookup itself failed; inputs have placeholders only; labels are API keys. | "Mismatch" is read as a finding. | Show the gateway card only on success; visible labels and help. | S to M | Medium |
| UX-PAY-08 | Medium | Money formatted three ways (`N0`, `N2`, `en-IN` grouping), mostly left-aligned, "Rs." repeated per cell. | Hard to compare amounts. | One helper, right-aligned, two decimals. | S | Medium |
| UX-PAY-09 | Medium | Reconciliation list has no status or gateway filter, unlabelled date inputs, and says "All payments have been processed successfully." when a search matches nothing. | A no-match reads as "nothing pending". | Reuse the History filter block; correct empty state. | S | Medium |
| UX-PAY-10 | Medium | Invoice numbers, transaction ids and gateway ids are plain text with no copy control; no row link to the gateway lookup; lookups are POST only. | Long ids retyped between three pages. | Copy buttons; "Check at gateway" link that pre-fills the lookup. | S to M | Medium |
| UX-PAY-11 | Medium | Messages expose exception text and terms such as "pidx", "closed as terminal" and paisa. | Finance staff cannot act on them. | Plain wording with a next step; amounts in rupees. | S | Medium |
| UX-PAY-12 | Low | History Details shows raw subject id lists and an always-open request payload above the timeline; Bill Title form has no currency unit and unexplained fields. | Noise where a decision is made. | Collapse technical detail; units and hints. | S | Low |
| UX-PAY-13 | Medium | Ten-column tables with Actions last and no wrap. *(browser check)* | At 1366 px with the sidebar open, Verify and Confirm Paid may be off screen. | Merge columns; sticky Actions column or a row menu. | S to M | Medium |

### A.13 Reports

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-RPT-01 | High | Seven placeholder reports (Top 20 item 13). | Dead end. | Hide or mark unavailable. | S | High |
| UX-RPT-02 | High | Attendance Sheet has no centre filter, and with "All Colleges" the letterhead prints the first student's college over a list of every college. | An official hall document carries the wrong heading. | For this report make College a required choice, or page-break per college with its own heading; show college and centre on the summary. | M | High |
| UX-RPT-03 | Medium | Exam Schedule is required but unmarked and defaults to "All"; submitting without it shows no message; Clear goes to the landing page; zero students still offers an empty printable sheet. | Silent failure. | Marker, inline message, Clear that stays, explicit "No eligible students". | S to M | Medium |
| UX-RPT-04 | Medium | Attendance print: header is white on dark (needs "Background graphics"); "Date" is the print date, unlabelled; letterhead reads "Responded of Examination"; no page numbers; signatures only after the last row. *(print: browser check)* | Sheets are misread in the hall. | Print-safe header; "Printed on" and a blank "Exam date"; fix wording; page footer. | S to M | Medium |
| UX-RPT-05 | Low | Subject Triplicate renders all colleges inline with no busy state on export; tile descriptions are circular ("Marks Foil: Individual marks foil"); names differ between tile, heading and tab. | Slow page; unclear purpose. | Busy state; collapse groups; one name and one purpose line per report. | S to M | Low |

### A.14 Student records

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-REG-01 | Critical | Bulk Enroll hidden selection (Top 20 item 4). Also: the selection is wiped before the server can reject a missing semester. | Wrong enrollments; lost selection. | Scope and show the selection; keep it until success. | S to M | High |
| UX-REG-02 | High | Delete on Colleges and Semester Enrollments lists calls an undefined `deleteRecord` (`Areas/Colleges/Views/Colleges/Index.cshtml:181, 263`; `Areas/Students/Views/SemesterEnrollments/Index.cshtml:214, 279`). | The button silently does nothing. | Restore the handler through the shared dialog. | S | High |
| UX-REG-03 | High | Admission Create has no Active field and the entity defaults to inactive; Bulk Enroll lists only active admissions. *(end-to-end: browser check)* | A newly admitted student cannot be found for enrollment. | Active ticked by default; show status on the list; say on Bulk Enroll that inactive admissions are excluded. | S | High |
| UX-REG-04 | High | Registration Edit replaces all qualification rows on save; the existing document is neither shown nor kept. | Each edit discards uploaded certificates. | Show the current document per row with view and replace; keep unless replaced. See Appendix E. | M | High |
| UX-REG-05 | High | After a server error guardian, address and qualification input come back empty; a blank Board or non-numeric Ward throws after the record is inserted. | Re-entry of the longest form (30 inputs plus 7 per qualification), and duplicates on retry. | Restore posted values; numeric Ward; required Board in the row; summary at top. | M | High |
| UX-REG-06 | High | Registration delete: "Are you sure you want to delete this registration?" in front of removal of guardians, qualifications, vouchers, payment logs and the admission. | Payment history lost to a mis-click on a dense icon row. | Dialog naming student and number and listing what goes; type-to-confirm when payments exist. | S to M | High |
| UX-REG-07 | High | Student Excel import sits inside the collapsed Filters panel, with no template or column guide; row errors are one 6 s toast; valid rows are already saved; missing emails are invented. | A whole intake loaded blind. | Visible Import panel: template, rules, persistent result with per-row reasons, clear statement of what was saved. | M | High |
| UX-REG-08 | High | Admission "Link Existing Student Registration" fills only empty fields, so choosing a second student keeps the first one's details; Enter in the search box submits the form. | Two students mixed in one admission. | Replace on re-select (or ask); Clear resets filled values; Enter searches. | S to M | High |
| UX-REG-09 | High | No links between Registration, Admission and Enrollment (Top 20 item 11). | 13 fields typed twice; three searches. | Action links and prefill. | M | High |
| UX-REG-10 | High | Enrollment Edit, Details and Delete show only an optional roll number and the semester. | Risk of editing the wrong student's payment or result status. | Header card: name, registration number, programme, college, year, semester. | S | High |
| UX-REG-11 | Medium | Registration Create and Edit differ: photo and signature only on Edit, no preview; Edit has no back link; Create's button says "Save changes"; Details shows fields neither form can edit. | A second visit to add the photo. | One form partial; uploads on Create with preview and limits. | M | Medium |
| UX-REG-12 | Medium | Admission form is a flat 18-field grid with no groups or back link; Details omits DOB, gender, contact and academic year. | Entered data cannot be checked without opening Edit. | Group fields; show all captured fields on Details. | S to M | Medium |
| UX-REG-13 | Medium | Registration list forgets search, six filters and page on return; Approve and Reject buttons are coded but can never appear. | Batch work restarts each time. | URL state; real name link; remove dead buttons. | M | Medium |
| UX-REG-14 | Low | Phone, email, ward, fee and credit inputs are plain text with no type, length or hint. | Errors found only on submit. | `type="email"`, `type="tel"`, `inputmode`, `maxlength`, hints. | S | Low |

### A.15 Colleges and subjects

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-SUB-01 | Medium | "Create Subject Offerings" loads the whole curriculum; removing a card and saving archives that offering with no confirmation. | An accidental X removes a subject from a curriculum. | Rename "Manage curriculum subjects"; mark removed cards with Undo; review step listing added, changed and removed. | M | Medium |
| UX-SUB-02 | Medium | Offerings list shows nothing until three filters and Search; saving returns to that empty list; Curriculum Version Details mentions a "Manage Subjects" control that is not there. | Users cannot get back to what they just saved. | "Manage subjects" on the version; return with filters. | S | Medium |
| UX-SUB-03 | Medium | Compulsory, Theory, Practical, Internal and Active are buttons drawn as checkboxes with an 8 px tick and no state; search results are clickable divs. | Not operable by keyboard; state unreadable. | Native checkboxes (as the Edit screen already uses); buttons in a listbox pattern. | M | Medium |
| UX-SUB-04 | Medium | Copy Curriculum Version does not say how much will be copied; the precondition is in small gray text; the year is not marked required. | A bulk copy made on faith. | "N subjects across M semesters will be copied"; visible notice; marker. | S | Medium |
| UX-COL-01 | Medium | Colleges: empty values print "?"; Delete page lists District, Local Level and Tole twice; Create is pink with different section styles from Edit; no link to the college's programmes. | Looks broken; siblings differ. | "Not set"; remove duplicates; one form partial; "Programs (n)" link. | S to M | Medium |
| UX-COL-02 | Medium | College Programs list is an accordion with every college closed; on Create the college change handler is bound to a Select2-enhanced select. *(handler: browser check)* | A search result still needs a click to reveal; existing programmes may not load. | Auto-expand on search; bind through Select2's event. | S to M | Medium |
| UX-COL-03 | Medium | College Manage Permissions: the only Save is after all groups; "Select All" does not reflect group state. | Unsaved changes abandoned unnoticed. | Sticky Save bar with change count; tri-state group box. | S to M | Medium |

### A.16 Administration and configuration

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-ADM-01 | High | Restore is a small amber button between Download and Delete, guarded by `confirm()` whose text says "All unsaved changes will be lost" (`Areas/Core/Views/BackupRestore/Index.cshtml:87-90`). Existing item H5 advises removing restore from the interface on the current hosting. | The wording understates loss of all data since the backup. | If the action stays: dialog with backup name, date and age, typed confirmation, danger button set apart, persistent result. | M | High |
| UX-ADM-02 | High | Tenant delete uses the generic confirm while removing the tenant's faculties; a Delete page with dependency counts exists but is unlinked; Reset Password and Delete are adjacent red icons. | A tenant removed by a mis-click. | Link the existing page; separate the icons. | S | High |
| UX-ADM-03 | High | Role Create's validation summary is commented out and Edit has none; a duplicate name re-renders silently. Delete is offered on built-in roles. No link from a role to its permissions. | Silent failure; system roles one click from deletion. | Restore the summary; hide Delete on system roles; add a Permissions action. | S | High |
| UX-ADM-04 | High | Permission matrix: hundreds of checkboxes, no change indicator, no leave warning, Save at the bottom; status filter and "Select All" reflect saved state, not ticked state. | An accidental tick is saved unnoticed; Select All can clear a full group. | Sticky Save with "3 added, 1 removed"; live filter; tri-state Select All with group names. | M | High |
| UX-ADM-05 | High | A non-SuperAdmin sees only permissions they hold, but Save replaces the role's whole set. | Hidden permissions are removed without warning. | At minimum show "N permissions on this role are not shown". See Appendix E. | S for the notice | High |
| UX-ADM-06 | High | College Admin Assignments Edit renders the required Subject select with only a placeholder; the Active column is an icon with no text; the screen has no menu entry. *(browser check)* | The form cannot be saved. | Mirror Create's loader with current values, or retire the screen. | S to M | High if used |
| UX-ADM-07 | High | "Create All Matching (N)" starts creating N student logins on one click, beside "Create Selected Users"; filters unlabelled; selection cleared on page change; failures reported as a count. | A bulk action started by mistake. | Confirmation with count and filters; labels; list of failed rows with reasons. | S | High |
| UX-ADM-08 | High | Audit Log opens filtered to Activity under a subtitle about changes; change rows show "Updated, N field(s)" with no record or field names; "Back to List" resets filters; list times are unlabelled UTC; values are non-wrapping pills and raw JSON. | "Who changed X" takes two clicks per candidate row. | Record and field names in the row; visible Type switch; keep filters; Nepal time; wrap and pretty-print. | M | High |
| UX-ADM-09 | Medium | Role is assigned on Assign Roles, scope (college or faculty) on Edit, with no prompt between them. | A college admin left with no college. | Show the scope field inline when a scoped role is ticked. | M | Medium |
| UX-ADM-10 | Medium | Reset Password success reloads the same open form with a 4 s toast; a generated password not yet copied is gone. | Admin unsure it worked. | Close the form; persistent confirmation naming the user. | S | Medium |
| UX-ADM-11 | Medium | Users list: status toggle is an icon-only post with no confirmation and ends the user's sessions; active shows a red icon; a filtered-empty list says "No users yet". | One-click lockout; wrong empty state. | Confirm by name; neutral switch with text; "No matches" with Clear. | S | Medium |
| UX-ADM-12 | Medium | Program Semesters: heading and filter refer to "Academic Year" though everything is one group; switching programme discards ticks; "Assign Semesters" is an icon among four; "Create semesters first." has no link. | Lost ticks; next step hidden after creating a programme. | Remove the stale filter; warn on switch; offer the step after Create; link. | S | Medium |
| UX-ADM-13 | Medium | Notices editor is a mono textarea "HTML supported" with no preview or counter; list has two serial columns. | Staff publish to students blind. | Preview toggle; counter; remove the duplicate column. | M | Medium |
| UX-ADM-14 | Medium | Tenant Reset Password fails with "No admin user found" when the tenant email differs from the admin login; Controller Signature upload input is hidden and unreachable by keyboard, and old and new images both show. | Dead end; unclear which image will be used. | Show which account will be reset or disable with a reason; focusable input; replace the preview. | S | Medium |
| UX-ADM-15 | Low | Dead or duplicate screens: `Views/Provinces`, `Views/Districts` (no controller), `Views/Dashboard/Index.cshtml` (unreachable, with fake data), eight Details views with no action, `Admin/ManagePermissions`. | Fixes land in one copy; risk of wiring up the wrong one. | Delete. | S | Low |
| UX-CFG-01 | High | SMTP, eSewa, Khalti, ConnectIPS and GumpNow Edit forms render the secret empty and required. | Any edit needs the secret; a typo breaks email or payments. | "Leave blank to keep the current value"; reveal toggle. See Appendix E. | S per form | High |
| UX-CFG-02 | Medium | SMS API key is a plain text input pre-filled on Edit; Faculty "Admin Password" is plain text; the temporary password banner disappears on refresh with no copy. | Secrets visible over the shoulder; password lost. | One secret field control (masked, reveal, copy); persistent banner. | S | Medium |
| UX-CFG-03 | Medium | Test-send pages are not linked from any configuration screen, return to Home, clear the form and show the result as a toast with raw exception text. | Testing a configuration is a hunt. | "Send test" on the configuration page; keep values; inline result. | S to M | Medium |

### A.17 Responsiveness

| ID | Sev | Issue | Why it affects users | Recommended improvement | Effort | Impact |
|---|---|---|---|---|---|---|
| UX-RSP-01 | Medium | 31 table views only scroll sideways; 7 have no small-screen handling. Widest: Marksheet (19 columns), Payment Reconciliation, Symbol Number Generation and the marks wizard (15). | Operational screens are hard to use on tablets at college desks. | Stacked rows below 1024 px for the tables used on tablets. | L | Medium |
| UX-RSP-02 | Medium | Lists switch from cards to a 10-column table at exactly 1024 px, where the sidebar is also open. *(browser check)* | Horizontal scroll on small laptops. | Switch at 1280 px, or merge columns. | S to M | Medium |
| UX-RSP-03 | Low | Several form cards keep 32 px padding on phones; cards with a fixed right column squeeze the text; the entrance five-step header does not shrink. | Cramped content. | `p-4 sm:p-8`; stack below 640 px; "Step 2 of 5" on phones. | S | Low |

---

## Appendix B: The seven perspectives

Ids in Appendices B and C are shown without the `UX-` prefix.

| Perspective | Maps to | What works | Main friction (ids) |
|---|---|---|---|
| Student | Student role | Short journeys; card layouts; one-tap admit card PDF; clear empty states | Pay Now under verification (`STU-01`); outcome pages that blank on refresh (`STU-02`); re-exam checkboxes and Apply Again on phones (`STU-03`, `STU-04`); profile photo limits (`STU-05`); password recovery (`AUTH-01`) |
| Faculty member (marks entry) | FacultyAdmin, CollegeAdmin or custom role | One wizard for theory, practical and internal; Preview with "x of y entered" | No draft save (`MRK-01`); input and validation hazards (`MRK-03` to `MRK-05`); six rows per screen (`MRK-07`); setup repeated per subject (`MRK-10`) |
| Department staff (curriculum, records) | FacultyAdmin or CollegeAdmin | Change summary on the offerings Save button; registration list with loading and error states | Three unlinked student steps (`REG-09`); lost input on errors (`REG-05`); silent archive of offerings (`SUB-01`); import hidden (`REG-07`) |
| Examination staff | FacultyAdmin or custom role | Prerequisite counts before bulk actions; symbol number preview | Pipeline not linked (`EXM-02`); unpaged tables (`EXM-06`); admit card printing (`EXM-07`); vague bulk confirmations (`EXM-09`); placeholder reports (`RPT-01`) |
| College administrator | CollegeAdmin | Scope warning when no college is linked; mobile cards | One-at-a-time approvals (`EXM-01`); dashboard with no queue link (`DSH-01`); Bulk Enroll (`REG-01`, `REG-03`) |
| University administrator | FacultyAdmin | Permission-aware menu; payment history with timeline | Payment dialogs (`PAY-01`, `PAY-02`); UTC timestamps (`PAY-03`); publish preview (`RES-03`); export labels (`XC-08`) |
| System administrator | SuperAdmin | Reset Password control; masked secrets on Details | Restore and tenant delete (`ADM-01`, `ADM-02`); permission matrix (`ADM-04`, `ADM-05`); secrets retyped (`CFG-01`); audit log (`ADM-08`); 18 menu sections (`NAV-05`) |

Staff on custom roles (finance, exam section) additionally land on the Student dashboard (`NAV-04`).

**Step counts derived from code**

| Task | Today |
|---|---|
| Student: sign-in to exam form paid (returning) | 6 screens plus the gateway, 6 to 7 taps |
| Student: same, first time (forced password change, incomplete profile) | about 11 screens, 14 to 16 taps |
| Student: sign-in to admit card | 3 screens, 3 to 4 taps |
| Public: entrance application | 8 screens |
| College admin: sign-in to the approval queue | about 9 clicks, 3 page loads, still not filtered to pending |
| College admin: approve 500 forms | about 1,500 clicks, 500 reloads |
| Exam staff: create a schedule | about 17 clicks plus typing; three fields need a second visit to Edit |
| Exam staff: symbol numbers, centres, admit cards for one college | about 24 clicks; schedule selected 4 times |
| Teacher: marks for one subject, 100 students | 11 to 13 clicks, about 200 keystrokes, nothing saved until the end |
| Finance: resolve one stuck payment manually | 7 clicks and 3 browser dialogs |
| Staff: register one student | 30 fixed inputs plus 7 per qualification; admission then repeats 13 of them |
| Admin: change one permission | 6 actions, 3 page loads |
| Admin: find who changed a record | at least 7 actions, plus 2 per row inspected |

## Appendix C: Responsiveness by screen size

| Width | Assessment | Main issues |
|---|---|---|
| 1920 px desktop | Usable, wasteful | Forms and detail pages have no maximum width (`SH-03`); section grids stop at three columns |
| 1366 px laptop | Main staff device; tightest fit | Ten-column tables with the sidebar open (`RSP-02`, `PAY-13`); about six marks rows per screen (`MRK-07`); Save buttons below long pages (`ADM-04`) |
| 768 to 1023 px tablet | Card layouts on 55 list views; operational screens not adapted | Symbol numbers, distribution, schedule subject grid, marks grid scroll sideways (`RSP-01`); four-column registration form from 768 px |
| 360 to 430 px phone | Student portal good; staff screens partial | 14 px root (`VIS-02`); re-exam and Apply Again (`STU-03`, `STU-04`); entrance form (`ENT-01`, `ENT-02`); zoom disabled on sign-in (`A11Y-07`); shell height (`SH-01`) |

All four need confirmation in a browser.

## Appendix D: Heuristic evaluation

Rating: 0 no problem, 1 cosmetic, 2 minor, 3 major, 4 severe.

| Nielsen heuristic | Rating | Basis |
|---|---|---|
| 1. Visibility of system status | 3 | Transient toasts; a submit guard in only 15 files against 273 post forms; static "System Status"; no progress in marks entry |
| 2. Match with the real world | 3 | Raw property names; internal ids; UTC times; BS and AD handled inconsistently; "pidx", "closed as terminal" |
| 3. User control and freedom | 3 | No draft in marks entry; no undo for archive or reset; Back loses filters; forced reload after each approval |
| 4. Consistency and standards | 4 | Ten accent colours; three filter models; three paging patterns; five submit labels; two delete patterns; terminology drift |
| 5. Error prevention | 4 | Unnamed confirmations on irreversible actions; Pay Now under verification; hidden bulk selection; number inputs that change on scroll; Active unticked by default |
| 6. Recognition rather than recall | 3 | No breadcrumbs; schedule re-selected four times; active filters hidden; student not identified on enrollment edit |
| 7. Flexibility and efficiency | 3 | No bulk path for approvals; no remembered selections; palette exists but is not advertised; no keyboard model in the marks grid |
| 8. Aesthetic and minimalist design | 2 | Clean base; duplicated counts on dashboards; technical payloads at full prominence; very small text |
| 9. Help users recover from errors | 4 | Errors vanish; forms lose input; wrong error cause on schedule Create; exception text shown |
| 10. Help and documentation | 3 | No field help on configuration forms; import has no template or rules; report purposes not stated |

Cognitive load is highest where the user must remember context the screen has dropped (selected schedule, active filter, which student) and where one screen carries several separate forms (Symbol Number Generation).

## Appendix E: Findings that touch logic

These are recorded because the screen gives the user no cue. The recommendation in this report is limited to the cue. Whether the behaviour itself changes is the owners' decision.

| ID | What the interface hides | Minimum change within scope | Decision needed |
|---|---|---|---|
| UX-ADM-05 | Saving a role's permissions replaces permissions the editor cannot see | Notice with the hidden count | Whether save should preserve hidden permissions |
| UX-CFG-01 | Secret fields are required on Edit | Guidance text | Whether a blank secret keeps the stored value (small server change) |
| UX-MRK-02 | Submit flags all rows and locks nothing (existing R4) | Confirmation with counts and accurate wording | Whether submit should lock |
| UX-MRK-05 | Cleared cells keep the saved mark; unverified rows are skipped | Result summary and read-only skipped rows | Whether a clear action should exist |
| UX-REG-04 | Edit replaces qualification rows and drops documents | Show the current document | Whether existing documents are kept |
| UX-ENT-05 | Payment method choice is ignored | Show only the working method | Whether other methods are supported |
| UX-RPT-01 | Seven reports are not implemented | Hide or mark unavailable | Which reports will be built |
| UX-EXM-01 | Approval is per form | Filter, page size, approve-and-next | Whether several forms may be approved in one action |
| UX-ADM-01 | Restore is offered though H5 advises removing it | Stronger confirmation | Whether the action stays in the interface |
| UX-ADM-14 | Tenant reset looks up the admin by tenant email | Show which account or disable with a reason | Whether the lookup changes |

## Appendix F: What works well and should be kept

- **Single menu source.** `Navigation/AppMenu.cs` drives the sidebar and the Ctrl+K palette, with aliases such as "stuck" and "hall ticket".
- **Permission-gated actions** across almost all modules, and a plain-language banner when an account has no college or faculty linked.
- **Table plus card layouts** on 55 list views, with text-labelled actions on the cards.
- **Status badges** with icon and text, not colour alone.
- **Toasts** with `aria-live` and reduced-motion support.
- **User Reset Password control**: reveal, copy with feedback, generate, target user summary. Use it for every password and secret field.
- **Program semester assignment**: group select-all with an indeterminate state and a live count. Use it as the model for the permission matrix.
- **Tenant Delete page**: dependency counts with Delete disabled when blocked. It only needs linking.
- **Payment History**: labelled filters kept through paging, a gateway response timeline, an "already settled" state.
- **Gateway lookup pages**: verdict banner in plain language, gateway and local record side by side.
- **"Check All Pending"**: pre-flight list and a per-payment result summary.
- **Admit card generation** and **symbol number preview**: prerequisite counts before the bulk action, with the number on the button.
- **Exam schedule Create**: the submit guard with a "Creating..." state. This is the pattern for the shared script.
- **Exam schedule Edit**: BS to AD conversion. This is the pattern for the shared date control.
- **Registration list**: debounced search, loading, error and empty states. **Registration Edit**: sequence-guarded dependent selects.
- **Marks wizard Preview**: "x of y entered", flags over-full-marks rows, exports the unsaved grid.
- **Result import**: staged progress, a statistics summary, a downloadable error report, a styled confirmation with real counts.
- **Student portal**: 16 px inputs and 48 px controls on sign-in, sticky total bar and bottom sheet on fee payment, rejection reason shown inline, a one-tap admit card PDF.
- **Dependency-aware delete messages** that name what blocks the delete.

## Appendix G: Items to confirm in a browser first

1. Entrance form: whether District and Local Level populate and steps advance (`UX-ENT-01`, `UX-ENT-02`).
2. Schedule Details: whether the Batch and Centre dropdowns have options (`UX-EXM-03`).
3. Printing from inside the shell: "Print All" marksheets and the nine PrintPdf views (`UX-SH-01`, `UX-XC-09`).
4. College Admin Assignments Edit: whether it can be saved (`UX-ADM-06`).
5. "Active" default on Create forms, and whether a new admission appears in Bulk Enroll (`UX-XC-14`, `UX-REG-03`).
6. Result import: what a second click on Commit does (`UX-RES-01`).
7. Schedule Edit: whether the elective minimum changes on load (`UX-EXM-11`).
8. Marks grid: rows per screen at 1366 by 768, and mouse-wheel behaviour (`UX-MRK-07`, `UX-MRK-03`).
9. Phone layouts: Apply Again, re-exam checkboxes, shell height under the browser bar (`UX-STU-04`, `UX-STU-03`, `UX-SH-01`).
10. Payment Reconciliation at 1366 px: whether the Actions column is visible (`UX-PAY-13`).
11. Measured contrast for the computed failures, and a keyboard and screen-reader pass over sign-in, exam form payment, marks entry and form approval.

## Appendix H: Measurements

**Contrast (computed, WCAG relative luminance)**

| Pair | Ratio | AA normal text (4.5:1) |
|---|---|---|
| gray-400 on white | 2.60 | Fail |
| gray-300 on white | 1.47 | Fail |
| placeholder `#9ca3af` on `#f9fafb` | 2.43 | Fail |
| gray-500 on white | 4.84 | Pass |
| gray-500 on gray-100 | 4.39 | Fail |
| gray-600 on gray-100 | 6.87 | Pass |
| white on amber-500 | 2.15 | Fail |
| white on amber-600 | 3.19 | Fail |
| white on green-600 | 3.22 | Fail |
| white on orange-600 | 3.59 | Fail |
| white on cyan-600 | 3.60 | Fail |
| white on teal-600 | 3.66 | Fail |
| white on emerald-600 | 3.67 | Fail |
| white on red-600 | 4.76 | Pass |
| white on blue-600 | 5.26 | Pass |
| white on purple-600 | 5.53 | Pass |
| white on indigo-600 | 6.44 | Pass |
| red-600 on red-50 | 4.36 | Fail |
| amber-600 on amber-50 | 3.08 | Fail |
| header blue-200 at 90% on blue-700 | 4.17 | Fail for small text |
| sidebar blue-200 on its gradient | 4.90 to 7.82 | Pass |
| badge pairs (700 on 100: green, red, blue, yellow, amber, teal, orange, cyan) | 4.50 to 5.59 | Pass |
| input border gray-200 on white | 1.24 | Fail 3:1 (non-text) |

**Counts across 446 views**

| Measure | Count |
|---|---|
| `aria-label` | 10 in 7 files |
| Any `aria-*` | 28 in 13 files |
| `role="dialog"`, `aria-modal`, `aria-expanded`, `aria-current`, `aria-sort`, `aria-describedby`, `aria-invalid` | 0 each |
| `<th>` with `scope` | 0 of 905 |
| `<caption>` | 0 of 140 tables |
| Images with `alt` | 52 of 52 |
| Labels without `for` or `asp-for` | 351 of 1,074 |
| Inputs, selects and textareas without a programmatic name | 135 of 922 |
| Browser `confirm()` | 109 in 94 files |
| Browser `prompt()` | 6 in 3 files |
| `javascript:void` anchors | 91 in 47 files |
| Inline `onclick` | 277 in 107 files |
| Text at 8 to 11 px | 219 in 46 files |
| `text-gray-400` | 595 in 159 files |
| Sticky positioning | 11 in 5 files |
| Breadcrumbs | 0 |
| `beforeunload` guards | 0 |
| Post forms with a submit guard | 15 files of 273 forms |
| Lists with the pager hidden on one page | 50 of 70 |
| Lists with "?" as the sort indicator | 18 |
| Table views with a card layout | 55 of 93 |
| PrintPdf views rendering inside the shell | 9 of 40 |
| Raw property-name labels | 49 in 25 files |
| Delete pages not linked from their list | 43 of 45 modules |
