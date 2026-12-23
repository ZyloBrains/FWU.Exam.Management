# P3 · The result confirmation lock

FWUEMIS marked a form's result final with `IsResultConfirm` and a `ResultConfirmDate` (172,915 forms carry it), and its grade updates skipped confirmed forms. The new application had no such lock: after a result was published, a marks save, a marks sheet upload, a result import or the raw result editor could still change the marks behind it, and a republish silently rewrote the published records. An exam form now has `IsResultConfirmed`, with the date and the user. Publishing confirms every form it publishes. While a form is confirmed, nothing that would change its marks or its result goes through, and the schedule and college cannot be published again. Unlock, a new permission, clears the lock and keeps the published records so the office can correct the marks and publish again.

This is the third item of the rule-parity work (Phase 7 of the roadmap). It sits on top of P1 and P2.

## What changed

- **Exam form.** `IsResultConfirmed`, `ResultConfirmedDate`, `ResultConfirmedByUsername` on `ExamRegistration`. The Phase 5 import maps FWUEMIS `IsResultConfirm` and `ResultConfirmDate` onto them.
- **Publishing** (`PublishResultsService.PublishResultsAsync`) refuses the schedule and college while any of its forms is confirmed, and after writing the result records marks every published form confirmed with the date and the publishing user.
- **Lock without publishing** (`ConfirmResultsAsync`, button "Lock results"): for results that were published outside this system (151,100 records in production), which this system refuses to publish. It confirms every cleared form of the schedule and college and writes no record.
- **Unlock** (`UnconfirmResultsAsync`, button "Unlock results", permission `results.unconfirm`): clears the lock on every form of the schedule and college and keeps the published records. The page shows the button only to users who hold the permission; the action checks it again. Both lock and unlock are written to the audit log, unlock with Warning severity.
- **Marks entry** (theory, practical, internal, college internal marks form) and the **college marks sheet upload** refuse a confirmed form's row with `ResultConfirmationRules.LockedMessage` and save the other rows. **The result import** reports the row as an error on both validation paths, unless the row is already imported and writes nothing, and checks once more inside the commit transaction. **The raw result editor** refuses create, update and delete for a confirmed form and shows the message on the form.
- **Publish Results page.** A banner with the number of confirmed results; the Publish button is replaced by "Results confirmed (n)" plus Unlock for those allowed; a lock icon on each confirmed student's row; "Lock results" next to "Publishing not available" for results published elsewhere.
- **Permission** `results.unconfirm` ("Unlock Confirmed Results", group results), granted to SuperAdmin and FacultyAdmin by the development seeders and by the production script; not to CollegeAdmin.
- **Database.** Migration `20261223200433_AddResultConfirmationLock`: three columns on `ExamRegistrations`, the flag `NOT NULL DEFAULT 0`. No existing form is locked by the script.

## Why this way

- **Publishing is the confirmation.** In this system a result becomes visible to the student when it is published, which is when the office has checked it. A separate "confirm" click after every publish would be forgotten; a lock that follows publishing cannot be.
- **Unlock keeps the records.** Deleting the published records on unlock would make a student's result vanish while the office works. The records stay until the office publishes again, which overwrites them and locks again. The publish preview already shows stored and recalculated results side by side, so the office sees what the republish will change.
- **Lock without publishing, for imported results.** Those results cannot be published here (R10), so without a separate lock they would stay editable for ever. Lock confirms their forms; Unlock works the same way for them.
- **Already imported rows pass.** A repeated workbook that writes nothing still attaches students to forms (I1); refusing its rows for confirmed forms would block that for no gain.
- **Per-form, not per-schedule.** FWUEMIS confirmed per form, and a form unlocked by hand later (Phase 5 carries the legacy flag) must not unlock its whole schedule.

## How it was checked

`ResultConfirmationLockTests`, 10 cases: publishing confirms every published form with date and user; publishing is refused while any form is confirmed and writes nothing; unlock clears the lock, keeps the records and lets a republish lock again; unlock with nothing confirmed reports it; lock without publishing confirms every cleared form and writes no record, and a second lock changes nothing; a theory marks save refuses the confirmed form, names it, and saves the other student; after unlock the save goes through; the raw editor refuses update, delete and create for a confirmed form and still edits an unconfirmed one; the import rejects a confirmed form's row and accepts an identical already-imported row; the permission exists and is granted to SuperAdmin and FacultyAdmin only.

`PublishResultsMarksheetTests` constructs the controller with the two new dependencies (a test permission service that grants everything and the test audit writer).

The full suite with the CI filter has 849 tests at this commit, all passing. The solution builds.

Both production scripts were run on a throwaway database with the two tables and three roles: three columns, both rows reading unconfirmed, one permission row, two grants; a second run changed nothing. Then on the local copy of production: columns added, 0 forms confirmed, 2 grants.

## Deploying it

Run both scripts before the new code goes out, as one file each, against the production database:

1. `FWU.Exam.Management.Infrastructure/Data/Migrations/20261223200433_AddResultConfirmationLock.sql`: the three columns and the history row. Changes no row; locks nothing.
2. `Migrations/Prod_AddResultsUnconfirmPermission.sql`: the permission and its two grants. Adds at most three rows.

Both set their own session options and are safe to run twice. The old code does not read the columns, so it keeps working after the scripts.

After the deploy, nothing is locked until the office publishes a schedule and college, or clicks Lock results on one published outside this system. The office may want to lock the 151,100 imported results schedule by schedule once it has checked them; Phase 5 of the roadmap then sets the lock from FWUEMIS `IsResultConfirm` for the forms it imports.

## Left open

- `DNS` (see P2): once the office defines it, it becomes an office-set result status that this lock protects.
- A locked form's published record can still be deleted through Exams › Result Records by a user with `resultrecords.manage`. That page edits the published record, not the marks, and is unchanged here; it is worth the same lock when the certificate register (item 5) is built.
