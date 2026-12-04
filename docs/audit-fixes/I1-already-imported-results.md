# I1 · A result that is already stored counts as already imported, not as an error

The Result Import page rejected every workbook row whose result was already in the database, and one rejected row blocks the whole upload. A workbook that repeated stored results could therefore never be committed, so its exam forms never got their student attached. A row whose stored result holds the same marks and the same grade now counts as already imported: it is not an error, the commit writes no result for it, and the commit still attaches the student to the exam form.

I items are fixes to the result import. This one was asked for on 4 December 2026, after the first upload of the old Agriculture results.

## What was wrong

- The import can replace existing results only when the upload asks for it (`allowUpdate`). The page never asks, so on the page an existing result was always the error "A result already exists for this student and subject."
- The import is all or nothing. One error stops the commit, and the commit is also the step that attaches students to exam forms.
- In the local development database on 4 December 2026, the 2019 Agriculture workbook has 1,517 rows. All 1,517 results were already stored by an earlier script, with the same marks and grade. All 1,517 rows were rejected, and the 190 exam forms of that upload, none of which names a student, stayed that way.

## What changed

- **What counts as the same.** The stored result and the row have the same theory, practical and internal marks and the same grade letter. An empty mark and a zero are different. The grade letter is compared without regard to case or surrounding spaces. `HoldsSameResult` in `ExamResultImportService` is the one place that decides this.
- **Validation.** When the upload does not ask to replace results and the stored result is the same, the row gets `AlreadyImported = true` and no error. When the stored result differs, the row is still rejected, now with "A result already exists for this student and subject, with different marks or grade."
- **No marks or grade checks for such a row.** The checks on full marks, mark ranges, grade letter and grade point guard what the import writes. Nothing is written for an already imported row, so they are not reported for it. The checks that the row was matched to the right subject (subject code, subject name, credit hour) still apply.
- **Commit.** An already imported row is skipped: its result is not touched, and the SGPA and result status of the row are not written. The commit compares the row once more with the result it reads inside the transaction and stops if they no longer match. Students are attached to forms exactly as before.
- **Counts.** `AlreadyImportedRows` on the validation result, `UnchangedCount` on the commit result, and both in the audit log entries. The commit message names the rows left as they are.
- **The page.** The fourth figure is now "Already imported". Such rows show the status "Already imported" in the row report. The success message and the confirmation dialog say how many rows write nothing.
- **Selected schedule and subject.** On that path a form of another college is reported with the old message and is not compared with the row, so a row cannot be used to test what another college's student scored.

An upload that asks to replace results (`allowUpdate`, not available on the page) behaves as before: an identical row is rewritten and counted as updated.

## Why this way

- **Skip, do not rewrite.** Rewriting an identical result would still recalculate its component grades and change its remarks and audit fields. Leaving the row alone is the only way to promise that a repeated upload changes no result.
- **Same marks and same grade, nothing less.** If only the marks were compared, a workbook with another grade for the same marks would pass and its grade would be silently dropped.
- **Drop the value checks for these rows.** A stored result that the current grade rules would reject cannot be corrected through this page, because existing results are not replaced. Reporting it would only block the rows that can be imported.
- **No change to the import history tables.** The two tables are new, and their migration (in the commit before this one) is not yet deployed; a column for unchanged rows would have meant regenerating it. The count is in the audit log instead.

## How it was checked

`ExamResultImportAlreadyImportedTests`, 12 cases, and one case added to `ExamResultImportStudentLinkTests`:

- A row with the stored marks and grade validates with no error and is counted as already imported, on both validation paths.
- The commit writes no result for it, leaves the stored remarks and the form's SGPA as they were, attaches the student to the form, and saves a batch with no rows.
- A workbook with one new and one already imported row writes only the new one.
- A row that differs in a mark, in an empty mark against a zero, or in the grade is rejected, and nothing is committed.
- A row whose grade the scheme does not define is rejected when it is new and accepted when that very result is stored.
- A row that names another subject name fails even when its marks match.
- The commit is refused when the stored result changed after validation; the result, the form and the history are untouched.
- A form of another college is not compared with the row.
- With `allowUpdate`, an identical row is still rewritten.
- Uploading the same workbook a second time without `allowUpdate` creates no second exam form and no second result.

With the old service file in place, 10 of the 13 cases fail; the 3 that pass describe behaviour that did not change. With the change, all 13 pass.

The full suite, with the filter CI uses, has 708 tests at this commit, and all pass.

Read-only check on the local development database: for the 1,517 stored results of the 2019 upload, the numbers of empty and zero marks per column are the same as in the workbook (theory 0 empty and 1 zero, practical 383 empty and 0 zero, internal none of either).

In the running app on the local development database, later on 4 December 2026, a super admin of the central office uploaded the 2019 workbook again on the page and committed it. The commit wrote no result (1,517 rows already stored and left unchanged) and linked 190 exam forms to their student. No test sends requests through the app (audit H24).

## Deploying it

- No database change, no settings, and no change to stored data.
- When the page is used afterwards: a workbook that repeats stored results can now be committed. For those rows no result is written. Exam forms that name no student get the student of the row, as for any committed upload, and one row is added to the import history.
- A stored result that differs from the workbook still blocks the whole upload.

## Left open

- **SGPA and result status are not compared and not written for an already imported row.** Locally 32 of the 190 forms of the 2019 upload have no SGPA stored; this upload will not fill it in.
- **The import history does not list unchanged rows.** `ExamResultImportRows` holds only rows that wrote a result, and `ExamResultImportBatch` has no count of unchanged rows. The forms a commit linked are counted, not listed.
- **Results that differ cannot be replaced from the page.** The service supports it; the page has no option for it.
- **New rows are still checked against the grading scheme and the calculated grade.** Old official grades that the scheme lacks, or that a component pass mark turned into an F, are still rejected when the result is not yet stored.
