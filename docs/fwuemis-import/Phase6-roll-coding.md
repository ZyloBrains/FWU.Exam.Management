# Import phase 6 · Roll coding: the anonymised-marking register

Roadmap step 6.4, 26 December 2026. FWUEMIS `ExamRollNoCoding` (79,590 rows, exams of 2022 to 2026) into the new table `ExamRollCodings`. Script `Migrations/LegacyImport/06d_ExamRollCoding.sql`; migration `20261226091926_AddExamRollCodings`. Run on the local copy; the production run is recorded at the end of this page.

The office marks answer sheets anonymously: before the sheets go to the examiner a code number replaces the symbol number on each sheet, the examiner's mark is entered against the code, and the office decodes the code back to the symbol number afterwards. FWUEMIS keeps one row per coded sheet. The application has no page for this workflow yet (roadmap Phase 7 item 4, open decision 6: whether coding continues); this import keeps the history so no sheet's trail is lost and so the office can look up how a mark was arrived at.

## What the analysis found

- 79,590 rows, all with a code number; 79,372 with a decoded symbol, 79,391 with a mark, 68,011 verified. `CodingValue`, `CentreNo`, `OMConfirm` and the second-tab columns are empty on every row: the office never used the centre offset or the double entry here. Coding was done by nine users (Ritu 43,529, Laxman 17,154, Parash 12,265, the rest under 5,000) between May 2023 and October 2026.
- FWUEMIS holds two marks per sheet: `EntryMark`, the mark as the examiner wrote it, and `OM`, the mark scaled to the subject's theory full marks. 45,883 sheets were marked out of 100 and scaled to 60 (ratio 0.6); on 32,467 the two are equal; the remaining ratios (0.5, 0.7) are the same scaling with rounding. Both are kept.
- A decoded symbol is matched to a form the way the FWUEMIS views `VwExamRollNoCoding` and `vwExamRollNoCodingMissing` do it: same academic year, year and part, same symbol, the subject's program; **without the exam type**. Matching with the exam type as well leaves 12,231 rows without a form, 11,868 of which are sheets coded as `Regular` whose form is a `Partial` exam of the same year and part. With the FWUEMIS rule 79,227 rows find exactly one form (no row finds two); 363 find none: 218 have no decoded symbol, 145 carry a symbol no form of that year, part and program has.
- Every one of the 79,227 forms is in `legacy.ExamRegistrationMap`, and 79,224 have a marks row for the coded subject that is in `legacy.MarksMap`; 3 forms have no marks row for that subject. The coding's `OM` equals the application's theory mark on all but 131 of them (older rows where a marginal-pass adjustment moved the result mark; the coding row keeps the examiner's mark, the result row the published one).
- The 592 FWUEMIS subjects involved map to 591 offerings. For the Engineering office the result rows sit on other offerings than `legacy.SubjectDetailMap` points to (curriculum versions), on 11,002 rows; the coding row takes the result row's offering so the two agree.

## What changed

**Schema**: new table `ExamRollCodings` (migration `20261226091926_AddExamRollCodings`, hand-run SQL beside it), one row per coded sheet. Nothing existing changes; no page reads it yet. Indexes: (`TenantId`, `AcademicYearId`, `ExamTypeId`, `SubjectOfferingId`, `CodeRollNumber`), not unique because two FWUEMIS subjects can share one offering; `ExamSubjectResultId`; `ExamRegistrationId`; filtered `LegacyExamRollNoCodingId`; plus the foreign keys.

**One script**, idempotent (the second pass on the local copy inserted nothing):

| Script | What it did on the local copy |
| --- | --- |
| `06d_ExamRollCoding.sql` | 79,590 `ExamRollCodings` rows inserted, one per legacy row, with `LegacyExamRollNoCodingId` set and a `legacy.ExamRollNoCodingMap` row each. 67,359 linked to a form of the same exam type (`form, same exam type`), 11,868 to a form of another exam type (`form, other exam type`), 363 to no form (`no form`; 218 of them have no decoded symbol). 79,224 linked to their result row; 3 forms have no marks row for the subject. 46,923 marks scaled; 131 obtained marks differ from the result row's theory mark; 68,011 verified. 0 skipped, 0 ambiguous. 9 seconds. |

How a row is resolved:

| Application column | From |
| --- | --- |
| `TenantId` | The form's office; without a form, the offering's |
| `AcademicYearId` | `legacy.AcademicYearMap` for that office |
| `ExamTypeId` | `ExamTypeID` as coded (ids are the same in both systems); the form's type may differ, see above |
| `SubjectOfferingId` | The result row's offering when the sheet leads to one; else `legacy.SubjectDetailMap` |
| `ExamScheduleId` | The result row's schedule, else the form's, else empty |
| `CodeRollNumber` | `CodeRollNo` |
| `DecodedSymbolNumber` | `DcodeRollNo`, trimmed |
| `ExamRegistrationId` | The form matched as above, through `legacy.ExamRegistrationMap` |
| `ExamSubjectResultId` | That form's marks row for the subject (active first), through `legacy.MarksMap` |
| `EnteredMark`, `ObtainedMark` | `EntryMark`, `OM` as decimals |
| `IsVerified` | `IsVerified`, null as false |
| `CodedByUsername`, `CodedDate` | `CreatedBy` through `legacy.[User]`, `CreatedDate` |
| `MarkEnteredByUsername`, `MarkEnteredDate` | `CreatedByTab1` through `legacy.[User]`, `CreatedDateTab1` |
| `LegacyYear`, `LegacyPart` | `Year`, `Part` |
| `LegacyExamRollNoCodingId` | `ExamRollNoCodingID` |

Not carried: `CodingValue`, `CentreNo`, `OMConfirm`, `ModifiedBy`/`ModifiedDate` and the second-tab columns (empty on every row).

## Why this way

- **Match without the exam type, as FWUEMIS does.** The exam type on the coding row is what the office chose on the coding screen; the form's type is what the student sat. FWUEMIS's own marks-entry and missing-decode views join on year, part and symbol only, so that is how the office read these rows. The coding row keeps the coded type and links to the actual form; the reconciliation counts the 11,868 rows where they differ.
- **Keep both marks.** The entered mark is the examiner's; the scaled one is what went on the ledger. Keeping both lets a retotal be checked against the sheet.
- **Take the offering from the result row.** A coding row that pointed at a different offering than its own result row would be two subjects for one sheet.
- **Import rows with no form.** The 363 rows without a form are still coded sheets with marks; the office can decode them later or leave them. They carry the symbol as text.
- **No page.** Whether anonymised marking continues in the application is open decision 6; building the workflow before the office decides would be wasted. The data is in place for either answer.

## Decisions taken, for the office to confirm

1. The exam type kept on the coding row is the one chosen when coding, not the form's.
2. The 131 sheets whose examiner mark differs from the published theory mark stay as they are on both sides; the difference is visible in the reconciliation and the data, not altered.
3. The 145 rows with a decoded symbol no form carries were imported without a form link.

## How it was checked

- The script ran twice on the local copy; the second pass inserted and mapped nothing (`legacy.ImportRun` rows 73 and 74).
- Every linked result row belongs to the linked form; every linked row's office and academic year equal the form's; no code number is shared within one office, year, exam type and offering. Against the form's schedule the exam type differs on 12,226 rows: the 11,868 matched to a form of another legacy type, plus 358 whose form Phase 4 placed in a schedule of another type.
- Spot checks: legacy row 1 (code 186, decoded 7920280, entered 51, obtained 31) links to the form with that symbol and its result row with theory mark 31; legacy row 268 (coded `Regular`, form `Partial`) links to the Partial form; a row with no form keeps its symbol as text.
- The reconciliation gained three Phase 6 sections (roll coding by academic year, map by match, checks); the local after report is `Plan/import-runs/2026-12-26-1511-local-after-phase6-roll-coding.md` (kept locally, the folder is gitignored). Every check is clean: 0 legacy rows unmapped, 0 result rows on another form or offering, 0 rows whose office or academic year differs from the form's, 0 shared code numbers; the 145 symbol-without-form rows, the 131 mark differences and the 12,226 exam type differences are the ones explained above.

## Run on production

Not yet run on production.

## Left open

The roll coding page itself (Phase 7 item 4) and open decision 6; the Nepali certificate templates; convocations (6.3) and marks corrections (6.5), which another branch carries.
