# H19 · Run the tests on pull requests and before every deploy

No GitHub workflow ran the test suite, so three tests broken by a change on 19 November went unnoticed through several releases. A new CI workflow tests pull requests into `develop` and `master`, the deploy workflow stops when a test fails, and the three known failures are marked so they are reported without blocking.

## What was wrong

- The only workflow, `.github/workflows/master_examsv2.yml`, runs on a push to `master` (or by hand), and that push is the deploy. It built the Tailwind CSS, ran `dotnet build` and `dotnet publish`, and deployed to the `examsv2` Azure Web App. It never ran `dotnet test`.
- Pull requests into `develop`, the default branch, had no checks at all.
- Commit `0a321431` (19 Nov 2026, "fix(exam-forms): handle partial/re-exam visibility, eligibility, and selection") changed which re-exam schedules a student sees and broke three tests in `StudentDashboardServiceTests`:
  - `GetExamSchedulesForStudentAsync_ReturnsSchedulesForAllEnrolledSemesters`
  - `GetExamSchedulesForStudentAsync_ShowsLowerSemesterPartial_ForPromotedStudent_WithoutHistory`
  - `IsScheduleVisibleToStudentAsync_MatchesListingRules`
- According to the audit, the change shipped in releases #281, #284, #286 and #290 without anyone noticing.

## What changed

**New CI workflow, `.github/workflows/ci.yml` ("CI").**

- Runs on pull requests into `develop` or `master`, on pushes to `develop`, and by hand.
- One job, `test`, on `ubuntu-latest` with read-only access to the repository. It checks out, sets up .NET 10, runs `dotnet restore` and `dotnet build --configuration Release` (the whole `FWU.Exam.Management.slnx`, which includes the test project), then `dotnet test tests/FWU.Exam.Management.Infrastructure.Tests --no-build --filter "Category!=KnownFailure"` with a TRX log and XPlat Code Coverage. The test project already references `coverlet.collector`.
- A second step runs only `Category=KnownFailure`. It always runs and has `continue-on-error`, so the known failures show in the log without failing the job.
- The TRX file and the Cobertura coverage file are uploaded as the `test-results` artifact, also when tests fail.
- A newer run for the same branch or pull request cancels the one still running.

**Test gate in the deploy workflow.** `master_examsv2.yml` has a new `Test` step between "Build with dotnet" and "dotnet publish": the same test project, Release, `--no-build`, filter `Category!=KnownFailure`. A failing test fails the `build` job, so the `deploy` job, which needs it, does not run.

**Known failures marked.** The three tests get `[Trait("Category", "KnownFailure")]` and a comment: they fail since `0a321431` changed the re-exam visibility rule, someone must decide whether the test or the new rule is right, and the trait goes once that is settled. Their code is unchanged.

## Why this way

- **Checks at the pull request and at the deploy.** The audit asked for both: a required check on every pull request, and a test gate in the deploy workflow, where a push to `master` is the deploy. The CI comment: "so a regression is caught before it is merged".
- **Mark, do not delete or skip.** The team still has to decide whether the tests or the `0a321431` rule is right (audit), so the patch changes neither. The trait keeps the tests running in CI, in a separate step, "so they stay visible, without blocking the pull request" (workflow comment). The deploy leaves them out "until someone decides what they should assert".
- **Build once, test with `--no-build`.** Both workflows test the output of their Release build step instead of building again.

## How it was checked

- The patch adds no tests; it marks three existing ones.
- Neither workflow has run on GitHub yet.
- At this commit the full suite has 415 tests, and the only 3 that fail are the three marked here, so the filter both workflows use selects only passing tests in a local run. No run on GitHub has confirmed it yet.

## Deploying it

- On GitHub, make the `test` job of the CI workflow a required status check on `develop` and `master` (Settings > Branches). Until then a failing CI run does not block a merge. GitHub lists a check there once it has run in the repository, so do this after the first run.
- From the next push to `master`, the deploy runs the tests before publishing. A failing test stops the release, and the run takes a little longer.
- Watch the first runs of both workflows. The test results above come from a local run; the workflows run on `ubuntu-latest`.
- No change to the app, the database or its settings.

## Left open

- Decide whether the three tests or the re-exam visibility rule from `0a321431` is right, fix the wrong one, and remove the `KnownFailure` trait.
- Make the CI job a required check on `develop` and `master` (a GitHub setting, not in the repository).
- Any test given the `KnownFailure` trait is left out of the deploy gate; keep that list short.
- Coverage is collected and uploaded, but nothing reports it or sets a threshold.
