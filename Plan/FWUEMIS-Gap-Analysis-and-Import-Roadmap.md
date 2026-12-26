# FWUEMIS → FWU Exam Management: gap analysis and data import roadmap

Date: 23 December 2026
Source: `FWUEMIS` on `(localdb)\MSSQLLocalDB` (legacy copy; last writes 15 Oct 2026 for exam forms and marks, 27 Oct 2026 for printed documents, 13 Aug 2026 for student registrations).
Target: `FUExamsDb` on the same LocalDB instance. Its row counts (394,845 exam forms, 669,171 subject results, 151,100 result records) are the production counts recorded in `AUDIT-REMAINING-WORK.md` on the same day, so it is treated as a faithful copy of production.

This document replaces the July 2026 migration plan (`FUEMISLegacyMigration.md`, since removed), which was written before any data had been moved. It records what has already been imported, what is still missing, where the new application does not yet follow the FWUEMIS way of working, and the order in which the remaining data should be imported.

---

## 1. Summary

1. **Student master data is in.** All 44,641 student registrations were copied from FWUEMIS with their original IDs (44,632 match on both ID and registration number). Reference data (9 faculties, 45 programs, 53 colleges, 194 college programs, 14 batches, exam types, boards, genders, ethnic groups, grade groups and grade points) is complete and ID-aligned.
2. **Exam forms are mostly in, but through Excel, not from the database.** The 394,845 exam forms were created by the Result Import page from workbooks ("Imported from legacy FWUEMIS (Managementresult.xlsx)" and so on). 256,425 of the 259,524 legacy forms (98.8%) can be found by symbol number. The 3,099 missing ones are from 2025 and 2026, entered in FWUEMIS after the workbooks were exported.
3. **Per-subject marks are badly incomplete.** FWUEMIS holds 1,136,240 subject-mark rows; the new database holds 669,171, of which 34,472 belong to the Engineering tenant and came from another source. On the 75,913 forms whose symbol number is unique in both databases, FWUEMIS has 335,891 subject rows and the new database has 51,298. The workbooks carried the student totals (now in `ResultRecords`) far better than the subject detail.
4. **Links were not carried.** 388,015 of 394,845 forms have no `StudentRegistrationId`, 394,264 have no `SemesterEnrollmentId`, and the symbol number sits in `SymbolNumber` for some import batches and in `ExamRollNumber` for others (248,899 rows). Student admissions were re-created rather than copied (only 5 of 46,861 keep the legacy ID), so nothing that FWUEMIS keys by `StudentAdmissionID` (printed documents, convocation lists) can be imported until an admission map is built.
5. **Whole FWUEMIS functions have no home yet:** the certificate issue register (24,264 transcripts, provisional, migration and original certificates), convocation (grace) lists (7,846 graduates over 9 convocations), roll-number coding and decoding (79,590 rows), the division table (26 CGPA bands), the marks correction log, guardian and address data, the Nepali date table, and a set of result-processing rules (absent, expelled, not-qualified and withheld tokens, component-wise pass, result confirmation, threshold moderation, marginal pass).
6. **FWUEMIS is still being used.** Forms, marks and certificates were written in it in October 2026. A freeze date is needed, and every import step below is written to be re-runnable so a final delta can be taken on that date.

---

## 2. Where the data stands today

| Area | FWUEMIS | FUExamsDb (new) | State |
| --- | --- | --- | --- |
| Faculty, Program, College, CollegeProgram, Batch, Level, ExamType | 9 / 45 / 53 / 194 / 14 / 4 / 5 | same counts, same IDs | Done |
| AcademicYear | 15 (2013 to 2027) | 24 rows: IDs 1 to 14 belong to tenant 2, IDs 19 to 28 to tenant 1, no 2027 | Check which IDs the tenant-1 legacy rows point at |
| Grade groups and points | 12 groups, 1,212 points, 74 program-batch mappings | 12 groups, 1,212 points, 13 grading schemes, 86 scheme-program rows | Done |
| StudentRegistration | 44,651 | 44,641 with legacy IDs | 10 missing (added in FWUEMIS after export) |
| StudentAdmission | 46,887 (2,193 students have more than one) | 46,861, new IDs, one per registration; 2,233 have no registration link | 26 missing; ID map needed; multi-admission unsupported |
| StudentQualification | 8,427 rows plus SLC, HSS, Bachelor and Master columns on 20,859 students | 8,196 | 235 rows missing; flat columns never imported |
| Father and mother names | 44,478 / 44,118 | `StudentGuardians` is empty | Not imported |
| Student address | district on 22,384, text address on 39,461 | 633 students have an address | Not imported |
| SubjectDetail | 2,464 (2,389 active) | 3,097 catalog rows, 21,777 offerings across 44 curriculum versions | 40 active subject codes have no catalog row |
| ExamSchedule | 107 (level × semester × year) | 4,346, of which 4,218 auto-created per program for the import | Different granularity, no map |
| ExamRegistration (exam form) | 259,524 | 394,845 (380,359 tenant 1) | 3,099 legacy forms missing; links and symbol column need repair |
| ExamSubjectAndMarksRegistration (subject marks) | 1,136,240 | 669,171 (634,699 tenant 1) | Largest gap, see section 1 point 3 |
| ResultRecords (published totals) | derived in FWUEMIS views | 151,100 | Keep; backfill after marks import |
| ExamRollNoCoding | 79,590 (2022 to 2026) | `ExamRollCodings` since 26 Dec 2026 (migration `20261226091926_AddExamRollCodings`), filled by `06d_ExamRollCoding.sql` | Imported (local copy); history only, no page yet |
| PrintedDocument / Return | 24,264 / 257 | no table | Missing |
| GraceList / GraceListDetail | 9 / 7,846 | `Convocations` and `ConvocationGraduates` since 26 Dec 2026 (migration `20261226093842_AddConvocations`), filled by `06b_Convocations.sql`; Convocation Lists pages | Imported (local copy), all 9 lists and 7,846 graduates |
| ExamSubjectAndMarksCorrection | 248 | since 24 Dec 2026 an approved RetotalRequest writes the marks and recomputes the published record (the G1-G3-retotal-portal-fees write-up (removed from the repo 27 Dec 2026; in git history)); `06c_MarksCorrections.sql` imports the log as completed requests | Imported (local copy), all 248 |
| Division (CGPA bands) | 26 | no table | Missing |
| NepaliDate | 29,586 | `NepaliDates`, filled by `02a_NepaliDates.sql` (26 Dec 2026) | Imported (local copy) |
| FeeName / FeeDetail / FeePaidDetail | 15 / 29 / 23 | ExamFees, BillTitles, payment logs | Fee catalogue for certificates missing |
| Examiner, ExaminerSubject, AnswerSheetDispatch | 1 / 6 / 0 | none | Tiny, optional |
| User, UserType, UserPrivilege | 15 / 9 / 273 | ASP.NET Identity with 4 roles and 231 permissions | Not needed; map staff by hand |
| AuditTrial, UserLog, `_` scratch tables | 901,165 / 16,087 / 70 tables | | Do not import |

Breakdown of the 3,099 missing exam forms: academic year 2026: 3,037; 2025: 62. By program the shortfall is B.Ed. 1,925, Civil Engineering 431, BA LLB 282, Computer Engineering 265, the rest under 100 each.

---

## 3. What FWUEMIS has that the new application lacks

### 3.1 Tables with no equivalent entity

| FWUEMIS table | What it is | Rows | Proposed entity |
| --- | --- | --- | --- |
| PrintedDocument, PrintedDocumentReturn | Issue register of Transcript (9,199), Migration (6,198), Provisional (6,106) and Original (2,756) certificates: issue number, document numbers, end year, CGPA, prepared and printed dates, reprint, return | 24,264 / 257 | `IssuedDocument`, `IssuedDocumentReturn` |
| GraceList, GraceListDetail | Convocation lists: grace number per convocation, pass year, pass symbol, division (English and Nepali), CGPA, convocation date, PhD subject | 9 / 7,846 | `Convocation`, `ConvocationGraduate` |
| ExamRollNoCoding | Anonymised marking: code roll per subject and centre, obtained mark entered against the code, decoded roll, two-tab double entry, verified flag | 79,590 | `ExamRollCoding` |
| Division | CGPA bands to division name (Distinction, First, Second, Pass; Nepali names) by level and faculty, OLD and NEW regimes | 26 | `DivisionRule` |
| ExamSubjectAndMarksCorrection | Office corrections to a published mark with old and new values, reason, verifier | 248 | `MarksCorrection` |
| ProgramGroup | Subject-combination groups inside a program (ENG+JMC, BDS+SOC, Physics, Account); 18,319 admissions reference one | 85 | `ProgramGroup` |
| ProgramYearPart | Year/part display names and total full marks per program | 15 | fold into `ProgramSemester` |
| FeeName, FeeDetail | Fee catalogue with budget codes (transcript, provisional, migration, convocation, duplicate marksheet, retotal) | 15 / 29 | extend `BillTitle` (**done 24 Dec 2026**: `BillTitle.Code`, schedule fee links, the 29 titles seeded; the G1-G3-retotal-portal-fees write-up (removed from the repo 27 Dec 2026; in git history)) |
| NepaliDate, CalenderMonthInfo, CalenderYearInfo | BS to AD calendar | 29,586 / 1,008 / 165 | `NepaliDates` (exists, empty) |
| Examiner, ExaminerSubject, Designation, IdentificationType, AnswerSheetDispatch(Detail) | Examiner register and answer-sheet dispatch | tiny | optional, later |
| GlobalSetting | Office switches: double entry, Nepali labels per entity, registration and subject code lengths, full-mark check, previous-semester compulsory, max years to complete | 1 | tenant settings |

### 3.2 Columns missing on entities that already exist

**StudentRegistration**: FatherName, FatherNameNep, MotherName, MotherNameNep (go to `StudentGuardians`); DistrictID, LocalLevelID, WardNo, FullAddress (go to `Addresses`); SLC, HSS, Bachelor and Master board, passed year, symbol number and division (go to `StudentQualifications`); FullNameNepali (`NepaliName`, 4,946 of 5,052 already copied); EthnicGroupID (2,800 set); NationalityID; HasSubmittedMigration (43,936 true) and MigrationIssuedDate (no field); OldRegId; Remarks.

**StudentAdmission**: BatchID (the new entity has only AcademicYearId); ThesisTitle, VivaDate, VivaSubmissionDate (1,118 Master and MPhil students); Specialization and SpecializationNep (6,003); ProgramGroupID (18,319); EndYear (1,118); CGPA; ERegNo; AdmissionDate is present.

**ExamRegistration**: Year and Part (derivable from the semester instance, but the legacy values must be kept for the map); ResultStatus Pass 101,209 / Fail 124,024 / DNS 1,250 (the new form has a workflow `Status` and the published result lives in `ResultRecords`); IsResultConfirm and ResultConfirmDate (172,915 confirmed: this is the lock that stops a published result from changing); IsBack (12,148: student re-appearing with a backlog); IsWithHeld; SGPA (carried for 190,756 forms); FeeEnclosed; AttendancePercentage; CentreDistrictID; ExamRollNoCoding.

**ExamSubjectResult**: GradePoint per subject (FWUEMIS stores it, the new app recomputes from the scheme); InternalMarksConfirm (double entry for internal marks; theory and practical confirm columns exist); PracticalGrade, InternalGrade, ObtainedGrade (component grades; the new entity has theory and practical letters only); IsAbsent, IsNQ, IsElective, IsExtraElective, IsVerified, IsAbsentConfirm; Rem (INC on 323,520 rows, `*` on 23,945, `**` on 9,878); Threshold (moderation factor); InternalMarksDeviated and percent; RowIndex, LedgerRowIndex, RN (ledger order); AnswerSheetDispatchID.

**Marks are text in FWUEMIS and numbers in the new app.** Non-numeric theory marks: `Abs` 38,405, blank 12,668, `Exp` 1,835 (expelled), `Av` 1. Grade letters include `Abs` (40,601), `NQ` (500), `Exp` and `WH`. The new `ExamSubjectResult` has float mark columns and no status column, so these tokens have nowhere to go. A `MarkStatus` (Normal, Absent, Expelled, NotQualified, Withheld) column, or equivalent flags, is a prerequisite for the marks import.

**Program**: IsSemester (BBS yearly L004 and the other yearly programs), Duration already present, MaxExamAttempt, MaximumYearForCompletion, HasInternalMark, IsGradingSystem, IsIntemarksDeviationApply, IsDeviationReduced, ProgramNameNepali, DegreeNameNepali.

**College**: CollegeNameNepali exists; ScholarshipSeat, TotalNoOfRoom, TotalStudentCapacityForExam (used for centre assignment) and ChairmanName are missing. District and municipality live in `Addresses` in the new model; confirm every college has one.

**AcademicYear**: IsChanceYear, EngYear (the BS year, 2070 to 2083), AcademicYearNameNepali.

**Faculty, Level, Subject**: Nepali names exist on Faculty and College only in FWUEMIS; the new app has `AcademicYearNameNepali` and `CollegeNameNepali` but no Nepali name on Program, Subject, Level or Division, which Nepali-language certificates need.

### 3.3 Business rules FWUEMIS applies that the new application does not

Taken from the stored procedures and views in FWUEMIS.

| Rule | FWUEMIS | New application |
| --- | --- | --- |
| Double entry of marks | Marks and Confirm columns for theory, practical and internal; `ResultProcessing` lists every mismatch before a result is processed; coding sheets also have two tabs | Theory and practical confirm columns exist; no internal confirm; no mismatch report found |
| Mark tokens | `Abs`, `Exp`, `NQ`, `WH` set the grade letter to the token and grade point to 0 | Not representable (float marks) |
| Component-wise pass | A subject fails if theory, internal or practical is below its own pass mark; the grade letter becomes the failing component's grade, grade point 0 (`prUpdateThreshold`, last three updates) | `IsStudentPassing` checks theory and practical; confirm internal is covered |
| Result status | Pass if no subject has grade in (F, Abs, NQ, WH), else Fail; DNS for did-not-sit (`prPassStatus_BatchWise`) | `PublishResultsService` sets Pass or Fail on any failing subject; no DNS, no token handling |
| SGPA | Σ(credit × grade point) ÷ Σ credit, two decimals (`prCalculateSGPA`) | Same formula in `PublishResultsService` |
| Grading scheme selection | Grade group chosen by program and batch list (`GradeGroupMapping.BatchIds`) | Scheme chosen by program and academic year (`GradingSchemePrograms`); equivalent, verify batch coverage after import |
| Division | CGPA band by level and faculty, OLD and NEW regimes, English and Nepali names (`Division` table) | None |
| Result confirmation | `IsResultConfirm` locks a form; grade updates skip confirmed forms | No lock after publishing |
| Threshold moderation | For Civil Engineering batches before 2021: threshold = full marks ÷ highest total per subject per year, grades recomputed from moderated totals (`prUpdateThreshold`) | None; historical, store the value and do not reimplement unless asked |
| Marginal pass | Office bumps theory marks in a band (for example 24 to 29 out of 60 set to 30) for a chosen exam (`prMarginal`) | None; needs a policy decision |
| Registration number | `FF-YYYY-L-CC-NNNN` for levels 1 and 2 (faculty code, academic year, level, college code, 4-digit index per academic year); `M-YYYY-FF-03-CC-NNNN` for MPhil; `D-` for PhD (`GenerateRegNo`) | Own generator with `StudentRegistrationIndex`; new numbers such as `HS-2026-1-17-6585` follow the same shape. Verify MPhil and PhD prefixes |
| Symbol (exam roll) number | 7 digits, for example `8370495`; reused across years (42,396 duplicates), so always matched together with the academic year | `SymbolNumberService` with prefix per exam type; compatible |
| Roll coding and decoding | `CodeRollGenerate` lists forms per subject, codes assigned, marks entered against the code, decoded back (`ExamRollNoCoding`) | None |
| Convocation list | Students with a Transcript printed in a date window, last exam symbol, CGPA and division, grace number per convocation (`prGraceList`) | None |
| Certificate register | Transcript, Provisional, Migration, Original with issue numbers, reprint and return (`PrintedDocument`) | None (Marksheets page prints a marksheet only) |
| Ledger report | Wide ledger up to 12 subjects: theory, practical, internal, total, grade, grade point, credit, grade value, deviation, NQ marker, EE exclusion (`VwLedgerDetail`) | Marks ledger PDF and Excel export per schedule and college exist; compare columns |
| Result summary | Appeared and passed by academic year, level, faculty, year/part, exam type, program and college (`VwResultSummary`) | `Reports/Summary` exists; compare |
| Subject triplicate | `VwSubjectTriplicate` | `SubjectTriplicate` and `TabulationTriplicate` reports exist |
| Result for web | `prSelectResultForWeb` flat result for publishing | `ResultRecords` and Publish Results page |
| UGC data, question packeting, centre assignment, absentee entry | `GenerateUGCData`, `prQuestionPacketing`, `prExamCentreAssign`, `prInsertAbseentes` | Exam centre distribution exists; the others do not |

### 3.4 Data-model conflicts that need a decision

1. **One admission per student.** Migration `20260807162810_EnforceStudentAdmissionRegistrationOneToOne` makes `StudentAdmission` one-to-one with `StudentRegistration`. FWUEMIS has 2,193 students with more than one admission (second program, re-admission). Options: allow many admissions per registration again, or import only the latest admission and keep the others in a history table.
2. **Exam schedule granularity.** FWUEMIS: one schedule per level, semester and year (107). New: one per program, semester instance and exam type (4,346). Keep the new granularity and store the legacy schedule ID in the map.
3. **Academic year per tenant.** The new table has one row per tenant for the same year. Decide which rows the legacy tenant-1 data should use and fix the import to use them consistently.
4. **Where the published result lives.** FWUEMIS keeps result status and SGPA on the form; the new app keeps the workflow status on the form and the published values in `ResultRecords`. Recommendation: carry `ResultStatus`, `SGPA` and `IsResultConfirm` onto the form as read-only legacy columns and regenerate `ResultRecords` from them where a record is missing.

---

## 4. What the new application adds (no action, for completeness)

Online exam forms and payments (eSewa, Khalti, ConnectIPS), entrance applications, admit cards, symbol number generation, centre distribution, college-admin marks entry with drafts, result import from Excel with validation, retotal requests, semester enrollment and promotion, notifications (SMS, email), tenant and faculty scoping, audit log, role permissions. None of these exist in FWUEMIS and none are affected by the import, except that imported forms must be excluded from payment and enrollment checks.

---

## 5. Roadmap

Each step names the source, the target, the matching key, the volume and the check that proves it worked. Every step writes to a map table in a `legacy` schema inside `FUExamsDb` so it can be re-run for the final delta without creating duplicates.

### Phase 0: freeze, baseline, tooling (1 week) · tooling done 24 Dec 2026, see the Phase0-3-student-master write-up (removed from the repo 27 Dec 2026; in git history); freeze date still open

1. Agree a **freeze date** for FWUEMIS with the Exam Controller Office. Take a fresh backup of the production FWUEMIS on that date; the LocalDB copy is as of late October 2026.
2. Create schema `legacy` in FUExamsDb with map tables: `legacy.StudentRegistrationMap`, `legacy.StudentAdmissionMap`, `legacy.ExamScheduleMap`, `legacy.ExamRegistrationMap`, `legacy.SubjectDetailMap` (SubjectDetailID → SubjectOfferingId per curriculum version), `legacy.MarksMap`, `legacy.PrintedDocumentMap`. Each row: legacy ID, new ID, matched-by, run ID.
3. Write the **reconciliation report** as a SQL script (counts per table, fill rates per column, orphan checks, sample of 25 students across programs) and run it before and after every phase. Keep the output in `Plan/import-runs/`.
4. Work on a restored copy of production. Nothing in Phases 1 to 6 runs on production until the whole sequence has passed locally twice.

### Phase 1: schema additions (1 to 2 weeks, EF migrations plus `Migrations/Prod_*.sql`) · items 1 to 5 done through P1 to P7 and the student-master migration of 24 Dec 2026; item 6 taken provisionally (second admissions as extra rows)

1. `ExamSubjectResult`: `MarkStatus` (or `IsAbsent`, `IsExpelled`, `IsNotQualified`, `IsWithheld`), `GradePoint`, `InternalGrade`, `InternalMarksConfirm`, `IsElective`, `IsExtraElective`, `LegacyRemark` (INC, `*`, `**`), `Threshold`, `InternalMarksDeviated`, `LedgerRowIndex`.
2. `ExamRegistration`: `ResultStatus`, `IsResultConfirmed`, `ResultConfirmedDate`, `IsBack`, `IsWithheld`, `LegacyYear`, `LegacyPart`. Normalise the symbol number into `SymbolNumber` for every row.
3. `StudentAdmission`: `BatchId`, `ThesisTitle`, `VivaDate`, `VivaSubmissionDate`, `Specialization`, `SpecializationNepali`, `ProgramGroupId`, `EndYear`, `Cgpa`, `HasSubmittedMigration`, `MigrationIssuedDate`.
4. New entities: `ProgramGroup`, `DivisionRule`, `IssuedDocument` and `IssuedDocumentReturn`, `Convocation` and `ConvocationGraduate`, `ExamRollCoding`, `MarksCorrection`.
5. `Program`: `IsSemester`, `MaxExamAttempt`, `MaximumYearsForCompletion`, `HasInternalMarks`, `ProgramNameNepali`, `DegreeNameNepali`. `AcademicYear`: `BsYear`, `IsChanceYear`.
6. Decide and implement the multi-admission model (section 3.4 point 1).

### Phase 2: reference and lookup data (2 days, idempotent)

| Step | Source → target | Key | Rows |
| --- | --- | --- | --- |
| 2.1 | NepaliDate → NepaliDates · **run on the local copy 26 Dec 2026**, `02a_NepaliDates.sql`, all 29,586 days (BS 2000-01-01 to 2080-12-30) | NepDate | 29,586 |
| 2.2 | Division → DivisionRule | all columns | 26 |
| 2.3 | ProgramGroup → ProgramGroup | ProgramGroupId | 85 |
| 2.4 | ProgramYearPart → ProgramSemester display names and total full marks | ProgramID + Year + Part | 15 |
| 2.5 | Program flags, AcademicYear BS years and chance flag, College capacity columns | legacy IDs | 45 / 15 / 53 |
| 2.6 | FeeName, FeeDetail → BillTitles (certificate and convocation fees) | FeeCode | 29 |
| 2.7 | SubjectType: map the 11 legacy types to the 15 new ones; fix the 40 active subject codes with no SubjectCatalog row | SubjectCode | 40 |
| 2.8 | AcademicYear: pick the canonical row per year for tenant 1 and record it in `legacy.AcademicYearMap`; add 2027 | AcademicYearName | 15 |

Check: counts equal, every legacy ID present in the map.

### Phase 3: complete the student master (1 week) · **run on production 24 Dec 2026** (after the local copy), see the Phase0-3-student-master write-up (removed from the repo 27 Dec 2026; in git history)

| Step | Source → target | Key | Rows |
| --- | --- | --- | --- |
| 3.1 | 10 missing StudentRegistration rows, with IDENTITY_INSERT as before | StudentRegistrationID | 10 |
| 3.2 | Build `legacy.StudentAdmissionMap`: legacy admission → new admission via StudentRegistrationID plus ProgramID; insert the 26 missing admissions; resolve the 2,233 admissions with no registration | StudentRegistrationID + ProgramID | 46,887 |
| 3.3 | Father and mother names (English and Nepali) → StudentGuardians | StudentRegistrationID | about 44,500 |
| 3.4 | DistrictID, LocalLevelID, WardNo, FullAddress → Addresses, set PermanentAddressId (district map in `Migrations/LegacyImport/00_CreateLegacyMaps.sql`) | StudentRegistrationID | 39,461 |
| 3.5 | 235 missing StudentQualification rows, then derive rows from the SLC, HSS, Bachelor and Master columns where no row exists for that level; boards matched by name (SLC, NEB, HSEB, and so on) | StudentRegistrationID + PreviousLevel | up to 20,859 students |
| 3.6 | NepaliName (remaining 106), EthnicityId, Nationality, HasSubmittedMigration, MigrationIssuedDate, OldRegId, Remarks | StudentRegistrationID | 44,651 |
| 3.7 | Admission extras: BatchId, thesis, viva, specialization, ProgramGroupId, EndYear, CGPA | via map | 46,887 |

Check: fill rates within 1% of FWUEMIS for every column; every student with a transcript in FWUEMIS has father and mother names.

### Phase 4: exam forms, links and the 3,099 missing forms (1 to 2 weeks) · **run on the local copy and on production 24 Dec 2026**, see the Phase4-exam-forms write-up (removed from the repo 27 Dec 2026; in git history) (the plan below changed: two layers of forms existed here, program is part of the key, and the symbol column's unique index limits step 2)

1. Build `legacy.ExamRegistrationMap`. Match on symbol number (either new column) plus academic year plus year/part (semester) plus exam type plus program. For the 42,396 symbols reused across years this is the only safe key. Report every legacy form with zero or more than one candidate.
2. Normalise: copy `ExamRollNumber` into `SymbolNumber` where `SymbolNumber` is null (248,899 rows); list the 102 forms with neither.
3. Set `StudentRegistrationId` on every mapped form through legacy Admission → Registration (IDs preserved): fixes the 388,015 unlinked forms and makes student dashboards and transcripts work for legacy students. Set `SemesterEnrollmentId` only if the promotion logic needs it; otherwise leave historical forms without an enrollment and make the promotion job skip them.
4. Carry legacy fields onto the form: ResultStatus, IsResultConfirm and date, IsBack, IsWithHeld, SGPA, RegistrationDate, FeeEnclosed, AttendancePercentage, Remarks, LegacyYear and LegacyPart, legacy ExamScheduleID into `legacy.ExamScheduleMap`.
5. Insert the 3,099 missing forms (and their marks in Phase 5) into the existing per-program schedules; create a schedule only where none exists for that program, semester, exam type and year.

Check: 259,524 legacy forms mapped (minus duplicates the office confirms), zero forms without a student link among mapped rows, SGPA present on 190,756 or more forms.

### Phase 5: subject marks, the main import (2 to 3 weeks, run per academic year) · **run on the local copy and on production 24 Dec 2026**, see the Phase5-subject-marks write-up (removed from the repo 27 Dec 2026; in git history)

1. Build `legacy.SubjectDetailMap`: SubjectDetailID → SubjectOfferingId choosing the offering whose curriculum version matches the student's batch; create offerings where none match (expect a few hundred). Report fan-out cases.
2. For each academic year (14 runs of roughly 80,000 rows), set-based insert from `FWUEMIS.dbo.ExamSubjectAndMarksRegistration` into `ExamSubjectResults` through the two maps:
   - numeric marks → float columns; `Abs`, `Exp`, `Av`, blank → `MarkStatus` and null marks;
   - GradeLetter, GradePoint, component grades, confirm columns, IsAbsent, IsNQ, IsElective, IsExtraElective, Rem, Threshold, deviation, ledger index → the new columns from Phase 1;
   - where a row already exists for the same form and subject offering, fill only null columns and write a difference row to a report; never overwrite a value on a confirmed form.
3. Record each run as an `ExamResultImportBatch` ("FWUEMIS database import, academic year N") so the Result Import page shows its provenance; the tables are empty today.
4. Recompute SGPA and result status from the imported rows with the application's own services and compare with the carried legacy values. Publish the difference report; do not change confirmed results. Differences are the cases where the application's rules still diverge (section 3.3).
5. Backfill `ResultRecords` for mapped forms that have none.

Check: subject-row count per form equals FWUEMIS for every mapped form (today 67,135 of 75,913 unambiguous forms have fewer rows); total rows for tenant 1 within 0.1% of 1,136,240 minus confirmed duplicates; no result row without an offering.

### Phase 6: certificates, convocations, coding, corrections (1 week) · steps 6.1 and 6.2 **run on the local copy and on production 26 Dec 2026**, see the Phase6-certificates write-up (removed from the repo 27 Dec 2026; in git history) (24,240 of 24,264 documents; the return is a column set on the document, not a table; the FWUEMIS issue numbers were not unique and 2,882 documents were renumbered) · steps 6.3, 6.4 and 6.5 **run on the local copy 26 Dec 2026**, see the Phase6-convocations-corrections write-up (removed from the repo 27 Dec 2026; in git history) and `Phase6-roll-coding.md`; production pending

| Step | Source → target | Key | Rows |
| --- | --- | --- | --- |
| 6.1 | PrintedDocument → IssuedDocument (needs `legacy.StudentAdmissionMap` and `legacy.ExamRegistrationMap`) | PrintedDocumentID | 24,264 |
| 6.2 | PrintedDocumentReturn → IssuedDocumentReturn | PrintedDocumentID | 257 |
| 6.3 | GraceList, GraceListDetail → Convocation, ConvocationGraduate · **run on the local copy 26 Dec 2026**, `06b_Convocations.sql`, all 9 lists and 7,846 graduates (7,843 linked to their transcript in the register, 402 are the Engineering office's students); the Convocation Lists pages build new lists from the transcripts issued | GraceListId, StudentAdmissionId | 9 / 7,846 |
| 6.4 | ExamRollNoCoding → ExamRollCoding (via SubjectDetailMap and academic year) · **run on the local copy 26 Dec 2026**, `06d_ExamRollCoding.sql`, all 79,590 rows, 79,224 linked to their result row; see the Phase6-roll-coding write-up (removed from the repo 27 Dec 2026; in git history) | ExamRollNoCodingID | 79,590 |
| 6.5 | ExamSubjectAndMarksCorrection → completed RetotalRequests (via MarksMap; no `MarksCorrection` entity, the request is the application's correction record) · **run on the local copy 26 Dec 2026**, `06c_MarksCorrections.sql`, all 248 | ExamSubjectAndMarksRegistrationID | 248 |
| 6.6 | FeePaidDetail → payment history, or skip · **skipped** (decided 26 Dec 2026): 23 cash receipts from 2023 with no counterpart in the payment logs; kept in the `legacy.FeePaidDetail` staging table for reference | FeePaidID | 23 |

Check: issue numbers unique per document type; every convocation graduate has a mapped admission and a transcript.

### Phase 7: rule parity in the application (decided 23 Dec 2026: build this BEFORE Phases 4 to 6, so the import lands on the final schema and rules; 3 to 5 weeks of development)

In priority order, because the office cannot stop issuing documents:

1. Certificate issue register with issue numbers, reprint and return (Transcript, Provisional, Migration, Original), printing in English and Nepali, division from `DivisionRule`. (**done 24 Dec 2026** except the Nepali templates: the P5-certificate-register write-up (removed from the repo 27 Dec 2026; in git history))
2. Mark status tokens in marks entry, grading and publishing (**done 24 Dec 2026**, see the P1-mark-status-tokens write-up (removed from the repo 27 Dec 2026; in git history)); component-wise pass including internal marks (**done 24 Dec 2026**, the P2-component-pass-rule write-up (removed from the repo 27 Dec 2026; in git history)); DNS result (**needs the office's definition first**, see the DNS section of that document); result confirmation lock (**done 24 Dec 2026**, the P3-result-confirmation-lock write-up (removed from the repo 27 Dec 2026; in git history)).
3. Convocation list generation from issued transcripts, with grace numbers.
   (Division bands per grading scheme and the program CGPA on the student marksheet: **done 24 Dec 2026**, the P4-division-rules write-up (removed from the repo 27 Dec 2026; in git history); the OLD/NEW scheme mapping needs the office's confirmation.)
4. Roll coding and decoding workflow, if the office keeps anonymised marking.
5. Reports still missing: 12-subject ledger in the FWUEMIS layout and result summary by college and program (**done 24 Dec 2026**, the P6-ledger-and-result-summary write-up (removed from the repo 27 Dec 2026; in git history)); result for web, UGC data, question packeting, absentee entry.
6. Marginal pass policy, threshold moderation display for old Engineering results, examiner register: only if the office asks.
7. Nepali names on Program, Subject, Level and Division, plus the tenant settings that FWUEMIS keeps in `GlobalSetting`. (**done 24 Dec 2026** for the names and the three switches the app acts on: the P7-nepali-names-and-office-settings write-up (removed from the repo 27 Dec 2026; in git history))

### Phase 8: cut-over (freeze date plus 1 week)

1. Freeze FWUEMIS (read-only login for staff).
2. Take the final backup, restore it beside production, run Phases 2 to 6 once more as a delta (the map tables make every step skip what is already in).
3. Run the reconciliation report; sign-off by the Exam Controller Office on the sample students.
4. Switch certificate issuance and result publishing to the new application. Keep FWUEMIS available read-only for one semester, then archive.

---

## 6. Open decisions for the office and the team

1. Freeze date for FWUEMIS, and who owns data entered there in the meantime.
2. Multiple admissions per student: allow, or latest-only with history.
3. Whether historical forms need semester enrollments.
4. Which academic year rows are canonical for tenant 1.
5. Marginal pass and threshold moderation: keep as history only, or implement.
6. Whether roll coding continues in the new application.
7. Who confirms the SGPA and result-status differences found in Phase 5 step 4 before anything is published.
9. Phase 4: whether the 1,081 active placeholder forms whose symbol differs from the FWUEMIS symbol are retired now that their legacy forms were inserted; whether the 3,697 forms sitting in the other office move; whether `SymbolNumber` stays globally unique (FWUEMIS reused 42,396 symbols across years; the code reads `ExamRollNumber` as the fallback).
10. Phase 5: production carries none of the FWU grading schemes and program assignments that the development seeder built (`Migrations/Prod_SeedGradingSchemes.sql` carries them over; the office confirms before it runs, since it changes how every result is graded there). Then: the grading scheme for the programs and academic years that have no `GradingSchemePrograms` row (B.Ed., BBS, B.A., BBA from 2020 onward, about 40,000 legacy forms): without one the application computes no SGPA for them. The FWUEMIS grade points are on every imported row (`LegacyGradePoint`), so the scale per program and year can be read off the data; see the Phase5-subject-marks write-up (removed from the repo 27 Dec 2026; in git history).
8. What `DNS` means and when the office sets it: 1,249 of the 1,250 DNS forms have graded subjects and 1,017 carry an `INC` subject, so it is not "did not sit" (evidence in the P2-component-pass-rule write-up (removed from the repo 27 Dec 2026; in git history)).

## 7. Verification checklist used after every phase

- Row counts per table versus FWUEMIS, with the expected difference explained.
- Column fill rates versus FWUEMIS for every imported column.
- Orphan check on every foreign key touched.
- 25 sample students (every faculty, one yearly program, one Master, one MPhil, one with two admissions, one with a Migration certificate): registration, admissions, every form, every subject row, SGPA, result, certificates, convocation entry compared side by side.
- Application smoke test: student dashboard, marksheet, result lookup and ledger export for the sample students.

---

## 8. Order of work and impact on production data (added 23 December 2026)

**Decision:** the rule-parity work (Phase 7) is built first, right after the schema additions of Phase 1, and the remaining data import (Phases 3 to 6) runs afterwards. Importing onto the final columns and rules avoids a second pass over a million subject rows.

**How the running production data is affected.** Checked against the code on `develop`:

- Grades and pass/fail are recomputed only on three paths: saving a marks row (theory, practical, internal, college-admin entry), committing a result import, and publishing one exam schedule for one college. Publishing deletes and rewrites `ResultRecords` for that schedule and college only. No background job regrades anything. So changing the grading, token, pass and division rules changes nothing already stored until someone edits or republishes a legacy schedule.
- The 151,100 `ResultRecords` and 669,171 `ExamSubjectResults` imported from workbooks keep their values. They are compared with the recomputed values in Phase 5 step 4, and only confirmed differences are acted on.
- Every schema change in Phase 1 is additive: nullable columns with defaults and new tables. Existing rows get `MarkStatus = Normal`, `IsResultConfirmed = false` and null for the rest. Production applies them as `Migrations/Prod_*.sql` scripts in a quiet window, as with the December scripts.
- Guard rails to build with the rules: (1) a confirmed form (`IsResultConfirmed`) cannot be edited or republished without the `results.unconfirm` permission; (2) the publish page shows the stored and recomputed result side by side and refuses to overwrite a confirmed form; (3) imported legacy rows are flagged so the new validation (for example internal marks required) does not reject them on save.
- Risk to watch: the Education and Management schedules imported from workbooks already have many subject rows with blank theory marks (`ObtainedMarksTheory` null, grade F). Once `MarkStatus` exists these should be reclassified from FWUEMIS (`Abs`, `Exp`) in Phase 5 rather than treated as zero.
