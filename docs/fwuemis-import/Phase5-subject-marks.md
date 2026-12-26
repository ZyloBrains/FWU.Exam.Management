# Import phase 5 · Subject marks: the main import

Phase 5 brings the FWUEMIS subject marks (`ExamSubjectAndMarksRegistration`, 1,136,240 rows) onto the application's exam forms as `ExamSubjectResults` rows, records every disagreement with what the workbook import had already written, gives the import its provenance on the Result Import page, and adds a tool that recomputes each legacy student's SGPA and pass/fail with the application's own publishing logic, compares them with the FWUEMIS values, and publishes `ResultRecords` where none exist. Run on the local copy of production on 24 December 2026, then on production the same evening (see the last section).

The roadmap is [Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md](../../Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md); the scripts and their README are in [Migrations/LegacyImport](../../Migrations/LegacyImport/README.md). Phase 4 is in [Phase4-exam-forms.md](Phase4-exam-forms.md).

## What the analysis found

- **The workbook forms already carry their marks.** On the 117,789 forms Phase 4 mapped to a workbook twin, FWUEMIS has 504,797 marks rows and the application 504,797 result rows; 503,832 pair up by subject code, and on those pairs only 2 theory marks and 31 grade letters disagree. For these forms Phase 5 ties rows together and fills gaps; it inserts almost nothing.
- **The placeholder and inserted forms carry almost none.** 630,452 legacy rows against 27,037 existing. This is the import proper.
- **Subject offerings are duplicated.** 21,777 offerings for 2,464 legacy subjects: the earlier import created the same offering 6 to 20 times for most subjects and 19,718 of them no result uses. 83 legacy subjects (12,657 marks rows) had no offering for their program and semester at all.
- **Marks are text.** `07` beside `7`, the tokens `Abs`, `Exp`, `NQ`, one `Av`, and blanks; 283,008 rows graded F, 74,600 with no grade letter; `Rem` holds `INC` on 323,520 rows and the ledger footnotes `*` and `**`.
- **Publishing cannot see the placeholders.** 82,373 legacy forms carried workflow status 0 or Pending, which the publish preview, and so the marksheet, skip. FWUEMIS has no verification flag at all (NULL on every form).
- **The P1 migration left token-graded rows as Normal.** 27,102 existing rows have the grade letter `Abs`, `Exp` or `NQ` with no theory mark but `MarkStatus` Normal.

## What changed

**Schema.** Migration `20261224133148_AddLegacyMarksFields`: seven nullable columns on `ExamSubjectResults`: `LegacyExamSubjectMarksId`, `GradeLetterInternal`, `LegacyGradePoint`, `LegacyRemark`, `LegacyThreshold`, `InternalMarksDeviated`, `LedgerRowIndex`, and a filtered index on the first. No existing row changes.

**Scripts**, in run order, each idempotent (the second pass on the local copy wrote nothing):

| Script | What it did on the local copy |
| --- | --- |
| `05a_SubjectDetailMap.sql` | `legacy.SubjectDetailMap`: every one of the 2,464 legacy subjects mapped to an offering by program, semester (the Phase 4 rule) and code, preferring the offering results already use (1,240), else the lowest active id (856), else the single candidate (285). 40 catalog subjects and 83 offerings created for the subjects that had none. The view `legacy.vLegacyMarks` parses the text marks: numbers to numbers, `Abs`/`Ab`/`Av` to Absent, `Exp` to Expelled, `NQ` to Not Qualified, `WH` to Withheld, the `IsAbsent` and `IsNQ` bits folded in, blanks to null. |
| `05b_MarksOnTwinForms.sql` | On the twin forms: 503,832 legacy rows tied to their existing result row (`legacy.MarksMap` 'existing'), empty columns filled (theory grade on 489,669, internal grade on 179,920, legacy grade point on 503,468, remark on 183,890, ledger index on 6,624, remarks on 360,617), 965 rows the workbooks lacked inserted, and 24,068 disagreements written to `legacy.MarksDifference`: 2 theory marks, 31 grade letters, 24,035 statuses (the token-graded rows below). The application's value always stays. |
| `05c_MarksOnPlaceholderAndInsertedForms.sql` | On the other forms, one transaction per FWUEMIS academic year: 605,489 result rows inserted and 24,910 existing rows tied and filled; 5 duplicate-code pairs mapped to one row; 0 skipped for a confirmed form or a missing offering. Inserted rows by status: Normal 587,583, Absent 16,766, Expelled 908, Not Qualified 232. 47 seconds locally. |
| `05d_ImportBatches.sql` | 27 `ExamResultImportBatches` rows, one per office and FWUEMIS academic year (`FWUEMIS-DB-2025-T1` and the like), so the Result Import page shows where the marks came from. No per-row import rows: `legacy.MarksMap` is the row-level trail. |
| `05e_LegacyFormStatusAndTokenStatuses.sql` | 82,373 placeholder forms set to Registered, the status the workbook forms carry, so publishing sees them; 26,695 token-graded rows given the status their grade letter says. 1,274 token-graded rows keep Normal because they hold a numeric mark beside the token. |

After the scripts the local copy holds 1,275,625 result rows (669,171 before); 1,135,201 of the 1,136,240 legacy rows are mapped. The 1,039 that are not cannot be: 948 belong to forms that do not exist in FWUEMIS itself and 91 to subjects that do not exist there. Every result row has an offering and an active form.

**Comparison and backfill tool** (`LegacyResultComparisonService`, run with `dotnet run --project FWU.Exam.Management.Web -c Release -- --legacy-result-compare [--publish-missing] [--limit N] [--connection "<string>"]`). For every (schedule, college) pair that holds legacy forms it runs the publish preview, matches each legacy form, compares the computed GPA (rounded to two places) with the FWUEMIS SGPA and the computed Pass/Fail with the FWUEMIS result status, and writes two CSV files under `Plan/import-runs/` (gitignored): one line per pair and one line per differing form, with symbol numbers but no names. With `--publish-missing` it publishes the pairs that have no `ResultRecords` row at all, through `PublishResultsAsync`, so the confirmation lock and the double-entry check apply as they do in the UI. 8 tests in `LegacyResultComparisonTests`.

## Why this way

- **Tie, fill, never overwrite.** The workbook rows are what the office has been publishing from; FWUEMIS is the older record. Where both hold a value and disagree, the pair goes to `legacy.MarksDifference` for the office and nothing changes. Where the application is empty, FWUEMIS fills it.
- **The offering results already use.** With up to 20 identical offerings per subject, choosing the one the form's schedule already uses keeps every form's marks on one offering, which is what grading, the ledger and publishing group by. Publishing only grades offerings of the schedule's program and semester, which the map key guarantees.
- **One transaction per year.** 630,000 inserts in one transaction would hold a large log on the Standard tier; per year the log stays small and an interrupted run resumes where it stopped, because a legacy row in the map is skipped.
- **Registered, not Pending.** FWUEMIS accepted every form it holds and has no verification column. Leaving the placeholders Pending would hide 82,373 students' results from publishing and the marksheet for no reason in the data.
- **Statuses from tokens.** A row the office graded `Abs` with no mark was an absence in FWUEMIS; the P1 rules treat Absent as a fail with 0 points, which is what the office's own ledger showed. Only rows with no numeric mark and no status at all are changed.
- **Comparison through the publish preview.** Recomputing SGPA in SQL would be a second implementation of the grading rules; the preview is the one the office publishes from, so a difference it reports is a real divergence between the systems' rules or data.

## Decisions taken, for the office to confirm

1. The application's value wins over FWUEMIS wherever both exist; the 33 mark and grade disagreements on the workbook forms are in `legacy.MarksDifference`.
2. `Av` (1 row) is treated as Absent.
3. The 3,590 legacy forms that have marks on both a placeholder and a workbook form keep both; the placeholder is inactive only when it carried nothing.
4. Confirmation (`IsResultConfirmed`) is still not set from FWUEMIS; it follows the office's review of the comparison.
5. Grade points are not recomputed into the stored rows; the application computes them from its grading schemes at publish time. 348,421 inserted rows have no stored grading scheme because no scheme is mapped to their program and year; grading falls back to the program-wide scheme.

## How it was checked

- Every script ran twice on the local copy; the second pass inserted, mapped and filled nothing (`legacy.ImportRun` rows 33 to 68).
- Three workers developed on separate restored copies against provisional maps; the integration run above is on the main copy with the real maps.
- The reconciliation gained three Phase 5 sections; the local after report is `Plan/import-runs/2026-12-24-1930-local-after-phase5.md`.
- The solution builds in Release and the full suite passes: 944 tests.

## Comparison of recomputed results with FWUEMIS

Run on the local copy after the scripts: 6,595 schedule and college pairs in 7 minutes (`Plan/import-runs/2026-12-24-1930-legacy-result-compare-*.csv`, kept locally).

| | Forms |
| --- | --- |
| Legacy forms the preview can grade | 250,911 |
| Without a FWUEMIS SGPA or result status to compare | 29,542 |
| With no marks (the preview would say Pass on nothing) | 8,613 |
| Result status equal | 218,944 |
| Result status differs | 2,425 |
| SGPA equal | 7,687 |
| SGPA differs | 55,097 |
| Forms in pairs that already hold records published from the workbooks | 144,813 |

**Pass or fail agrees on 99 percent of the forms that have a status.** The 2,425 that differ: 1,247 are DNS in FWUEMIS, which the application never produces (open decision 8); 1,081 FWUEMIS passed and the application fails, 540 of them because a component is below its own pass mark (the P2 rule FWUEMIS did not always apply, or a marginal pass) and the rest because the grading scheme mapped to the program marks the student's lowest grade as a fail; 97 FWUEMIS failed and the application passes.

**The SGPA differences are a grading-scheme question, not a marks question.**

- 40,871 of the 55,097 have no computed GPA at all, and 40,000 of those (every one checked) sit in a program and academic year with no `GradingSchemePrograms` row: B.Ed., BBS, B.A. and BBA from academic year 8 (2020) onward are the bulk. Without a scheme the application cannot turn a grade into a point. FWUEMIS held the grade point on every row (`LegacyGradePoint` now carries it: A 4, B 3, C 2, D 1 on the sample forms), so the scale it used is visible per program and year.
- On the 14,228 forms where both sides have a value, 72,134 subject rows were checked: the application's scheme gives the same point as FWUEMIS on 8,670, a different point on 35,551, and has no definition for the FWUEMIS letter on 27,913. That is the OLD and NEW scheme mapping the P4 document left for the office. Rounding is not the cause: the credit-weighted mean of the FWUEMIS grade points, rounded to two places, equals the FWUEMIS SGPA on 10,946 of the 14,228 forms.
- FWUEMIS SGPA is the credit-weighted mean of its subject grade points on 60,961 of the 64,495 forms that have one, so once the schemes are mapped the application will reproduce it.

**What follows.** The office maps each program and academic-year range to a grading scheme whose letters and points match the FWUEMIS values now stored on the rows (`LegacyGradePoint` by `GradeLetter`, grouped by program and year, gives the scale directly); then the comparison is rerun. Until then `--publish-missing` would publish records without a GPA for those programs, so it was not run on the local copy. The 144,813 forms in pairs that already hold workbook-published records cannot be republished by the tool (publishing refuses a pair with records it did not write); those pairs keep their published values and the differences list is the office's review material for them.

## Run on production, 24 December 2026

The office scaled the database to Standard S3 (100 DTUs) for the run. A copy `FWU.Exams-before-phase5-20261224` was made first at Standard S0 (a Standard source cannot be copied to Basic; the first attempt failed on that and the migration script had already run by then: it adds seven empty columns and an index and changed no row). Then, over the same token sign-in as the earlier phases: the baseline reconciliation (`Plan/import-runs/2026-12-24-1946-prod-before-phase5.md`, kept locally) and the five scripts in order. Every count equalled the local run:

| Script | Production | Time at S3 |
| --- | --- | --- |
| 05a subject map | 2,464 subjects mapped, 40 catalog subjects and 83 offerings created | 5 s |
| 05b marks on twin forms | 503,832 rows tied and filled, 965 inserted, 24,068 differences recorded | 3.8 min |
| 05c marks on placeholder and inserted forms | 605,489 rows inserted, 24,910 tied, 5 duplicate-code pairs; 14 year transactions of 5 to 47 s | 4.8 min |
| 05d import batches | 27 | 1 s |
| 05e form status and token statuses | 82,373 forms set to Registered, 26,695 rows given their token status | 19 s |

After the run production holds 1,275,618 result rows (669,164 before; the local copy had 7 more rows to begin with) and 1,135,201 of the 1,136,240 legacy marks rows are mapped, the same 1,039 being unimportable. The after reconciliation (`2026-12-24-1959-prod-after-phase5.md`) matches the local one line for line. The second full pass was not run on production; the local copy proved it. The comparison tool was then run on production without `--publish-missing`; its totals are in the next section.

## Comparison on production

Run compare-only after the scripts, 6,595 pairs in 82 minutes at S3 (the step is bound by round trips to Azure, not by DTUs): forms compared 250,911; result status equal 219,144, differs 2,225 (DNS 1,246; FWUEMIS Pass and application Fail 878; the reverse 100); SGPA equal 0, differs 62,784; without legacy values 29,542; without marks 8,613. Reports: `Plan/import-runs/2026-12-24-2000-legacy-result-compare-*.csv`, kept locally.

**No SGPA could be computed on production at all**, where the local copy computed one for 22,000 forms. The cause is configuration, not data: production holds only the three early grading schemes ("CBCS Standard (4.0)", "TU Semester System", "UG New") and no `GradingSchemePrograms` row, so no program resolves to a scheme and the application has no grade point to work with. The local copy holds twelve FWU schemes with 91 bands and 86 program assignments that `GradingSeeder`, a development-only seeder, built from the FWUEMIS grade groups on 18 December 2026; nothing ever carried them to production, and `Prod_SeedDivisionRules.sql` consequently gave bands to one scheme there instead of thirteen. This also means the application's own publishing on production has had no grade points since the start; the published records so far came from the workbooks with their GPA in the sheet.

`Migrations/Prod_SeedGradingSchemes.sql`, generated from the local copy, inserts the twelve schemes, their bands and their program assignments by scheme name, program code and academic-year name, inserts only, re-runnable; `Prod_SeedDivisionRules.sql` is run again after it. On a scratch copy stripped to production's state it produced exactly the main copy's configuration (13 schemes, 102 bands, 86 assignments, 47 division bands) and changed nothing on a second run. The office confirmed it the same evening (the schemes are needed for current and coming exams as much as for the old ones), and it is now on production: 15 schemes, 118 bands, 86 program assignments and 47 division bands, equal to the local copy; the two early schemes "CBCS Standard (4.0)" and "TU Semester System", assigned to no program and used by no row, were set inactive rather than deleted. `05f_StampGradingSchemes.sql` then gave the imported result rows their scheme where the program and year have one: 352,085 rows on production (94,052 on the local copy, whose insert scripts had stamped the rest); 783,111 imported rows on both remain without a scheme because their program and year have no assignment (decision 10). The comparison was rerun on production afterwards (75 minutes; `Plan/import-runs/2026-12-24-2254-legacy-result-compare-*.csv`) and now gives the local copy's picture exactly: 250,911 forms compared; result status equal 218,944 and different 2,425 (DNS 1,246; FWUEMIS Pass and application Fail 1,081; the reverse 97); SGPA equal 7,687 and different 55,097, of which 40,871 have no computed GPA because their program and year have no scheme assignment (decision 10), 8,691 differ by less than half a point and 3,315 by a point or more where the assigned scheme's points differ from the FWUEMIS ones. Production and the local copy are now in the same state for the office's review.

## Left open

The grading-scheme mapping for the programs and years that have none (roadmap decision 10) and the review of the differences; decisions 1 to 5 above; the DNS meaning (decision 8) now matters for the comparison, since DNS never equals the application's Pass or Fail. Phase 6 (certificates, convocations, coding, corrections) is next.
