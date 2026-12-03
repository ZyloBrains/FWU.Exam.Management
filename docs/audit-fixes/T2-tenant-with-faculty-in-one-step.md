# T2 · A new exam office is created with its faculty in one step

Setting up a Standard tenant took three separate visits:

1. Tenants → Create.
2. Faculties → Edit the faculty, set its Tenant, and fill contact fields the seed left blank.
3. Users → Edit the admin, and set its Faculty.

Skipping step 2 or 3 left the admin in the Central office, or reaching no office at all. Now Tenants → Create asks for the faculty and does all of it together.

T items come from the end-to-end test of a new Standard tenant on 3 December 2026.

## What was wrong

- **Creating a tenant linked nothing.** The admin user was made with no faculty, and the faculty stayed with its old office. The super admin had to repeat "Agriculture Science" on two more screens, in the right order.
- **A faculty's college links stayed with its old office.** A Standard office sees a college only through a college-faculty link stored under that office. Each link keeps the office its faculty had when the link was made. So after a faculty moved, the new office could not see the faculty's colleges. Editing the college did not help either, because the link already existed and nothing was added.

## What changed

- **Tenants → Create** has a **Faculty this office runs** field, shown for a Standard office. It lists only faculties no Standard office runs yet: unassigned, or still with a Central office such as OCE. In the same transaction that saves the tenant and its admin (from the duplicate-code work already in this file), it now also:
  - gives the faculty to the new office;
  - fills the faculty's blank email, contact number and address from the office's;
  - moves the faculty's college links to the office;
  - gives the admin user the faculty.

  If any part fails, nothing is saved.
- **Checks on the form:**
  - A Standard office must choose a faculty.
  - A faculty another Standard office runs is refused: "Agriculture Science already belongs to Agriculture Exam Office (AGRI). To move it, edit the faculty instead."
  - A Central office takes no faculty.
- **The success message** names the faculty: "Tenant '…' created successfully. It runs the faculty '…', and its admin user '…' can sign in to it now."
- **Faculty → Edit**: changing a faculty's tenant also moves its college links (`FacultyService.UpdateFacultyAsync`).
- **The shared step** is `FacultyOwnership.MoveCollegeLinksAsync`. It moves the links, then adds the semester instances the office's academic years now miss (`SemesterInstanceGenerator`, from T1).

## Why this way

- **One transaction.** The tenant, the faculty and the admin are created together or not at all. A half-done set-up, such as an admin with no faculty, is how admins ended up in OCE.
- **No moving a faculty away from another office.** Taking a faculty from a running office is a move, not a set-up, and stays a deliberate Faculty → Edit.
- **Moving links with a set-based update.** The save interceptor keeps tracked rows in their tenant, so a posted form cannot move them. A faculty changing office is the one case where these rows are meant to move, and only the super admin can do it.
- **Only the college links move.** The faculty's other records under its old office (curriculum, subjects, students, results) are not moved. Whether to move them is a separate decision (see "Left open").

## How it was checked

- **New test:** `TenantAdminSetupTests.MovingAFaculty_MovesItsCollegeLinks_AndAddsTheNewOfficesSemesters`. The link moves once (a second call moves nothing), and the new office's dated year gets the program's semesters.
- **Full suite**, with all pending changes on this branch: 643 pass, excluding the 3 `KnownFailure` tests (H19).
- **Live check**, in a separate worktree on a throwaway database. Faculties were set up like `FUExamsDb`: still with OCE, and with college links stored under OCE.
  - The form lists the faculties; a Standard office without one is refused with "Choose the faculty this office runs."
  - Creating "Agriculture Exam Office" with Agriculture Science, in one step:
    - the faculty now belongs to the office, with its email, contact number and address taken from the office;
    - the admin has the faculty;
    - signing in lands in `/tenant/AGRI/…`, without the "not linked to a faculty" warning.
  - After that, Agriculture is no longer offered, and a second office choosing it is refused with the message above. A Central office is created without a faculty.
  - Creating "Humanities Exam Office" with Humanities, whose college link was under OCE: the link moved to the new office, and its admin sees the college (Badimalika Campus).
  - Faculty → Edit moving Law to that office moved Law's college link too.
  - The app logged no errors.

## Deploying it

- No database change, no setting, no script.

## Left open

- **The faculty's other records stay with the old office.** Curriculum versions, subject offerings, semester instances, college programs, students and results remain under it. For Agriculture in `FUExamsDb` they are all under OCE. Moving them is a separate, larger migration, waiting on a decision.
- **Each admin has one faculty.** An office that runs a second faculty gets it through Faculty → Edit, and a second admin through Users → Create.
