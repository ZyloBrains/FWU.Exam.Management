# I4 · Export an exam's marks in the import layout, as Excel or a PDF ledger

The Result Import / Export page has a new section, **Export exam marks**. The exam office picks a college and an exam and downloads every student's marks for that exam. The Excel file uses the result import layout, so it can be filled in and imported again. The PDF prints as a ledger. A mark that has not been entered is a blank cell, never 0.

I items are changes to the result import. This one was asked for on 6 December 2026: "export of the marks of the students for the exam … format should be like the import, so if college haven't entered the marks then show blank cell. Export should be Excel, PDF, ledger type."

## What was missing

- The page's only export wrote one subject of one exam, or the rows of an upload that had just been validated. There was no way to get a whole exam, all subjects, in one file.
- Nothing showed which marks a college had not entered yet.
- The shared writer behind the template and the export wrote `T` (subject total) as 0 when a subject had no marks, so "not entered" and "0 marks" looked the same.

## What changed

**The page.** A new section above the Workbook section: Faculty (super admin only), College, Academic Year, Level and Exam, then **Export Excel** and **Export PDF (ledger)**. The buttons enable once a college and an exam are chosen.

**The Excel file** (`ExportExamMarksExcelAsync`). One worksheet, "Results", with exactly the import's wide columns (`ResultImportWideHeaders.Required`). There is one row per exam form, in exam roll order, and the subjects fill `SUB1`…`SUB12` in the exam's subject order. A student with more than 12 subjects continues on a second row, as in the existing export.
- A subject the student sits, with no mark entered: the code is in `SUBn` and the mark cells are empty. `Tn` is empty too, and so is `Total` while the student has no mark at all.
- A subject the student does not sit (another elective): no block at all.
- A form with no subject rows still gets a row, with no blocks.
- `PR`, `IR` and `TH` are practical, theory internal and theory, as the import reads them. `G` is the stored grade, `SGPA` the form's stored SGPA. `Remark` is Fail when a subject's stored result is Fail, Pass when every subject's is Pass, and blank otherwise (for example while marks are missing).

**The PDF** (`ExamMarksLedgerPdfExporter`). A landscape ledger: the exam, program, semester and college at the top. Then a table with SN, Exam Roll No, Registration No, Student Name, one column group per subject (code and name; `PR`, `IR`, `TH` with full marks in brackets, only those the subject has; `T`; `G`), and Total, SGPA and Remark.
- A blank cell is a mark not entered. A grey cell is a subject the student does not sit. The footer says so.
- The summary line counts the subjects without any mark, for example "35 of 180".
- It uses A4 when everything fits across, otherwise A3. When even A3 is too narrow, the subjects are split into parts on separate pages, each repeating the student columns. Total, SGPA and Remark are on the last part.

**Which exams and colleges.**
- The exam list holds every exam the college has active forms for, finished ones included (`MarksExportScheduleQuery`, `GetExamsForMarksExportAsync`). It does not use the import's own exam lists, which show only active exams.
- For a super admin, the college list holds the colleges with forms in the chosen faculty's exams (`GetCollegesForMarksExportAsync`). A faculty admin gets the faculty's own colleges, as elsewhere on the page.
- Access is the import's rule from I2: super admin, and faculty admin for the faculty's colleges and programs only. Everyone else is refused by the service, even with the permission. The endpoints need `results.export`.
- Each download is written to the audit log as `result.exported`, with the exam, college, format, number of students and subjects without marks.

**Shared writer.** `Tn` is now blank when a subject has no mark. This also applies to Download Template and to the existing export. The importer reads a blank `Tn` as "no total given" and skips the total check, so those files still import.

## Why this way

- **Excel in the import layout**, because that is what was asked: the office can fill the gaps and upload the file on the same page.
- **Blank, not 0.** The import, and I1, treat an empty mark as "not entered", which is different from 0. An export that wrote 0 would invite importing zeros.
- **A form's subjects are its result rows on the exam.** Registering creates one row per chosen subject with no marks, and marks entry fills them in. So "registered but not marked" is a row with empty marks, and "not taken" is no row.
- **Finished exams must be included.** An exam stops being active when its application window closes (`DeactivateExpiredSchedulesAsync`), before any marks exist. In the local development database only 3 of 5,913 exams are active.
- **Colleges from the forms, for the super admin.** The import's college list uses the faculty's college links. In the local database the Education faculty has none, although its colleges have thousands of forms, so the list was empty.
- **PDF columns by subject, Excel blocks by student.** A printed ledger reads best with one subject per column group. The Excel file has to keep the import's per-student `SUBn` blocks to import again.

## How it was checked

19 test cases in `ExamResultImportMarksExportTests`:

- The Excel headers equal the import's. Marked cells hold the marks, unmarked subjects keep their code with blank `TH`, `IR`, `T` and `G`, and a subject not taken has no block. A form with no subject rows still gets a row.
- An exported file with every mark entered validates again on the import, auto-resolved to the same exam and subject.
- Students in roll order, subject counts, the Remark rule, and the audit entry with format PDF.
- A finished (inactive) exam is listed and exported.
- Access: a college admin is refused on every new method. A faculty admin of another faculty finds no exam. A faculty admin cannot export a college outside the faculty. The super admin's college list follows the faculty's forms.
- Download Template leaves `T1` blank when no mark is entered.
- The PDF builds for the seeded exam, for 20 subjects × 60 students, and for an exam with no subjects. The split into parts keeps the subjects in order. The file name names the college once.

The full suite, with the filter CI uses, has 755 tests, and all pass.

Live check on a throwaway copy of the local development database (restored from a copy-only backup and dropped afterwards; `FUExamsDb` itself was only read):

- Signed in as the super admin in headless Edge. Education, then Kailali Multiple Campus, then 2025, then Graduate gave 58 exams. The buttons enabled after choosing "M.Ed. Sem 4 Regular 2025 (SCH016)", and there were no script errors.
- That exam's Excel file: one sheet, the import's 89 columns, 45 rows. The Thesis block of a student marked "Abs" has the code and the grade, with `TH` and `T` empty.
- That exam's PDF: one A3 page with all 12 subjects, electives shaded grey, "Subjects with no marks entered: 35 of 180". This equals a direct count in the database.
- "M.Ed. Sem 1 Regular 2026 (SCH013)" at college 13 exported in both formats too.

## Deploying it

- No database change, no new package (ClosedXML and QuestPDF are already used), no new setting.
- The permission is `results.export`, which I2 gives only to SuperAdmin and FacultyAdmin. The production grant script is `Migrations/Prod_GrantResultImportAndPublishPermissions.sql` (I5).
- What users will notice: the new section on Result Import / Export. In Download Template and the existing export, a subject without marks now has an empty `T` instead of 0.

## Left open

- **Forms with no student.** Registration No and Student Name are blank for forms that name no student. In the two exams checked, all 45 and all 17 forms are like that (old data). The marks and rolls are shown.
- **Faculty admins and missing college links.** A faculty admin's college list still comes from the faculty's college links. Where those are missing, as for Education locally, the faculty admin sees no college here or anywhere else on the page.
- **Practical internal marks** (`ObtainedMarksPracticalInternal`) have no column in the import layout, so they are not exported. The local database stores none (0 of 993,376 active result rows).
- **One college per file.** An exam's colleges cannot yet be exported together.
- **Importing an export with gaps.** A block with a code but no grade fails validation with "Grade letter is required". Fill it in or clear the block before uploading.
- **A subject the office cannot see** (a subject catalogue outside its subject list, see T4) is written as `#<offering id>`, so its marks are not lost. The import does not accept such a code.
