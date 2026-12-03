# CONV · Convert to Admission uses only the applicant's own records, within the admin's scope

Converting an approved entrance application could tie the applicant to another student's record or sign-in account, left out the academic year, and worked on any college's applications. Now it reuses a record or an account only when it is plainly the applicant's, writes a complete admission in one save, and works only on applications the admin may review.

## What was wrong

This is not an audit item. It was found while smoke-testing the H22 retry work, and it touches the same ground as C2 (accounts found by email), C5 (college scope) and C6 (entrance applications).

`EntranceExamApplicationService.ConvertToAdmissionAsync`, behind the Convert to Admission button (`EntranceController.ConvertToAdmission`), worked like this:

- **Student record found by email alone.** It took the first `StudentRegistration` with the application's email. Families share an email. With no email on the application, the comparison matched the first record that had none either.
- **An admission that was not the applicant's.** It then took the first admission in the same college and program that had a sign-in account. The only applicant-related condition was a subquery on the student record's email (found, or just created) that never referred to the admission. It pointed the record at that admission and returned its id, so staff landed on a classmate's or a sibling's admission. Where that admission already had its own student record, the unique index on `StudentRegistrations.StudentAdmissionId` made the save fail instead.
- **Account found by email alone.** For a new admission, `userManager.FindByEmailAsync(application.Email ?? "")` attached whatever account had that email: a staff account, a sibling's student account, or, with no email, an account whose email was blank.
- **Incomplete admission.** `AcademicYearId` was never set, so it went in as 0. The migrations create a required foreign key from `StudentAdmissions.AcademicYearId` to `AcademicYears`, so on a database built from them the insert fails; without the key, the admission has no valid academic year. `StudentCategoryId` was hard-coded to 1, and `LevelId` fell back to 0 when the program was missing.
- **Not repeatable.** A second conversion of the same application looked only at admissions with a sign-in account. For an applicant without one, it created another admission and moved the student record to it.
- **No college scope.** The application was loaded by id with no scope, and so were the reads behind Details (`GetApplicationByIdAsync`) and behind Approve, Reject and Mark Under Review (`ReviewApplicationAsync`, through `FindAsync`). The Excel, CSV and PDF exports (`GetAllApplicationsAsync`) had no scope either. Only the paged list filtered by college or faculty, and it did not filter at all for a user who was neither a college admin with a college set nor a faculty admin with a faculty set. A college admin could open, review, convert and export other colleges' applications.
- The writes were up to three `SaveChanges` calls inside `BeginTransactionAsync`, one of the explicit transactions the H22 audit lists.

## What changed

**Scope.** New `ApplyScope(this IQueryable<EntranceExamApplication>, IUserContext)` in `Infrastructure/Data/UserScopeExtensions.cs`. A super admin sees all applications, a college admin those made to their college, a faculty admin those for their faculty's programs, anyone else none. It is applied in:

- `ConvertToAdmissionAsync`: an application outside the scope reads as "Application not found.";
- the new `GetApplicationForReviewAsync`, now used by `Details`;
- `ReviewApplicationAsync`, which now returns `bool`. `Approve`, `Reject` and `MarkUnderReview` return 404 when it is false, before writing the audit entry;
- `GetAllApplicationsAsync` (exports), `GetPagedApplicationsAsync` (replacing its inline filter) and `DeleteApplicationAsync` (no page calls it today).

`GetApplicationByIdAsync` stays unscoped for the applicant's own Confirmation page, which C6 guards. The comments in `IEntranceExamApplicationService` say which method is for which side.

**The applicant's own student record.** `FindApplicantRegistrationAsync` accepts a record only when the college, program, first name, last name and BS date of birth all match, and the record either has `EntranceRollNumber` equal to the application id or has the applicant's (non-blank) email.

- Found and already linked to an admission: that admission's id is returned and nothing is written. A repeated conversion therefore returns the same admission.
- Found and not linked: it is reused for the new admission.
- Not found: `EnsureEmailIsNotAnotherStudentsAsync` looks for the email on any student record, with query filters off (all tenants). If one has it, the conversion stops with an `InvalidOperationException` that tells staff to correct the email on that student or admit the applicant from Student Admissions; the controller shows the message on the Details page. Otherwise a new record is created with `LevelId` from the program (the conversion stops if the program no longer exists), the first active student category by id (it stops if there is none), and `EntranceRollNumber` set to the application id.

**Sign-in account.** `FindApplicantAccountIdAsync` attaches an account only when exactly one account has the email (normalised the way Identity does it), that account has exactly one role and it is Student, and no admission in any tenant uses it under a different first name or BS date of birth. Otherwise `AppUserId` stays empty. The service no longer takes `UserManager<AppUser>`; it reads `Users`, `UserRoles` and `Roles` through `AppDbContext`. The DI registration needs no change.

**The admission.** It now gets `AcademicYearId` from the application. The admission and the student record, new or reused, are saved by one `SaveChangesAsync`, linked through `registration.StudentAdmission`. The explicit transaction is gone.

## Why this way

- **Name, birth date, college and program, plus a link.** The method comment: "An email on its own proves nothing: families share one, and most student records have none." The entrance roll number recognises the record that an earlier conversion of the same application created.
- **Stop on an email clash instead of choosing a record.** A student record's email is unique across the whole system (a unique filtered index on `StudentRegistrations.Email`), so the check looks at every row. The comment: "a person has to decide which one is right; reusing that record would hand one student another's admission."
- **Attach an account only when it is plainly the applicant's**, and otherwise leave it "for the usual account creation". This is the C2 concern again: an account found by a typed email can belong to someone else, staff included.
- **One save.** "One save: the admission and its student record are written together or not at all." A single `SaveChanges` is atomic by itself. It also lets H22's `TransactionAwareRetryStrategy` retry the save on a transient fault; that strategy runs work inside `BeginTransaction` once, without retries.
- **Scope in the service, closed by default**, in the same `ApplyScope` shape as the other entities (audit C5): a user with no matching role sees nothing rather than everything.
- **The first active student category** instead of the fixed id 1, with a clear message when there is none. Which category converted applicants should get is not decided yet.

## How it was checked

`EntranceAdmissionConversionTests` is new: 17 `[Fact]` tests on in-memory SQLite (`TestDb`).

- Creating (3): the admission and the record carry the applicant's name, college, program, academic year, tenant, level and entrance roll number, with no account; a second conversion returns the same admission and adds nothing; an application that is not approved is refused and nothing is written.
- Never someone else's record (5): the applicant gets a new admission, not a classmate's, and the classmate's record keeps its link; an applicant without email does not take over a record without email; a sibling's record with the family email stops the conversion and stays untouched; an account already used by a different student is not attached; a person who is already admitted gets that admission back.
- Accounts (3): a staff account with the applicant's email is never attached; with a blank email, accounts with no or blank email are never attached; the applicant's own unused student account is attached.
- Scope (6): a college admin cannot convert, open, review or delete another college's application, can convert their own, and sees and exports only their own; a super admin sees all; a user with no admin role sees none, while `GetApplicationByIdAsync` still loads for the applicant's own page.

Also checked end to end on a throwaway LocalDB database built from the migrations. At this commit the full suite has 437 tests, and all pass except the three known `StudentDashboardServiceTests` failures, marked `Category=KnownFailure` (see H19).

## Deploying it

- No database change, no new settings or permissions.
- There must be at least one active student category, or conversion stops with "Add an active student category before converting applications to admissions." Converted applicants get the active category with the lowest id (before: always id 1).
- Staff will notice:
  - College and faculty admins see, open, review, export and convert only their own applications; other ids give 404. An admin account with no college or faculty set now sees no applications at all.
  - Conversion can stop with a message when the applicant's email is already on another student record. Staff correct the email on that student, or admit the applicant from Student Admissions.
  - A new admission gets a sign-in account only when one plainly belongs to the applicant. Otherwise create the account the usual way.

## Left open

- Nothing stops a double click or two staff converting at once. Both can get the same college roll number (`GenerateCollegeRollNumberAsync` is count plus one), and when the application has no email both can create an admission.
- `ConvertToAdmission` and `MarkUnderReview` check the role (`Role.BackOfficeRoles`) only, not a permission.
- When the applicant's email belongs to another student, the conversion stops and staff must fix the email by hand.
- Which student category a converted applicant should get is still to be decided.
- Names and the BS date of birth must match exactly. A record that differs by a spelling is not recognised: a new record is created, or the email check stops the conversion.
- Admissions made by the old code are not checked or repaired.
