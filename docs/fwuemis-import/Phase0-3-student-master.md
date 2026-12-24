# Import phases 0 and 3 · Tooling, baseline, and the student master

The FWUEMIS import now has its tooling and its first data phase. Phase 0 built the loader that stages the FWUEMIS tables inside the target database, the map tables that make every script re-runnable, and the reconciliation report. Phase 1's student-master schema was added. Phase 3 completed the student master on the local copy of production: the missing registrations and admissions, the second admissions, 44,484 guardian rows, 17,052 addresses, 55,770 qualification rows, and the legacy fields on registrations and admissions. Everything ran twice; the second run changed nothing.

The roadmap is [Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md](../../Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md); the scripts and their README are in [Migrations/LegacyImport](../../Migrations/LegacyImport/README.md). The reconciliation reports name real students, so they are kept out of version control (`Plan/import-runs` ignores them) and stay with the office's records of each run.

## Phase 0: tooling

- **Staging, not cross-database queries.** Production is Azure SQL Database, which cannot query another database. `Load-LegacyStaging.ps1` copies the 50 FWUEMIS source tables into a `legacy` schema inside the target database (drop and recreate with the source column types, bulk copy). On the local copy: 50 tables, 1,613,290 rows, 12 seconds, every count equal to the source. Every import script reads `legacy.*` and the application tables of the same database.
- **Maps.** `00_CreateLegacyMaps.sql` creates `legacy.ImportRun` and sixteen map tables (legacy id, new id, how matched, run), and fills the reference maps: 77 districts, 753 local levels, 8 boards, 4 previous levels, 6 ethnic groups, 3 genders, 28 academic-year rows (one per legacy year and tenant). Only academic year 2027 is unmatched, because the application has no row for it.
- **Reconciliation.** `01_Reconciliation.sql` with `Run-Reconciliation.ps1` writes counts, fill rates, what is not yet carried over, orphans, and a deterministic 25-student sample as Markdown. A baseline was taken before Phase 3 and a second report after it.

Two things the tooling found that the roadmap had wrong or open:

1. Of the seven district renames the roadmap listed, only three are needed (Chitawan, Tanahu, Kapilbastu); Dhanusa, East Rukum, West Rukum and Nawalparasi East match the seeded names exactly. The map matches exact names first and renames only the rest.
2. Every tenant-1 student registration imported earlier points at the tenant-2 academic-year rows (ids 1 to 14); tenant 1's own rows (19 to 28) are unused. The academic-year map records that practice rather than changing it. Decision 4 of the roadmap stays open; when it is taken, one update of the map and of the registrations fixes it.

## Phase 1: the student-master schema

Migration `20261223212602_AddLegacyStudentFieldsAndProgramGroups`: `ProgramGroups` (FWUEMIS subject-combination groups), on registrations `HasSubmittedMigration`, `MigrationIssuedDateBs`, `OldRegistrationNumber`, `Remarks`, and on admissions `BatchId`, `ThesisTitle`, `VivaDateBs`, `VivaSubmissionDateBs`, `Specialization`, `SpecializationNepali`, `ProgramGroupId`, `CompletionYear`, `Cgpa` and `LegacyStudentAdmissionId`. The Details pages of registrations and admissions show the new fields when set; nothing is editable yet, the import fills them. The production script is next to the migration.

## Phase 3: the student master, run on the local copy

| Table | Before | After | What was added |
| --- | --- | --- | --- |
| StudentRegistrations | 44,641 | 44,651 | the 10 registrations FWUEMIS created after the first export, with their ids |
| StudentAdmissions | 46,861 | 49,042 | the 10 new students' admissions and 2,171 second admissions of students who had more than one in FWUEMIS |
| StudentGuardians | 0 | 44,484 | father and mother names |
| Addresses (linked to a student) | 633 | 17,685 | permanent addresses with a mappable local level |
| StudentQualifications | 8,196 | 63,966 | 4 rows by id, 55,766 derived from the SLC, +2, Bachelor and Master columns |

Also written: the registration map (44,651) and the admission map (46,887; 44,706 matched through the registration's admission, 2,181 inserted), `LegacyStudentAdmissionId` on 46,808 admissions, `HasSubmittedMigration` on 43,936 registrations, old registration numbers on 23,162, nationality on 25,082, Nepali names on 80 more, batch on 44,627 admissions, 85 program groups and the group on 16,680 admissions, thesis titles on 104.

**Decisions taken in the scripts, for the office to confirm**

- Second admissions are extra `StudentAdmissions` rows; the registration keeps pointing at the admission it already pointed at. This keeps the application's one-to-one link and loses nothing.
- Board texts: SEE, SLC and their variants map to the SEE board; NEB, HSEB and variants to NEB; TU, KU, PU, NSU and MWU by name; everything else (124 distinct texts, the largest "NEPAL" 2,089 and "CTEVT" 573) maps to the board "Other" with the original text kept as the institute name.
- The FWUEMIS "division" columns of the school qualifications hold GPAs (2.6 and the like) more often than divisions; a numeric value is stored as the percentage field, text goes to remarks.

**Not imported, with the reason**

- 21,780 students have an address text but no local level the map can place (4,748 legacy local-level ids do not exist in the FWUEMIS table itself); an address here needs a local level, so these stay unstored. A nullable local level, or a free-text fallback, is a schema decision for the office.
- 231 of the 235 missing qualification rows belong to no student in FWUEMIS (student id 0).
- 2,233 pre-existing admissions with no name, no user and no registration link cannot be attributed to a student and are left as they are.
- 12 students have no admission in either system.
- One student's parents have Nepali names; the guardian table has no column for them.
- FWUEMIS `EndYear` is blank on 1,115 of the 1,118 thesis students, so completion years came through for 3 only.

**A finding outside this phase.** The sample shows registrations whose FWUEMIS college is the University Central Campus (SCH001) carrying college SCH099 in the application. That comes from the earlier workbook import, not from these scripts; it needs checking before Phase 4 links exam forms to students.

## How it was checked

- Every script ran twice on the local copy; the second run inserted and updated nothing, and each run wrote its `legacy.ImportRun` row.
- The reconciliation after Phase 3: 0 legacy registrations and 0 legacy admissions without a counterpart; father and mother names 44,478 and 44,118 on both sides; qualification rows per level at or above the legacy counts; no guardian, qualification or result row pointing at a missing parent.
- The application builds in Release and the full suite passes (905 tests). The Debug output was locked by a running copy of the application that was not started by this work.

## Run on production, 24 December 2026

Production is the Azure SQL database `FWU.Exams` on `appsoftdb` (Basic tier, 2 GB cap, 580 MB used before the run). Before anything was written, a copy named `FWU.Exams-before-import-20261224` was made on the same server with `az sql db copy`; it stays there as the one-step rollback for this phase. The tenant's Conditional Access policy asks for a multi-factor step on resource writes: `az login` with the `--claims-challenge` value from the refused request's `WWW-Authenticate` header satisfies it.

Then, with an Entra ID access token for the database user (the scripts and the loader take it as `-TargetAccessToken`; the SQL scripts ran batch by batch over the same token):

1. `20261223212602_AddLegacyStudentFieldsAndProgramGroups.sql`: 2.6 seconds, no row changed.
2. `Load-LegacyStaging.ps1` from the LocalDB copy of FWUEMIS: 50 tables, 1.6 million rows, about 50 minutes on the Basic tier (the 1,136,240 subject-marks rows took most of it). Every table's row count equals the local staging.
3. `00_CreateLegacyMaps.sql` and the baseline reconciliation (`Plan/import-runs/2026-12-24-1440-prod-baseline.md`, kept locally): identical to the local baseline for every student-master figure.
4. `03a` to `03g` in order, 26 to 100 seconds each, then the after report (`2026-12-24-1449-prod-after-phase3.md`).

| Table | Before | After | Local run |
| --- | --- | --- | --- |
| StudentRegistrations | 44,641 | 44,651 | 44,651 |
| StudentAdmissions | 46,861 | 49,042 | 49,042 |
| StudentGuardians | 0 | 44,484 | 44,484 |
| Addresses | 661 | 17,713 | 17,713 |
| StudentQualifications | 8,196 | 63,966 | 63,966 |
| ProgramGroups | 0 | 85 | 85 |
| Admissions with thesis, viva, specialization, group, completion year or CGPA | 0 | 17,580 | 17,580 |

Every script's own counts (inserted, linked, mapped, not stored) equal the local run's. `03a` run a second time on production inserted nothing. The only figure that differs between the two runs is the "admissions given extras" count `03g` reports (17,580 on production, 19,106 locally): it counts the rows its update statement touched, and locally `03g` ran before `03d`; the end state is the same on both, as the table above shows.

The staging schema (about 300 MB) stays on production for Phase 4 and the freeze-date delta. Drop it (`legacy.*`) only if the 2 GB cap becomes a concern.

## Left open

Decisions 1 (freeze date), 2 (second admissions, taken provisionally as above), 4 (academic-year rows per tenant), the address fallback, and the SCH001/SCH099 college check. Phase 4 (exam forms and student links) is next.
