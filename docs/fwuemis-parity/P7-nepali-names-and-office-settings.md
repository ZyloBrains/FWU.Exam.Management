# P7 · Nepali names and the office settings

FWUEMIS carried a Nepali name beside the English one for the student, the college, the program and degree, the subject, the level, the faculty and the division, and printed them on certificates when the office's `GlobalSetting` switches said so. The same table held the office's working switches: double entry of marks, subject names in the ledger, code lengths and checks. The new application had Nepali names only for students, colleges, academic years and (since P4) divisions, and no office settings at all. Programs, degrees, subjects, levels and faculties now have a Nepali name the office edits on their pages, the FWUEMIS values are seeded, and an Office Settings page holds the switches the application can act on today: Nepali names on certificates, double entry before publishing, and subject names in the ledger.

This is the seventh item of the rule-parity work (Phase 7 of the roadmap). It sits on top of P1 to P6.

## What changed

- **Nepali names.** `Program.ProgramNameNepali` and `DegreeNameNepali`, `SubjectCatalog.SubjectNameNepali`, `Level.LevelNameNepali`, `Faculty.NameNepali`, each an optional text of up to 200 characters. The Create and Edit pages of Programs, Subject Catalogs, Levels and Faculty take them (an input marked `lang="ne"` under the English name), Details and the list pages show them in grey under the English name.
- **Seed.** `Migrations/Prod_SeedNepaliNames.sql` writes the FWUEMIS values where the new column is still empty: 15 program names, 26 degree names, 4 levels, 7 faculties, 7 subjects (59 statements). Programs are matched by code, faculties by office code, levels by name, subjects by code. FWUEMIS had no Nepali name for 2 faculties (Health Sciences, Natural Resource Management) and for all but 7 of the 2,635 subject codes; those stay empty for the office to fill.
- **Office Settings** (System Config › Office Settings, permission `tenantsettings.manage`, SuperAdmin and FacultyAdmin). One row per office (`TenantSetting`); an office without a row has the defaults. A super admin picks the office; a faculty admin edits their own and is refused for another. Three switches:
  - *Print Nepali names on certificates* (FWUEMIS `StudentNameInNepali`, `CollegeNameInNepali`, `ProgramNameInNepali`, `SubjectNameInNepali`, `LevelNameInNepali`, `FacultyNameInNepali`, `DivisionInNepali`; default off). The certificate prints of P5 show the Nepali program, degree, level, faculty, college, subject and division lines under the English ones only when it is on and the value is recorded; the student's Nepali name prints as before.
  - *Require double entry before publishing* (FWUEMIS `IsDoubleEntry`; default off). The publish preview marks every subject whose theory or practical mark has no confirming entry or whose two entries disagree; while any remain, Publish is replaced by "Double entry incomplete (n)" and the service refuses to publish. A mark not entered, or replaced by a status token, needs no confirmation.
  - *Show subject names in the ledger* (FWUEMIS `IsDisplaySubjectNameInLedger`; default on). Stored for the ledger page to read; the P6 ledger already shows names, so this switch becomes active when the office asks to hide them.
- **Database.** Migration `20261223210755_AddNepaliNamesAndTenantSettings`: the five columns and the `TenantSettings` table with its unique office index. No existing row changes; no office row is created.

## Why this way

- **Names on the entities, not a translation table.** FWUEMIS kept one Nepali column beside each English name; the office types them once per program, subject, level and faculty, and every certificate reads them from there.
- **Switches as a row per office.** The two exam offices (the central office and Engineering) may differ; a global flag would force one practice on both.
- **Only switches the application acts on.** FWUEMIS `GlobalSetting` has twenty-odd flags; most describe behaviour of the old screens (code lengths, photo size, billing check). A setting nothing reads would be a false promise, so only the three above exist. More are added when the behaviour they govern is built (for example "previous semester compulsory" with the exam form rules).
- **Double entry at publish, not at save.** Marks are entered over weeks by different people; refusing a save because its confirmation is not typed yet would block work. The check belongs at the moment the result becomes final, which is also where the confirmation lock (P3) sits.

## How it was checked

`TenantSettingsTests`, 7 cases: defaults without a row; save creates then updates the row; a faculty admin is refused for another office and allowed for their own; with double entry required, publishing is refused when the confirming entry is missing and when the two entries disagree, and goes through when both agree; with it off, missing confirmations are ignored.

Every existing publish, certificate, lock, component pass and mark status test was updated for the new constructor dependencies and still passes.

The full suite with the CI filter has 905 tests at this commit, all passing. The solution builds.

The migration and permission scripts were run on a throwaway database twice (five columns, the table and its unique index, one permission, two grants, second run no-op) and on the local copy of production (five columns, no office row, two grants). The seed ran on the local copy twice: 15 program names, 26 degree names, 4 levels, 7 faculties, 7 subjects, second run changed nothing.

The work was done by three parallel workers (pages and seed; settings, certificates and publish rule; menu and scripts) against a contract laid down first. The combined build and suite passed first time.

## Deploying it

Run, in this order, before the new code goes out:

1. `FWU.Exam.Management.Infrastructure/Data/Migrations/20261223210755_AddNepaliNamesAndTenantSettings.sql`
2. `Migrations/Prod_AddTenantSettingsPermission.sql`
3. `Migrations/Prod_SeedNepaliNames.sql`

All three are safe to run twice. Afterwards both switches that change behaviour are off, so nothing changes until the office turns them on; Nepali names print on certificates only after the office switches that on and fills the missing names.

## Left open

- Nepali subject names: FWUEMIS had 7; the office types the rest on the Subject Catalogs page as they are needed.
- The remaining `GlobalSetting` switches (previous semester compulsory, maximum years to complete, full-mark check, registration and subject code lengths) wait for the behaviours they govern.
- Nepali certificate wording and templates beyond the names (P5 left open) still need the office's text.
