# Import phase 6 · Convocation lists, marks corrections and the Nepali date table

> **Status, 26 December 2026.** The application publishes semester examination results only (scope decision, `WORKPLAN.md` section 0). The convocation pages described below are hidden: no menu entry, no role holds `convocations.*`, and the controller answers 404 unless `Features:CertificatesAndConvocations` is `true`. The entities, the import script and the imported history stay; `06b_Convocations.sql` is run on production only if the office wants the history in the new database. `06c_MarksCorrections.sql` and `02a_NepaliDates.sql` are unaffected.

This run brings three more FWUEMIS tables into the application: the convocation (grace) lists (`GraceList`, 9 ceremonies, and `GraceListDetail`, 7,846 graduates: roadmap step 6.3), the marks correction log (`ExamSubjectAndMarksCorrection`, 248 rows: step 6.5) and the BS to AD calendar (`NepaliDate`, 29,586 days: step 2.1, left over from Phase 2). With the roll coding import of the same day ([Phase6-roll-coding.md](Phase6-roll-coding.md), step 6.4) this closes Phase 6 of [Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md](../../Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md) except step 6.6, which is skipped (below). Run on the local copy of production on 26 December 2026, twice; not yet on production.

The scripts and their README are in [Migrations/LegacyImport](../../Migrations/LegacyImport/README.md). The certificate import this builds on is [Phase6-certificates.md](Phase6-certificates.md).

## What the analysis found

**Convocation lists.** FWUEMIS built a list per convocation from the transcripts printed in a date window (`prGraceList`) and numbered the graduates "serial/list" (`1234/9`). Every one of the 7,846 rows names an admission that exists, every admission's student is in the application, and 7,843 have a transcript in the register the Phase 6 certificate import filled (3 graduates have none in FWUEMIS either). The grace serials run 1 to n without duplicates in eight lists; the sixth list has 804 rows numbered to 805 (one number was skipped or removed). 259 students appear on two lists because they completed two programs (a bachelor's and then a master's, each with its own admission and transcript); one admission appears on two lists (the fifth and the seventh, the same pass year), which FWUEMIS allowed. The rows carry the registration number, pass year, pass symbol, division in English and Nepali, CGPA and, for two PhD graduates, the thesis subject; 1,965 CGPAs are percentages (the percentage-system programs) and 2 are blank. All nine lists belong to the Office of the Controller of Examinations, but 402 of the graduates are the Engineering office's students: the convocation is the university's ceremony, not one office's.

**Marks corrections.** The 248 corrections (September 2023 to October 2026, by four named FWUEMIS users) each name a marks row that Phase 5 mapped. The base columns hold the mark before the correction and the `*New` columns the mark after it: 193 corrected the theory mark, 20 the internal mark, 24 the practical mark, and for 190 of the 193 theory corrections the FWUEMIS marks row still carries the corrected value today (the other 3 were corrected again later). FWUEMIS never filled `VerifiedBy`, `VerifiedDate` or `IsPublished`. The marks rows imported in Phase 5 already hold the values FWUEMIS held after its corrections, so the log is history, not a change to apply.

**Nepali dates.** 29,586 rows, one per day from BS 2000-01-01 (AD 1943-04-13) to BS 2080-12-30 (AD 2024-04-12), no gaps or duplicates. The application's `NepaliDates` table has had the same four columns since the first migration and was empty; the code converts dates with the NepDate library, so the table is a lookup for scripts and reports.

## What changed

### Convocations: entities, pages and permissions (roadmap Phase 7 item 3)

- **Entities.** `Convocation` (number, name, AD and BS date, the transcript window the list was built from, remarks, active flag, the highest grace number ever given out, `LegacyGraceListId`) and `ConvocationGraduate` (convocation, grace number, student, admission, program, the transcript from the register, and the printed values: registration number, name in English and Nepali, pass year, pass symbol, CGPA, division in English and Nepali, thesis subject, remarks, `LegacyGraceListDetailId`). Both are tenant-scoped. One grace number per convocation and one convocation number per office are unique indexes. Migration `20261226093842_AddConvocations` with its hand-run `.sql`.
- **Service.** `ConvocationService` lists, creates and edits convocations; builds a list from the register: every active, not returned transcript issued in the window puts its student on the list, one graduate per student and program (the latest transcript), students already on any list for that program skipped (a second degree gets its own entry, as the 259 FWUEMIS double graduates show), in issue order, with the next grace numbers; adds one graduate from one transcript; removes a graduate; searches and exports. The next grace number is one above the highest ever given out (`LastGraceNumber`), so a removed graduate's number is never reissued even when it was the last. Students are read without the tenant filter, because a list may hold the other office's graduates. The division's Nepali name comes from the transcript, or from the division bands by English name.
- **Pages** under Results: Convocation Lists (index with graduate counts), Create and Edit, the list page with search, program filter, the build panel (preview the window first, then build), add one by transcript, remove, a printable list and a CSV export with the Nepali text.
- **Permissions** `convocations.view` and `convocations.manage` (group `convocations`), granted to SuperAdmin and FacultyAdmin, not CollegeAdmin: `Migrations/Prod_AddConvocationPermissions.sql`, and the catalog in `Permissions.cs` for development.
- **Audit log** entries for create, update, list built, graduate added and graduate removed (the last at Warning).

### Import scripts, all idempotent (the second run on the local copy inserted nothing)

| Script | What it did on the local copy |
| --- | --- |
| `02a_NepaliDates.sql` | 29,586 `NepaliDates` rows from `legacy.NepaliDate`, keyed by the BS date string. `NepaliDate` joined the staging loader's table list; a target staged before 26 December needs one run of `Load-LegacyStaging.ps1 -Tables NepaliDate` first. |
| `06b_Convocations.sql` | 9 `Convocations` rows (number = `GraceListId`, name = ordinal + " Convocation", the one date each list's rows carry, the BS date from `NepaliDates` for the six ceremonies up to 2023, `LastGraceNumber` = the highest FWUEMIS serial, `legacy.ConvocationMap`) and 7,846 `ConvocationGraduates` rows (`legacy.GraceListDetailMap`): 7,843 linked to the latest transcript of their admission in the register, 402 are the Engineering office's students, 1,965 percentages kept as printed, 2 without a division, 2 with a thesis subject, 0 skipped. |
| `06c_MarksCorrections.sql` | 248 completed `RetotalRequests` rows (`legacy.MarksCorrectionMap`), one per correction through `legacy.MarksMap`, on the marks row's office, form and student. The request's reason is "FWUEMIS marks correction: " plus the office's remark; the original theory mark and grade are the correction's base values, the retotalled theory mark the corrected value (the original where another component was corrected), the retotalled grade the grade the marks row stands at now; every component change, the entry marks, the FWUEMIS user and date are in the admin remarks. No mark, grade or result changed. |

How a convocation graduate is resolved:

| Application column | From |
| --- | --- |
| `TenantId` | the Controller Office (office code `OCE`), for every list and graduate |
| `ConvocationId`, `GraceNumber` | `GraceListId` through `legacy.ConvocationMap`; the part of `GraceNo` before the slash |
| `StudentRegistrationId` | legacy admission → `StudentRegistrationID` → `legacy.StudentRegistrationMap` (as 06a) |
| `StudentAdmissionId` | `legacy.StudentAdmissionMap` |
| `IssuedDocumentId` | the latest active transcript of that admission in `IssuedDocuments` (3 graduates have two; the later one is taken) |
| `ProgramId` | the transcript's program where there is one, else the admission's |
| `RegistrationNumber`, `PassYear`, `PassSymbolNumber`, `Division`, `DivisionNepali`, `ThesisSubject(Nepali)` | as printed on the list |
| `StudentName`, `StudentNameNepali` | the student's current name (the list stored none) |
| `Cgpa` | the printed value as `decimal(5,2)`; percentages kept |
| `AddedDate`, `AddedByUsername` | the convocation date; `FWUEMIS import` |
| `Remarks` | "no transcript in the register" for the 3 without one |

## Why this way

- **A convocation belongs to the office that runs it, and lists graduates of both offices.** Making the graduate rows tenant-scoped to the student's office would split one ceremony's list in two and hide the Engineering graduates from the office that prints it. The row keeps the student's id, and the pages read names without the tenant filter. This is roadmap decision 10, for the office to confirm.
- **The printed values are kept, the name is not.** FWUEMIS stored registration number, pass year, symbol, CGPA and division on the list row because those were printed; the name was read from the student. The application does the same, and stores the name too so the list can be printed without a join through the tenant filter.
- **Grace numbers are never reissued.** The number is printed on the degree certificate; a removed graduate leaves a gap (FWUEMIS's sixth list has one). The convocation's `LastGraceNumber` counter makes this hold even when the removed number was the last.
- **Corrections become completed re-total requests, not a new table.** Since 24 December an approved re-total is how the application corrects a published mark and the request row is its record, so the FWUEMIS log lands where a user looks for corrections, under the Retotaling page, without a second concept. The request has theory fields only; internal and practical corrections are spelled out in the admin remarks. Nothing is applied: the marks already carry the corrected values.
- **The retotalled grade is the grade as the row stands now.** The correction log has the grade before but not after; the current grade is what the correction (and any later ones) produced. The remarks say so.
- **Step 6.6 is skipped.** The 23 `FeePaidDetail` rows are 2023 cash receipts for certificates with no counterpart in the payment logs; they stay in the `legacy.FeePaidDetail` staging table.
- **Ordinal names.** FWUEMIS called three lists "Six", "Seven" and "Eight"; the application names them Sixth, Seventh and Eighth Convocation. The FWUEMIS id is on the row.

## Decisions taken, for the office to confirm

1. All nine convocations belong to the Office of the Controller of Examinations and list the Engineering office's graduates too (roadmap decision 10).
2. The 402 Engineering graduates are listed with their current names from the Engineering office's student records.
3. The three graduates without a transcript in the register stay on the lists with a remark.
4. The 248 corrections are shown as completed re-total requests with no fee; the retotalled grade is the grade the marks row holds today.

## How it was checked

- Each script ran twice on the local copy; the second pass inserted and mapped nothing (`legacy.ImportRun` rows 77 to 78 for 02a, 79 for 06c's second run, and the two 06b runs after the migration was regenerated).
- The reconciliation gained two Phase 6 sections (convocations by list; convocations, corrections and Nepali dates). The local after report is `Plan/import-runs/2026-12-26-<time>-local-after-phase6b.md` (kept locally, the folder is gitignored). The Phase 6 checks: 0 legacy graduates without a map row, 0 whose student or transcript is missing or belongs to another student, 7,843 of 7,846 with a transcript, 259 students on two lists (second degrees) and 1 listed twice for the same program (both as in FWUEMIS), 0 corrections unmapped, 248 requests from the import all Completed, 29,586 Nepali dates with an AD date. The first run of the report showed the 259 as a surprise: the build rule, which had been "one list per student", was changed to "one list per student and program" before this document was finished.
- `ConvocationServiceTests`, 10 cases: create sets the office and refuses a duplicate number; build takes one graduate per student and program from the live transcripts of the window in issue order with running numbers, the printed values and the Nepali division, and records the window; a second build adds nothing and a later convocation skips listed students; a second degree gets its own entry while the same program is refused; the window's edge days count; add by transcript once and refuses a provisional, a returned, a cancelled or an unknown document; removing keeps the number out of use; an inactive convocation takes no graduates and the number is fixed once listed; search by name, registration, program and grace number; another office sees nothing.
- The full suite with the CI filter passes; the solution builds in Release.

## Deploying

In this order, each as the application's database user, before the new code goes out:

1. `FWU.Exam.Management.Infrastructure/Data/Migrations/20261226093842_AddConvocations.sql`: the two tables.
2. `Migrations/Prod_AddConvocationPermissions.sql`: the two permissions and their grants.
3. Stage `NepaliDate`: `Load-LegacyStaging.ps1 -Tables NepaliDate` against production (29,586 rows, under a minute).
4. `Migrations/LegacyImport/02a_NepaliDates.sql`, then `06b_Convocations.sql`, then `06c_MarksCorrections.sql`, over the same token sign-in as the earlier phases, after a database copy and a before reconciliation, with an after reconciliation compared against the local one.

**Effect on existing data.** None of the scripts updates or deletes a row. The Retotaling page gains 248 completed requests dated 2023 to 2026; the Results section gains the Convocation Lists page.

## Left open

Decisions 1 to 4 above; the production run (A8 in `WORKPLAN.md`); a student-facing view of their convocation entry alongside their certificates; Nepali printing of the convocation list; the roll coding workflow (step 6.4 imported the history only).
