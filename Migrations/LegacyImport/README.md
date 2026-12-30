# FWUEMIS legacy import

The scripts in this folder move the remaining FWUEMIS data into the application database by the phases of [Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md](../../Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md). Everything runs inside the target database: production is Azure SQL Database, which cannot query another database, so the FWUEMIS tables are first copied into the target as `legacy.<Table>` staging tables, and every script reads only `legacy.*` and the application tables.

## How it works

1. **Stage.** `Load-LegacyStaging.ps1` copies the FWUEMIS tables into `legacy.*` in the target database (drop and recreate, same columns, bulk copy). Run it from any machine that can reach both the FWUEMIS server and the target.
2. **Bookkeeping.** `00_CreateLegacyMaps.sql` creates `legacy.ImportRun` and the id map tables, and fills the reference maps that need no decision (districts, local levels, boards, previous levels, ethnic groups, genders, academic years per tenant).
3. **Baseline.** `Run-Reconciliation.ps1` runs `01_Reconciliation.sql` and writes the report to `Plan/import-runs/`. Run it before and after every phase. The report names real students (the sample), so the folder ignores the reports in git; keep them with the office records of the run.
4. **Import, in order.** The numbered scripts of each phase, each in one transaction, each idempotent: a script writes the legacy id and the new id of every row it creates or matches into its map table, and skips rows already mapped. Running a script twice changes nothing the second time.
5. **Delta on the freeze date.** Restore the final FWUEMIS backup, run the loader again (fresh `legacy.*` copy), then run `00_` and every import script again: only rows that are new in FWUEMIS are added. Run the reconciliation and compare with the previous report.

## Running against production (Azure SQL)

- Restore the FWUEMIS backup on any SQL Server the operator's machine can reach (LocalDB is enough).
- Run `Load-LegacyStaging.ps1` with `-SourceConnectionString` pointing at that server and `-TargetConnectionString` pointing at the Azure database. With Active Directory sign-in pass the access token as `-TargetAccessToken` (for example `az account get-access-token --resource https://database.windows.net/ --query accessToken -o tsv`); the account needs `db_ddladmin` and `db_datawriter`. About 1.6 million rows in 50 tables: on the Basic tier the 24 December 2026 run took about 50 minutes, most of it the subject-marks table.
- Run the scripts in the order below, each in full. `sqlcmd -S <server> -d <database> -G -i <script> -I` works for an interactive sign-in; with a token, any client that splits on `GO` and runs the batches over one connection does (`Run-Reconciliation.ps1` takes the same `-TargetAccessToken`). Every script prints its counts at the end and writes a `legacy.ImportRun` row.
- Take a database backup (or a copy) before the first import script of a phase. The scripts never delete or overwrite an application row, but a backup makes any phase reversible in one step.

## Scripts

| Script | Phase | What it does |
| --- | --- | --- |
| `Load-LegacyStaging.ps1` | 0 | Copies the 51 FWUEMIS source tables into `legacy.*` (drop and recreate, bulk copy). `NepaliDate` joined the list on 26 December 2026; a target staged before then needs one run with `-Tables NepaliDate`. |
| `00_CreateLegacyMaps.sql` | 0 | Creates `legacy.ImportRun`, the map tables and `legacy.vImportStatus`; fills the district, local level, board, previous level, ethnic group, gender and academic year maps; lists what did not match. |
| `01_Reconciliation.sql` | 0 | Read-only comparison of `legacy.*` with the application tables: counts, fill rates, what is not yet carried over, orphans, a 25-student sample. |
| `Run-Reconciliation.ps1` | 0 | Runs the reconciliation and writes it as Markdown to `Plan/import-runs/`. |
| `02a_NepaliDates.sql` | 2 | Fills the application's `NepaliDates` calendar table (29,586 days, BS 2000-01-01 to 2080-12-30) from `legacy.NepaliDate`; keyed by the BS date string, no map table. |
| `03*_*.sql` | 3 | The student master: missing registrations and admissions, guardians, addresses, qualifications, remaining student and admission fields. |
| `04a_ExamRegistrationMap.sql` | 4 | The exam form map and the key view `legacy.vExamRegistrationKey`: a legacy form to its workbook form by symbol, program, academic year, exam type and semester (`twin`), else to the placeholder form with its own id (`id`). |
| `04b_DeactivateDuplicatePlaceholderForms.sql` | 4 | Deactivates the placeholder forms made redundant by a twin, when they carry no marks, hall ticket or retotal request; lists the rest (`legacy.ExamRegistrationDuplicate`). |
| `04e_PlaceFormsInProgramSchedules.sql` | 4 | Moves the placeholder-only forms into the per-program, per-college schedule, creating semester instances and schedules only where none exists (`legacy.ExamRegistrationMove`). |
| `04f_InsertMissingForms.sql` | 4 | Inserts the legacy forms that have no application form at all (`inserted`). |
| `04c_FormSymbols.sql` | 4 | Fills `SymbolNumber` from `ExamRollNumber` where the unique index allows it. |
| `04d_FormStudentLinksAndLegacyFields.sql` | 4 | Links every mapped form to its student and carries the FWUEMIS fields onto it (legacy ids, year and part, result status, back paper, SGPA, attendance, remarks). |

| `05a_SubjectDetailMap.sql` | 5 | The subject map (legacy subject to the subject offering results already use for that program, semester and code; creates the 83 offerings and 40 catalog subjects that had none) and the parsed-marks view `legacy.vLegacyMarks`. |
| `05b_MarksOnTwinForms.sql` | 5 | On the forms mapped to a workbook form: maps each legacy marks row to the existing result row of the same subject code, fills empty columns, records every differing value in `legacy.MarksDifference`, inserts the rows the workbook lacked. |
| `05c_MarksOnPlaceholderAndInsertedForms.sql` | 5 | On the placeholder and inserted forms: inserts the subject result rows from the legacy marks, one transaction per academic year, resumable. |
| `05d_ImportBatches.sql` | 5 | One result-import batch row per office and academic year for provenance (`FWUEMIS-DB-<year>-T<tenant>`); `legacy.MarksMap` is the row-level trail. |
| `05e_LegacyFormStatusAndTokenStatuses.sql` | 5 | Sets the placeholder forms to Registered so publishing sees them, and gives token-graded rows (Abs, Exp, NQ, WH) left as Normal by the P1 migration their status. |
| `05f_StampGradingSchemes.sql` | 5 | Gives the imported result rows the grading scheme assigned to their program and year, where `GradingSchemePrograms` has one (production received the schemes after the import; see `Migrations/Prod_SeedGradingSchemes.sql`). |
| `06a_IssuedDocuments.sql` | 6 | The certificate issue register: one `IssuedDocuments` row per FWUEMIS `PrintedDocument` with a student and a type, its return from `PrintedDocumentReturn` folded in; the FWUEMIS issue number kept where it is unique within the office and type, the rest renumbered after the highest (`legacy.PrintedDocumentMap`: `issue no`, `renumbered`). |
| `06b_Convocations.sql` | 6 | The convocation (grace) lists: one `Convocations` row per FWUEMIS `GraceList` (all to the Controller Office, `legacy.ConvocationMap`) and one `ConvocationGraduates` row per `GraceListDetail` with its grace number, student, admission, program and the transcript from the register (`legacy.GraceListDetailMap`). Needs the tables of migration `20261226092510_AddConvocations` and the `IssuedDocuments` rows of 06a; the BS convocation date comes from `NepaliDates` (02a). **Optional since 26 Dec 2026**: the feature is hidden (`WORKPLAN.md` section 0); run only to keep the history queryable. |
| `06c_MarksCorrections.sql` | 6 | The FWUEMIS marks correction log: one completed `RetotalRequests` row per `ExamSubjectAndMarksCorrection` through `legacy.MarksMap`, with the before and after values in the request and its remarks (`legacy.MarksCorrectionMap`). Changes no mark: the Phase 5 rows already hold the corrected values. |
| `06d_ExamRollCoding.sql` | 6 | The anonymised-marking register: one `ExamRollCodings` row per FWUEMIS `ExamRollNoCoding` row (code number, mark entered against it, decoded symbol), linked to the form and the result row the decoded symbol resolves to, matched the way FWUEMIS does it: same academic year, year, part and program, without the exam type (`legacy.ExamRollNoCodingMap`: `form, same exam type`, `form, other exam type`, `no form`). Needs the `ExamRollCodings` table of migration `20261226091926_AddExamRollCodings`. **Optional since 26 Dec 2026**: the feature is hidden (`WORKPLAN.md` section 0); run only to keep the history queryable. |

Phase 4 runs in the order 04a, 04b, 04e, 04f, 04c, 04d; Phase 5 in the order 05a to 05f (05f after `Migrations/Prod_SeedGradingSchemes.sql` and `Prod_SeedDivisionRules.sql`), then the comparison and backfill tool (`dotnet run --project FWU.Exam.Management.Web -c Release -- --legacy-result-compare [--publish-missing]`, see the Phase5-subject-marks write-up (removed from the repo 27 Dec 2026; in git history)). Phase 6 runs in the order 06a (certificates, the Phase6-certificates write-up (removed from the repo 27 Dec 2026; in git history); needs the Phase 3 student maps and the `IssuedDocuments` table of migration `20261223202645_AddIssuedDocuments`), 02a (the Nepali date table, which 06b reads for the BS convocation date), 06b (convocations; needs migration `20261226092510_AddConvocations`), 06c (marks corrections; needs the Phase 5 marks map) and 06d (roll coding; needs migration `20261226091926_AddExamRollCodings`). 06b and 06c are described in the Phase6-convocations-corrections write-up (removed from the repo 27 Dec 2026; in git history), 06d in the Phase6-roll-coding write-up (removed from the repo 27 Dec 2026; in git history).

## Conventions

- **Map tables** (`legacy.<Entity>Map`): `LegacyId` (the FWUEMIS primary key), `NewId` (the application id), `MatchedBy` (how the row was matched: `id`, `name`, `inserted`, and so on), `RunId`, `CreatedAt`. A script matches first, inserts only what has no match, and records both. `legacy.AcademicYearMap` is keyed by legacy id and tenant, because the application keeps academic years per office.
- **Import runs** (`legacy.ImportRun`): one row per script execution with phase, script, start and finish, rows affected and notes. A script that finds nothing to do still writes a run.
- **No deletes, no overwrites.** Scripts add rows and fill empty columns. A value already in the application is never replaced; differences are reported, not resolved, by the scripts.
- **Ids.** Where the application already preserved FWUEMIS ids (student registrations, qualifications), new rows of the same entity are inserted with `IDENTITY_INSERT` and the same id. Elsewhere ids are generated and recorded in the map.
- **Tenants.** A row goes to the office that owns it: the Engineering faculty's students, forms and marks to tenant 2, everything else to tenant 1, the same rule the existing data follows.
- **Scope of a run.** Scripts carry no college or faculty filter; they import the whole staging. To import one faculty at a time, filter the staging copy when loading (`-Tables` plus a view) rather than editing the scripts.
