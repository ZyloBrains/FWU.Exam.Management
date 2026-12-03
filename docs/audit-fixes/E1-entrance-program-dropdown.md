# E1 · Entrance program drop-downs show program names

Two program select lists in `EntranceController` took their option text from a property the items do not have, so the drop-down could not show program names. Both now read `Name`.

## What was wrong

`EntranceController` built two program lists with `new SelectList(selectLists.Programs, "Id", "ProgramName", ...)`: in `AdminList` (`ViewBag.ProgramIdList`, the program filter on the admin entrance applications list) and in `PopulateStepSelectListsAsync` (`ViewBag.ProgramId`, filled for the `ApplyStep` actions). The items are `SelectOption` objects with `Id` and `Name`; `EntranceExamApplicationService` copies `Program.ProgramName` into `Name`. They have no `ProgramName` property, so the drop-down could not show program names. This is not an audit item; it was found during a live check of the entrance pages.

## What changed

Both calls now use `"Name"` as the text field. Nothing else changes. `ApplyStep.cshtml` does not render `ViewBag.ProgramId` today (the program comes from the voucher and is posted in a hidden field), so the change users see is in the `AdminList` program filter.

## Why this way

`SelectOption` exposes `Name`, and the other lists the controller builds from the same DTO already read `Name`. Correcting the field name in the two calls is enough; the service and the DTO stay as they are.

## How it was checked

The patch adds no tests. The problem was found during a live check of the entrance pages, run against a throwaway LocalDB database. At this commit the full suite has 367 tests, and all pass except the three `StudentDashboardServiceTests` cases that already failed on `develop` (the H19 commit marks them `Category=KnownFailure`).

## Deploying it

Nothing special.

## Left open

Nothing.
