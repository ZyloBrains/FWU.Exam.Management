# P6 · The marks ledger and the result summary in the FWUEMIS layout

Two reports the Exam Controller Office worked from every day in FWUEMIS had no counterpart: the marks ledger (`VwLedgerDetail`), one row per student with every subject's marks, grade, grade point, credit hours and grade value, then totals, SGPA and result; and the result summary (`VwResultSummary`), appeared and passed by academic year, level, faculty, semester, exam type, program and college. The application had a marks export in the result-import layout (TH, IR, PR, T, G per subject) behind the import permission, and a placeholder Summary page. Both reports now exist under Reports, each behind its own permission, each with an Excel export, the ledger also as PDF and print.

This is the sixth item of the rule-parity work (Phase 7 of the roadmap). It sits on top of P1 to P5.

## What changed

**Marks Ledger** (Reports › Marks Ledger, permission `reports.marksledger`)

- Pick academic year, program, exam and college; the page shows every student of that exam and college with up to twelve subject blocks of PR, IR, TH, Total, Grade, Grade Point, Credit hours and Grade Value (credit × grade point), then total marks, credits, grade value, SGPA and result. Mark statuses print as their tokens (Abs, Exp, NQ, WH). A subject the student does not sit is greyed; a mark not yet entered is blank.
- SGPA and result come from the published result record when there is one, otherwise from the ledger's own credit-weighted computation and the subject remarks.
- Excel in the FWUEMIS layout (`MarksLedgerExcelExporter`), PDF (the existing ledger PDF), and a landscape print style.
- The ledger data object `ExamMarksLedgerDto` gains grade point, credit hours and grade value per subject and the student totals; the builder moved into `ExamMarksLedgerBuilder`, shared by the report and by the existing marks export, so the two can never disagree. The report service (`MarksLedgerReportService`) is scoped to the user's colleges and faculty and does not need the import permission.

**Result Summary** (Reports › Result Summary, permission `reports.resultsummary`)

- One line per exam schedule and college: forms (cleared exam forms), appeared (published result records), passed, failed, pending (cleared forms without a published result) and pass percentage, with totals. Filters: academic year, level, faculty, program, exam type, college, semester. Counting is done in grouped queries; no student row is loaded.
- Excel export (`ResultSummaryExcelExporter`) and a landscape print style.

**Both.** Menu items in the Reports section, tiles on the Reports page, and `Migrations/Prod_AddReportPermissions.sql` granting the two permissions to SuperAdmin and FacultyAdmin; colleges hold no report permissions in this system, as before.

## Why this way

- **Appeared means published.** FWUEMIS counted forms with a result status; here a result exists for a student once it is published, and a form with marks but no published result is shown as pending rather than counted as appeared. Nothing unpublished leaks into a number the office may quote.
- **One builder for export and report.** The import-layout export and the ledger read the same rows the same way; a second implementation would drift.
- **Published SGPA first.** The published record is what the student and the certificate carry; the computed value is a fallback for exams not yet published and a check against it.
- **Own permissions.** The import permission was never the right gate for reading a ledger; office staff who read ledgers and summaries need neither import nor export rights.

## How it was checked

`ResultSummaryReportServiceTests`, 8 cases: forms, appeared, passed, failed and pending per schedule and college; withheld, rejected and pending forms not counted; filters by exam type, by college, by semester and academic year; totals add up; a college admin of another college sees no rows; a college admin sees only their college.

The ledger builder keeps the existing marks export tests (`ExamResultImportMarksExportTests`) green, which is the proof that moving it changed nothing for the import-layout export.

The full suite with the CI filter has 898 tests at this commit, all passing. The solution builds.

The permission script was run on a throwaway database twice (2 permissions, 4 grants, no CollegeAdmin grant, second run no-op) and on the local copy of production (4 grants).

The work was done by three parallel workers (result summary, marks ledger, menu and script) against a contract laid down first (the two permissions with their grants, the summary DTOs and interface). The combined build and suite passed first time.

## Deploying it

- No database table changes. Run `Migrations/Prod_AddReportPermissions.sql` before or after the deploy; it is safe to run twice and changes no existing row.
- After the deploy the two reports appear in the Reports menu for SuperAdmin and FacultyAdmin.

## Left open

- The other FWUEMIS outputs listed in the roadmap: result for web, UGC data, question packeting, absentee entry, centre assignment, OM hundred.
- The ledger PDF keeps its five columns per subject (TH, IR, PR, T, G) for page width; the grade point, credits and grade value are in the page and the Excel.
