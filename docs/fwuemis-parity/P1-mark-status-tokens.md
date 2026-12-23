# P1 · Mark status tokens: Abs, Exp, NQ and WH

FWUEMIS wrote four words in the mark columns where a number could not be: `Abs` (absent), `Exp` (expelled), `NQ` (not qualified) and `WH` (withheld). The word became the subject's grade letter, the grade point was 0 and the subject was failed. The new application stored marks as numbers only, so these cases had nowhere to go: 38,405 absent theory marks, 1,835 expulsions, 40,601 `Abs` grades, 500 `NQ` grades and the `WH` rows in FWUEMIS could not be imported, and the office could not record a new absence either. A subject result now carries a status for each of its three components and for the subject as a whole, and marks entry, the result import, publishing, marksheets and the marks exports read and write the FWUEMIS tokens.

This is the first item of the rule-parity work (Phase 7 of the roadmap), built before the remaining data import so the import lands on the final columns and rules.

## What FWUEMIS did

From its `ResultProcessing` procedure and its data:

- A component mark could be a number or a token. Theory carried `Abs` and `Exp`; practical and internal marks carried `Abs`, `NQ` and `WH` (short forms `ab` and `ex` also occur).
- The subject's grade letter became the token, the grade point `0.0`, and the deviation fields were cleared.
- When more than one component had a token, the procedure set `Abs`, then `Exp`, then `NQ`, then `WH`, each overwriting the last. So withheld beat not qualified, which beat expelled, which beat absent.
- An expulsion in one theory paper set `Exp` on every subject of that exam form.
- The pass rule (`prPassStatus_BatchWise`) failed a student with any grade in `F`, `Abs`, `NQ` or `WH`.
- The SGPA summed credit × grade point over every subject, so a token subject counted its credits with 0 points, like an F.

## What changed

- **Domain.** `MarkStatus` (Normal, Absent, Expelled, NotQualified, Withheld), serialised by name. `MarkStatusRules` holds the token for each status, the display name, a parser that accepts the FWUEMIS spellings in any case, the precedence above (`Combine`), and which statuses each component may carry (`AllowedFor`). `ExamSubjectResult` gains `TheoryMarkStatus`, `PracticalMarkStatus`, `InternalMarkStatus` and the combined `MarkStatus`.
- **Grading.** `GradeCalculationService.AssignGrades` drops the number of any component that has a status, sets the component letter to the token, combines the statuses, and when the subject has one writes the token as the grade letter, "Fail" as the remark, and keeps the total of whatever numbers remain. `IsStudentPassing` has an overload that takes the result and is false for any status.
- **Marks entry.** The theory, practical and internal marks pages (the wizard and the college internal marks form) show a small status list under each marks box: "Marks", then the statuses the component allows. Choosing a status empties and locks the box; "Marks" unlocks it. The save keeps the status and ignores a number sent with it; a status the component does not allow is refused for that student and reported with the save. Saving a theory paper as expelled marks every other subject of the same exam form expelled too (`ExpulsionPropagation`), as FWUEMIS did; the page warns before the save. The marks preview exports show the token.
- **College marks sheet upload and export.** A cell may hold a token; the export writes the token where a number would be.
- **Result import.** A mark cell in either layout may hold a token. The grade letter of such a row must be blank or a token and is set to the combined token; a letter grade with a token mark, a token grade without a token mark, a token on a component the subject does not offer, and a token the component does not allow are errors. The grade point, if given, must be 0. A stored result counts as already imported only when its statuses also match. The marks export writes tokens.
- **Publishing.** A subject with a status is graded with its token, carries grade point 0 into the GPA with its credits, and fails the student. The office marksheet shows the token in the mark cell and the status name in the remark column.
- **Student marksheet.** A token is a failed subject and is shown in its own casing.
- **Re-exam forms.** When marks carry forward from a previous attempt, their statuses travel with them; a re-sat paper starts without one.
- **Raw result editor** (Exams › Exam Subject Results). Three status lists; the combined status and the token grade follow them on save.
- **Database.** Migration `20261223182827_AddMarkStatusToExamSubjectResults`: four `int NOT NULL DEFAULT 0` columns on `ExamSubjectResults`. The hand-run script for production is next to it.

Every existing row reads as Normal. Nothing stored changes until marks entry, an import or the editor says a mark has a status.

## Why this way

- **A status per component, not one flag.** FWUEMIS kept the token in each mark column, and the import must carry `Abs` in a practical column next to a number in the theory column without loss. The combined status is stored as well so reports and publishing do not recompute it.
- **FWUEMIS precedence, not a "sensible" one.** Imported rows must grade exactly as the legacy ledger graded them, or the comparison in Phase 5 of the roadmap reports differences that are ours.
- **Per-component allow lists.** They are where FWUEMIS recorded each token (theory: Abs, Exp; practical and internal: Abs, NQ, WH), with withheld allowed on theory too because the office enters it. A token in the wrong place is almost always a typing error.
- **Expulsion voids the form on save.** That is the legacy rule, and a half-voided form would publish a result the office does not mean. The page says so before saving.
- **"Fail" as the remark.** Ledger remarks, the import's result status and the student marksheet all read Pass or Fail; the token itself is the grade the reader sees.
- **The number is dropped, not kept beside the status.** A mark that is both 45 and absent cannot be printed; the editor, the import and marks entry all end with one or the other.

## How it was checked

`MarkStatusTokenTests`, 19 cases:

- The parser reads every FWUEMIS spelling and rejects blanks, numbers and grades; the tokens; the precedence; the allow lists.
- Grading: an absent theory drops the typed number, grades `Abs`, fails, and keeps the internal marks in the total; a not-qualified internal fails the subject while the theory paper keeps its own letter; a row without a status grades as before.
- Theory marks entry: an absence is stored with no number and shown back on the grid; "Marks" clears a stored status; an expulsion voids the other subject of the same form and no other student; a token the component does not allow is refused for that student only.
- Practical marks entry stores `NQ` and shows it back.
- Publishing grades an absent subject `Abs` with 0 points and fails the student; the stored token is the shown grade with no difference flagged.
- Result import: `Abs` in the theory column validates, commits as absent with the token grade and no number; a lower-case token with an upper-case grade is normalised; a letter grade with a token mark, a token on a component that does not allow it, and a token grade with a numeric mark are rejected.

The full suite with the CI filter has 831 tests at this commit, and all pass. The solution builds with no new warnings.

Locally, the production script was run against the development database (a copy of production): four columns added, one history row, no row changed.

## Deploying it

- **Run the script before the new code goes out:** `FWU.Exam.Management.Infrastructure/Data/Migrations/20261223182827_AddMarkStatusToExamSubjectResults.sql`, as one file, against the production database. It sets `QUOTED_IDENTIFIER` and `XACT_ABORT` itself and is safe to run twice. The old code does not read the columns, so it keeps working after the script.
- No settings, no permission, no change to stored data.
- Afterwards: staff can record absent, expelled, not qualified and withheld marks on the marks pages, and result workbooks may carry the FWUEMIS tokens. The remaining FWUEMIS marks import (Phase 5 of the roadmap) maps `ObtainedMarks`, `PracticalMarks` and `InternalMarks` tokens onto the three statuses and `GradeLetter` tokens onto the grade.

## Left open

- A student whose every subject is absent is still "Fail"; FWUEMIS reported "DNS" (did not sit). That is item 2 of the rule-parity list.
- Component-wise pass including internal marks, the result confirmation lock and divisions follow as items 2 to 4.
