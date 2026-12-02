# H9 · Students can reach only their own results, re-total requests and address

Result and re-total ids are sequential, and several actions loaded rows by id without asking whose they were: a student could read another student's marks, cancel another student's re-total request and overwrite any address. Re-total pages and profile edits now work only on the student's own published results and own address, and the admin re-total pages only on the admin's own college or faculty.

## What was wrong

By default students hold `retotaling.view` and `retotaling.request`. Before this change:

- **Anyone's marks.** `StudentDashboardController.RequestRetotal(examSubjectResultId)` loaded the `ExamSubjectResult` by id alone and showed its subject, grade, marks and exam name.
- **A request on someone else's result.** `SubmitRetotalRequest` also loaded the result by id alone and created a request for the signed-in student that copied the other student's grade, marks and exam form.
- **Other students' requests.** The admin `RetotalRequestsController` is guarded at class level by `retotaling.view`, which students hold. `Details` used `RetotalRequestService.GetRetotalRequestByIdAsync`, which had no scope, and `Delete`, `DeleteConfirmed` and `DeleteAjax` needed only `retotaling.view`. A student could open any request and cancel it (`IsActive = false`). The list and the exports already used `ApplyScope`; the by-id paths did not.
- **Requests outside the admin's college or faculty.** `UpdateRetotalRequestAsync`, `MarkUnderReviewAsync`, `ApproveRetotalRequestAsync`, `RejectRetotalRequestAsync` and `DeleteRetotalRequestAsync` used `FindAsync(id)`, so only the tenant filter applied. An admin could change another college's or faculty's request by id; a college admin could delete one with nothing more than `retotaling.view`.
- **Any address.** `UpdateProfile` set `FullAddress` on whatever `Addresses` row the posted `permanentAddressId` named. `Address` has no tenant filter, so that was any address in the database.
- **Another student's record.** `UpdateProfile` found the record to edit with `sr.Email == user.Email`. For an account with no email this matches a student record that also has no email, so the contact number, blood group, nationality and religion went onto someone else's record. The audit's text covers only the address on this action.

## What changed

**The student's own published result.** New `IStudentDashboardService.GetOwnPublishedSubjectResultAsync(userId, examSubjectResultId)` in `StudentDashboardService`. It returns the result only when:

- it is active and sits on one of the student's own exam forms (`GetStudentExamRegistrationIdsAsync`, the helper the Marksheet page also uses), and
- a `ResultRecord` exists for the student's registration number and that exam schedule, that is, the result is published.

Otherwise it returns null. `RequestRetotal` and `SubmitRetotalRequest` both use it and return 404 Not Found for any other id, including unknown ones. `RequestRetotal` without an id still shows the empty form.

**Admin re-total actions scoped.** In `RetotalRequestService` every by-id read and write now goes through the existing `ApplyScope(userContext)` for `RetotalRequest` (new private helper `FindInScopeAsync`). SuperAdmin sees all, a CollegeAdmin only requests whose exam form is in their college, a FacultyAdmin only their faculty's programs, anyone else nothing. An out-of-scope id behaves like a missing one: `GetRetotalRequestByIdAsync` returns null (so `Details` and `Delete` give 404), and update, mark-under-review, approve and reject do nothing. `DeleteRetotalRequestAsync` now returns `bool`: false when the request is missing or out of scope.

**Deleting needs `retotaling.reject`.** `Delete`, `DeleteConfirmed` and `DeleteAjax` now require `retotaling.reject` instead of `retotaling.view`. When the service returns false, `DeleteConfirmed` returns 404 and `DeleteAjax` returns `success: false` with "Retotal request not found."; the audit-log entry is written only after a real delete.

**Profile edits.** `UpdateProfile` finds the student's record with `GetStudentRegistrationByUserIdAsync(user.Id)`, the lookup the rest of the dashboard uses, then loads that record by id to edit it. The address changes only when the posted `permanentAddressId` equals the record's own `PermanentAddressId`; any other id is ignored.

**Account page.** `Areas/Identity/Pages/Account/Manage/Index.cshtml.cs` adds `s.Email != null` to its email match. The page already skips the lookup for an account without an email, so this is only a guard and changes nothing today.

## Why this way

- **One check, used by both re-total actions.** The GET shows the marks and the POST copies them into a request, so both use the same service method (controller comment: "It copies the grade and marks, so anyone else's result must not be accepted").
- **Published results only.** Code comment: marks are the student's to see only once the result is published. The audit's sketch checked ownership only; this goes further, and the team should confirm it (see Left open).
- **Not found, not forbidden.** Another student's id gets the same 404 as a missing one, so a student cannot tell the two apart.
- **The existing `ApplyScope`.** The list and the exports already used it, so the by-id paths now follow the same rule. Students have no admin scope and get nothing back, even though they still pass the class-level `retotaling.view` check.
- **Delete takes the reject permission.** Removing a request is a decision on it, so it needs the same permission as rejecting one (controller comment), as the audit proposed.
- **Address by the record's own key**, as the audit proposed, instead of trusting the posted id.

## How it was checked

`StudentResultOwnershipTests`, 7 cases (`[Fact]`), on an in-memory SQLite database seeded with two students in two colleges, one published and one unpublished exam schedule, and one re-total request per college:

- `Student_GetsTheirOwnPublishedResult`
- `Student_CannotOpenAnotherStudentsResult` (its owner can)
- `Student_CannotOpenTheirOwnResultBeforeItIsPublished`
- `Student_GetsNothingForAnUnknownResultOrAnUnknownAccount`
- `Student_CannotReadOrCancelRetotalRequestsThroughTheAdminPages`: through `RetotalRequestService`, a student gets null by id, cannot delete, and a reject leaves the request active and pending.
- `CollegeAdmin_CannotReadOrChangeAnotherCollegesRetotalRequest`: read, delete, mark-under-review and reject leave another college's request untouched.
- `CollegeAdmin_CanReviewAndRemoveTheirOwnCollegesRetotalRequest`: the service allows these on the admin's own college. In the app, the `retotaling.reject` check on the controller still keeps a CollegeAdmin with default permissions away from delete.

The tests call the services directly. The new permission on the delete actions and the address check in `UpdateProfile` have no automated test.

At this commit the full suite has 444 tests, and all pass except the three known `StudentDashboardServiceTests` failures, marked `Category=KnownFailure` (see H19).

## Deploying it

- No database change and no settings.
- Role permissions in production live in the database; the permission seeder runs only in Development. With the defaults in `Permissions.RolePermissions`, `retotaling.reject` belongs to SuperAdmin and FacultyAdmin, and CollegeAdmin has only `retotaling.view`. Check which roles hold `retotaling.reject` in production, since that now decides who can delete.
- What users will notice:
  - College admins with the default permissions can no longer delete re-total requests. The list still shows the Delete button; using it is refused.
  - College and faculty admins can open and act on requests from their own college or faculty only; other ids give 404.
  - Students get 404 when they open a re-total for a result that is not theirs or not yet published. The Marksheet page still shows a Retotal link on failed subjects of exams without a published result, and that link now ends in 404.

## Left open

- The team should confirm that college admins may no longer delete re-total requests.
- The team should confirm that students may not open a re-total against an unpublished result. If so, hide the Retotal link on unpublished marksheets (`Marksheet.cshtml`).
- The re-total list (`Areas/Exams/Views/RetotalRequests/Index.cshtml`) shows the Delete button to users without `retotaling.reject`.
- `MarkUnderReview`, `Approve` and `Reject` in `RetotalRequestsController` still write an audit-log entry when the request was out of scope and nothing changed.
- No automated test for the delete permission or the `UpdateProfile` address check.
