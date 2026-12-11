# I3 · A student linked by an earlier upload is still found by the roll for another exam

When no exam is selected, the Result Import page finds each row's exam form in three steps: through the student admission, then among the forms already linked to the student of the row's registration number, then by the exam roll. It used to stop at the first step that found any form at all. Once an upload had linked a student to the forms of one year, every row of that student in the next year's workbook was checked only against those old forms and rejected, even though the roll named the right form. Now a step whose forms are all for other exams no longer ends the search.

I items are fixes to the result import. This one was asked for on 6 December 2026, after the 2021 Agriculture workbook was uploaded.

## What was wrong

- `CollectIdentityCandidates` returned the forms of the first step that found anything. The row was then matched against those forms by exam type, academic year, program, college and level. When none matched, the row failed with "Student admission N has no exam registration for exam type T in academic year Y for the supplied program/college/level."
- Committing an upload links each form that names no student to the student of its row. So every committed year adds linked forms, and the next year's rows of the same students stop at the second step.
- In the local development database on 6 December 2026, the 2021 Agriculture workbook has 5,170 rows. The 2019 upload of 4 December had linked the 93 students of the 2019 batch to their Sem 1 and Sem 2 Regular 2019 forms. All 1,762 rows of those students were rejected. Their 2021 forms exist, carry the workbook's roll numbers as symbol numbers, and name no student. For example, roll 7822558 is form 504136 on "BSc Agriculture Sem 2 Partial 2021". One rejected row blocks the whole upload, so the other 3,408 rows could not be committed either.

## What changed

- **Automatic matching (no exam selected).** `CollectCandidatesForRowExam` runs the same three steps in the same order. It returns the forms of the first step that holds a form for the row's exam (the same test as before, `MatchesRow`). When no step holds one, it returns the forms of the first step that found any, so the error message is the same as before.
- **The steps themselves** are now in one place, `IdentityLookups`, which both searches use.
- **Selected exam.** Unchanged. `CollectIdentityCandidates` still stops at the first step that finds a form. On that path only the selected exam's forms are loaded, so the problem cannot occur there.

A row that was resolved before is resolved to the same form now. Only rows that failed before can be resolved differently.

## Why this way

- **Keep the order.** The admission and the student's known forms stay ahead of the roll. When they hold a form for the row's exam, that form is used, as before.
- **Fall back only when the earlier steps have no form for this exam.** Merging every step's forms would let a mistyped roll outrank a form the student is known to hold.
- **The existing checks still guard the roll.** A form found by the roll that names another student is rejected ("The exam form found for this row belongs to another student"). A form whose enrolment or voucher gives another registration number is rejected ("Registration number does not match the database value"). A form that names no student is linked only to a student of the same college and program.

## How it was checked

Four cases added to `ExamResultImportStudentLinkTests`:

- A student linked to a form of another exam is found by the roll for this row's exam. The commit writes the result to that form and links the student to it.
- An admission whose forms are all for other exams falls through to the roll in the same way.
- A roll that names a form linked to another student is rejected, and nothing is written.
- A student linked elsewhere, with no form for this exam under any step, is still rejected with the same message.

With the old service file in place, the first three fail and the fourth passes. With the change, all four pass.

The full suite, with the filter CI uses, has 736 tests at this commit, and all pass.

Read-only check on the local development database: a query that repeats the three steps and the matching rule for the 5,170 rows of the 2021 workbook. With the old rule 1,762 rows fail, which are the rows the page reported. With the new rule every row finds a form for its exam, and none of the forms found by roll names a student. The workbook was not uploaded again in the running app.

## Deploying it

- No database change, no settings, and no change to stored data.
- When the page is used afterwards: rows that used to fail this way are imported, and the forms they find get their student attached when the upload is committed, as for any committed upload.

## Left open

- **A linked form of the same exam type and academic year, but another semester.** Such a form stops the search at the second step. The row is then checked against that exam and fails with "Subject code … is not offered". No result is written to the wrong form. This does not happen when a year's workbook is committed as a whole, because all its forms are linked in the same commit.
- **The message "Student admission N was not found"** still names the admission when the row's form cannot be seen at all, for example when the data belongs to another exam office.
