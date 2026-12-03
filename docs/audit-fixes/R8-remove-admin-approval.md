# R8 · The admin approval step on exam forms is removed, and the college's step is called "Approved" everywhere

An exam form went through two approvals. The college verified it (Pending to CollegeVerified, shown as "Approved"), and then the faculty office could give it a "Final Approve" (CollegeVerified to AdminVerified). Nothing after that waited for the second step: symbol numbers, exam centres, admit cards, marks and publishing all accept a college-verified form. Production had 110,649 college-verified forms and 2 admin-verified ones on 3 December 2026. The user asked for the step to be removed if that would not harm existing data.

## What changed

- **The "Final Approve" button is gone** from the Student Exam Forms list (desktop and mobile rows) and from the form review panel.
- **The action behind it is gone**: `ExamRegistrationsController.Approve`, `IExamRegistrationService.ApproveExamRegistrationAsync` and the `CanAdminApprove` flag on `ExamFormAdminDto`.
- **The status dropdown** on the exam office's create and edit pages no longer offers AdminVerified, except on a form that already has it (`Web/Helpers/RegistrationStatusOptions.cs`).
- **The permission `examregistration.approve` stays.** It still decides who may set a form's status directly on those pages. Its description in code now says so ("Set Exam Registration Status"). Permission descriptions already stored in a database are not changed by this.

Not changed: college verification, rejection, and everything after verification.

### One name for the college's step

The college's step was "Verify" in some places and "Approve" or "Approved" in others. Most screens already said "Approved" (the status badges, the review panel's button, the success message), so that is now the one name:

- **Status names** are on the enum (`[Display(Name = ...)]` on `RegistrationStatus`): CollegeVerified shows as "Approved". `RegistrationStatusOptions.Label` reads them, and the status dropdown uses them too, instead of raw names such as "CollegeVerified".
- **Raw names replaced** on the exam form Delete page, the read-only status on the Edit page, the printable list, and the CSV and Excel exports. The exports' Status column now says "Approved" where it said "CollegeVerified".
- **Wording changed**: "Verified By" and "Verified Date" on the form details page are now "Approved By" and "Approved Date". The symbol number page says "No exam forms approved by the college for this schedule" and "Every approved student". The admit card generation page drops "(Status = Approved)". The publish preview says "awaiting college approval". The student's empty Admit Cards page says the card appears "after your college approves your exam form and the exam office issues the admit card".

Code names (`CollegeVerified`, the `Verify` action, the `examregistration.verify` permission, the `VerifiedByUsername` column) are unchanged, so no data, URL or permission changes.

## Why this way

- **Existing data is left alone.** The enum value `AdminVerified = 3` and the columns `AdminVerifiedByUsername` and `AdminVerifiedDate` stay, so there is no migration and no script. The two admin-verified forms in production keep their status, their "Admin Verified" badge and their approval trail.
- **Those two forms keep working.** `RegistrationStatusRules` still counts AdminVerified as cleared, so they still get symbol numbers, admit cards, marks and published results. As before, they cannot be rejected and their subjects cannot be changed; both were already the case once a form was admin-verified.
- **The dropdown keeps the option for a form that has it.** Without it, opening one of those two forms in Edit and saving would quietly change its status to the first option in the list, Pending.

## How it was checked

- `RegistrationStatusOptionsTests`, 13 cases: AdminVerified is not offered for a new form or a form in another status, it is offered for a form that already has it, an admin-verified form is still cleared, and each status has its on-screen name (CollegeVerified is "Approved"; a value with no name shows as its number).
- Removed `ApproveExamRegistrationAsync_SetsAdminVerifiedAndApprovalTrail` and the two `CanAdminApprove` assertions, which tested the removed step.
- The full suite: 621 pass, plus the 3 known `KnownFailure` tests (H19), which were not run.
- Not seen in a browser: the changed pages. The views compile.

## Deploying it

- No database change and no settings.
- Faculty office users will no longer see "Final Approve". Nothing they do afterwards depends on it.
- Anyone who filters the exam form exports by the Status column should look for "Approved" instead of "CollegeVerified".

## Left open

- Nothing for this item.
