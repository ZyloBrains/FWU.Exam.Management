# Import phase 4 · Exam forms: the map, the links and the missing forms

Phase 4 ties every FWUEMIS exam form (`ExamRegistration`, 259,524 rows) to one application exam form, links those forms to their students, carries the FWUEMIS fields onto them, and inserts the forms that did not exist here. Run on the local copy of production on 24 December 2026, then on production the same day (see the last section).

The roadmap is [Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md](../../Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md); the scripts and their README are in [Migrations/LegacyImport](../../Migrations/LegacyImport/README.md). Phase 3 is in [Phase0-3-student-master.md](Phase0-3-student-master.md).

## What the analysis found, and why the roadmap's plan changed

The application held 380,359 tenant-1 forms against 259,524 in FWUEMIS. They are two layers left by two earlier imports:

- **Placeholders** (238,969): the first FWUEMIS import kept the legacy `ExamRegistrationID` as the form id and put the symbol in `ExamRollNumber`. The forms sit in 155 level-wide schedules of the wrong program (one is "UG Sixth Semester Supplementary Examination 2021" with 22,667 forms); 3,765 carry subject marks, the rest nothing.
- **Workbook forms** (140,149): the Excel result import created its own forms, under new ids, in per-program, per-college schedules named like "M.Ed. Sem 3 Partial 2026 (SCH016)", every one with its marks.

So most legacy forms had two counterparts here, and the roadmap's step "match on symbol plus year, semester, exam type and program" had to decide which. Three more facts shaped the scripts:

- **Program belongs in the key.** Without it, 9,621 extra candidates appeared in another program, and every one of them named a different student in `ResultRecords`; with it, no legacy form had more than one candidate.
- **Semester from Year and Part.** 2 × (Year − 1) + Part for semester programs, read off the workbook forms that already carry the same symbol, year and exam type (for example BBS: I/I → 1 on 11,667 forms, I/II → 2 on 8,670, through IV/II → 8). The yearly BBS (program 7) uses the year number itself. Year V maps to semesters 9 and 10, which exist.
- **The symbol column is globally unique.** `ExamRegistrations.SymbolNumber` has a unique filtered index, and FWUEMIS reused 42,396 symbols across years, so the roadmap's "copy the roll number into the symbol column on 248,899 rows" cannot run. The symbol is copied only where the index allows it; elsewhere it stays in `ExamRollNumber`, which the marks, attendance and publishing code already read as the fallback.

## What changed

**Schema.** Migration `20261224095258_AddLegacyExamFormFields`: eight columns on `ExamRegistrations`, all empty on existing rows: `LegacyExamRegistrationId`, `LegacyExamScheduleId`, `LegacyYear`, `LegacyPart`, `LegacyResultStatus`, `LegacyDivision`, `IsBack`, `IsWithHeld`; one filtered index on the legacy form id. No existing row changes.

**Scripts**, in run order, each in one transaction, each idempotent (the second run on the local copy changed nothing):

| Script | What it did on the local copy |
| --- | --- |
| `04a_ExamRegistrationMap.sql` | The key view `legacy.vExamRegistrationKey` and the map: 117,789 legacy forms to their workbook twin; 133,534 to the placeholder with their id; 3,697 to a placeholder with their id that sits in the other office (`id, other tenant`); 4,504 left for 04f. 0 ambiguous, 0 claimed twice; 3 candidates whose published result named another student were refused. |
| `04b_DeactivateDuplicatePlaceholderForms.sql` | Of the 114,605 placeholders whose legacy form has a workbook twin, 111,014 that carry no marks, hall ticket or retotal request were set inactive with a note in Remarks; 3,590 that carry marks were kept and listed in `legacy.ExamRegistrationDuplicate`. Nothing deleted. |
| `04e_PlaceFormsInProgramSchedules.sql` | 128,533 placeholder-only forms moved from the generic schedules to the schedule for their program, semester instance, exam type and college; 46 semester instances and 2,342 schedules created in the workbook import's shape (name, code such as `BBS-S3-REG-2024-SCH016`, inactive, 10:00 to 13:00). 5,001 placeholders that carry marks were not moved. Every moved form's schedule now equals its legacy key (checked: 0 differences). |
| `04f_InsertMissingForms.sql` | 4,504 forms inserted: 3,134 with their FWUEMIS id, 1,370 with a new id because the id was taken; 4 semester instances and 136 schedules created; all have a student; 1,398 hold the symbol in `ExamRollNumber` only. |
| `04c_FormSymbols.sql` | 69,326 symbols copied into `SymbolNumber`; 45,003 left because another form already carries the symbol, 24,805 because several forms in the run share it; 148 active forms have neither symbol nor roll number. |
| `04d_FormStudentLinksAndLegacyFields.sql` | On the 255,020 mapped forms: 249,624 student links set (0 legacy students missing); legacy form id on all; legacy schedule id 170,827; year and part on all; result status 222,043; back paper 12,144; SGPA 2,981; attendance 850; remarks 51,457. FWUEMIS has no division, fee, registration date or withheld flag on any form. |

**Reconciliation.** `01_Reconciliation.sql` gained three Phase 4 sections (map by match, exam form checks, duplicates by action). The local after report is `Plan/import-runs/2026-12-24-1620-local-after-phase4.md` (kept out of git; it names students).

| Check | Before | After |
| --- | --- | --- |
| Legacy forms without a map row | 259,524 | 0 |
| Active tenant-1 forms | 380,358 | 274,176 (109,591 inactive duplicates) |
| Active forms without a student | 388,014 | 27,376 |
| Active forms whose schedule program differs from the student's admission program | 106,850 | 15,745 |
| Active forms in a schedule of the other office | 13,593 | 9,560 |
| Pairs of active forms sharing office, symbol and schedule | 14,921 | 4,385 |
| Exam schedules | 4,346 | 6,824 |

The 27,376 active forms still without a student are 23,601 workbook forms with no FWUEMIS counterpart by the key, 3,767 other tenant-1 forms (the 1,241 non-workbook forms with marks and the odd-symbol placeholders below) and 8 Engineering forms.

## Why this way

- **Twin first, placeholder second.** The workbook form carries the marks and sits in the right schedule; the placeholder carries nothing and sits in the wrong one. Mapping to the twin and retiring the bare placeholder leaves one form per legacy form with the marks on it. Deactivation rather than deletion keeps the row and its id for the audit trail and makes the step reversible.
- **Keep every placeholder that carries marks.** 3,590 placeholders with marks also have a workbook twin with marks: two active forms for one legacy form. Which marks are right is a Phase 5 question (the marks comparison), not a Phase 4 one, so both stay.
- **Move placeholders instead of leaving them.** Phase 5 writes marks onto forms through the schedule's program and subject offerings; a form in a schedule of the wrong program cannot take them. Moving the form changes only its schedule, year and program columns and is recorded per form in `legacy.ExamRegistrationMove`.
- **Schedules keyed as the workbook import keyed them**: program, semester instance, exam type and college, created inactive so they do not appear as open exams.
- **No result confirmation.** FWUEMIS marks 172,915 of the mapped forms as confirmed. Setting `IsResultConfirmed` now would engage the P3 lock and block the Phase 5 marks import; the office confirms after the marks are in and compared.
- **No SGPA overwrite.** 5,222 mapped forms carry a workbook SGPA that differs from the FWUEMIS one. The script fills only empty values; the difference list is for Phase 5 step 4.

## Decisions taken in the scripts, for the office to confirm

1. A workbook form is a twin only in the legacy student's own program; a candidate whose published result names another student is refused (3 cases).
2. The yearly BBS (program 7) maps Year to semester number; every other program uses 2 × (Year − 1) + Part.
3. Bare duplicate placeholders are inactive, not deleted. The 1,370 placeholders whose symbol differs from the legacy symbol (a different coding) were not mapped; their legacy forms were inserted instead, so 1,081 legacy forms now have an inserted form and an active odd-symbol placeholder. The office should say whether those placeholders are retired.
4. 3,697 legacy forms map to a placeholder that sits in the other office (tenant-1 students' forms in tenant 2 and 110 Engineering forms in tenant 1). The scripts do not move forms between offices; 9,560 active forms still sit in a schedule of the other office.
5. College ids are used as they are: legacy college 1 is "UNIVERSITY CENTRAL CAMPUS" (SCH001) while the application's college 1 is SCH099. Still the open Phase 3 question.

## How it was checked

- Every script ran twice on the local copy (first pass 6, 3, 6, 2, 2 and 7 seconds; second pass inserted, moved and filled nothing; `legacy.ImportRun` rows 21 to 32).
- The three workers developed on separate restored copies of the database, each with a provisional map built by the same key; the integration run above is on the main copy with the real map.
- Spot checks after the run: 0 moved forms whose schedule disagrees with the legacy key; 0 mapped forms without a student; 0 mapped forms whose legacy id differs from the map.
- The application builds in Release and the full suite passes (936 tests) with the new entity columns.

## Run on production, 24 December 2026

A copy `FWU.Exams-before-phase4-20261224` was made on the same server first (the Phase 3 copy `FWU.Exams-before-import-20261224` is still there too). Then, over the same token sign-in as Phase 3: the migration `20261224095258_AddLegacyExamFormFields` (1.4 seconds, no row changed), the baseline reconciliation (`Plan/import-runs/2026-12-24-1647-prod-before-phase4.md`, kept locally; the exam-form figures equalled the local copy's), and the six scripts in order. Every script reported the same counts as the local run:

| Script | Production | Time |
| --- | --- | --- |
| 04a map | 255,020 mapped (117,789 twin, 133,534 id, 3,697 id in the other office), 4,504 left | 9 min |
| 04b duplicates | 111,014 placeholders deactivated, 3,590 with marks kept | 8 min |
| 04e schedule moves | 128,533 forms moved, 46 semester instances and 2,342 schedules created, 5,001 with marks left | 8 min |
| 04f inserts | 4,504 forms inserted (3,134 with the FWUEMIS id), 4 semester instances and 136 schedules created | 20 min |
| 04c symbols | 69,326 filled, 45,003 and 24,805 left in the roll column | 1.5 min |
| 04d links and fields | 249,624 students linked, legacy ids on 255,020, result status 222,043, back paper 12,144 | 4 min |

The first five ran on the Basic tier (5 DTUs); the office scaled the database to Standard S0 during the last one, which cut its connection, and it was run again from the start on S0 (its transaction had rolled back, so nothing was applied twice). The second full pass was not run on production; the local copy proved it.

Tenant 2 (Engineering) after the run: 14,157 active forms and 1,424 inactive; the 1,424 are placeholders of other faculties' students that the first import parked there (no voucher, enrollment, marks or student application on any of them); 3,032 Engineering placeholders moved from tenant-1 generic schedules into Engineering schedules; all 6,837 forms with vouchers untouched apart from empty columns filled. Checked directly on production: 0 deactivated or moved forms carry a voucher, an enrollment or a student application; 0 mapped forms lack a student.

## Left open

Decisions 3 to 5 above; the SGPA differences and the 3,590 double-marked legacy forms go to Phase 5 step 4; the symbol column's global uniqueness is a product decision (keep, and read `ExamRollNumber` as the fallback as the code does today, or make it unique per schedule). Phase 5 (subject marks) is next.
