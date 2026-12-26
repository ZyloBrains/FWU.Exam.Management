# Import phase 6 · Certificates: the issue register

> **Status, 26 December 2026.** The application publishes semester examination results only (scope decision, `WORKPLAN.md` section 0). The certificate register pages described below are hidden: no menu entry, no role holds `certificates.*`, and the controller answers 404 unless `Features:CertificatesAndConvocations` is `true`. The `IssuedDocuments` table and the imported register stay as history; the renumbering decisions below are closed.


Phase 6 brings the FWUEMIS certificate register (`PrintedDocument`, 24,264 rows: 9,199 transcripts, 6,198 migration certificates, 6,106 provisional certificates, 2,756 original certificates, 5 rows with no type) and its returns (`PrintedDocumentReturn`, 257 rows) onto the application's register, `IssuedDocuments`, which the P5 parity work built for it ([docs/fwuemis-parity/P5-certificate-register.md](../fwuemis-parity/P5-certificate-register.md)). This is roadmap steps 6.1 and 6.2; convocation (grace) lists, roll coding and marks corrections (6.3 to 6.5) are not part of this run. Run on the local copy of production on 26 December 2026, then on production the same day (see the last section).

The roadmap is [Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md](../../Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md); the scripts and their README are in [Migrations/LegacyImport](../../Migrations/LegacyImport/README.md). Phase 5 is in [Phase5-subject-marks.md](Phase5-subject-marks.md).

## What the analysis found

- **Every document reaches its student through the legacy admission.** The document names a `StudentAdmissionID`; the legacy admission names the `StudentRegistrationID`, whose ids the application preserved. Going through the admission map alone would lose 948 documents, because a student's second admission is an extra row that no registration points at. 19 documents name an admission that does not exist in FWUEMIS itself (17 with the placeholder id 10101010, 2 with 0); they have no student and cannot be imported.
- **FWUEMIS issue numbers are not unique; the application's are.** `IssuedDocuments` keeps one issue number per document type within an office (unique index), because that number is printed on the certificate and the register must never hand it out twice. In FWUEMIS every one of the 2,756 original certificates carries issue number 0, two transcripts carry 0 (the two with admission 0, not imported) and one transcript number is shared by two documents of the same student, and 122 migration numbers are shared by two or three documents, printed on the same day for different students: 3,013 rows in all.
- **The office's remark column held three things.** A BS date as a date string (`Oct  8 2075 12:00AM`, `6/19/2080`) on 2,269 rows: the issue date in the Nepali calendar; a division name (First, Second, Distinction) on 930 rows; a grade letter (B+, B, A-) on about 2,040 rows; blank on the rest.
- **The CGPA column holds percentages for 927 transcripts** (up to 80.60) from the percentage-system programs.
- **5,304 documents were printed by user id 1**, which the FWUEMIS user table has no row for; the other four users are named.
- **Returns.** 257 return rows, one per document; 141 of those documents were also flagged returned, 116 were not. No document is flagged returned without a return row.
- **The program printed differs from the admission's on 306 documents** (a transcript of the student's other program).

## What changed

**No schema change.** `IssuedDocuments` and its indexes came with P5 (`20261223202645_AddIssuedDocuments`) and were already on production.

**One script**, idempotent (the second pass on the local copy inserted nothing):

| Script | What it did on the local copy |
| --- | --- |
| `06a_IssuedDocuments.sql` | 24,240 `IssuedDocuments` rows inserted, one per legacy document that has a student and a type, with `LegacyPrintedDocumentId` set and a `legacy.PrintedDocumentMap` row each. 21,358 keep their FWUEMIS issue number (`issue no`); 2,882 were renumbered (`renumbered`): the 2,756 originals, which FWUEMIS never numbered, and 126 documents whose number another document of the same office and type already carried (the lowest `PrintedDocumentID` keeps the number). 257 documents marked returned with the return's date, user and remark; 7,227 with a reprint; 2,269 given their BS issue date and 930 their division from the remark; 927 percentages kept as printed. 24 legacy documents not imported: 19 without a student, 5 without a type. |

How a row is resolved:

| Application column | From |
| --- | --- |
| `TenantId` | the student's office |
| `DocumentType` | `DocumentTypeName` (Transcript 1, Provisional 2, Migration 3, Original 4) |
| `IssueNumber` | `IssueNo` where above 0, unique within the office and type, and free in the application; else the next number after the highest the office and type hold, in printed-date order, with the FWUEMIS number kept in `Remarks` |
| `DocumentNumber`, `2`, `3` | `DocumentNo`, `DocumentNo2`, `DocumentNo3` |
| `StudentRegistrationId` | legacy admission → `StudentRegistrationID` → `legacy.StudentRegistrationMap` |
| `StudentAdmissionId` | `legacy.StudentAdmissionMap` |
| `ProgramId` | the document's `ProgramCode` where it names a program (what was printed), else the admission's program |
| `CompletionYear`, `Cgpa` | `EndYear`, `CGPA` (text to decimal; percentages kept) |
| `Division` | the remark where it is a division name |
| `IssuedDate`, `PreparedDate` | `PrintedDate` (never null), `PrepareDate` |
| `IssuedDateBs` | the remark where it is a date, as `yyyy-MM-dd` |
| `IssuedByUsername` | `PrintedBy` → `User.UserName`; `FWUEMIS user 1` where FWUEMIS has no user row |
| `IsPrinted`, `PrintedDate` | `IsPrinted`; the printed date only when printed |
| `ReprintCount`, `LastReprintedDate` | 1 and the date where `ReprintedDate` (text, M/d/yyyy) is set; FWUEMIS kept only the last reprint, so 1 is the floor |
| `IsReturned`, `ReturnedDate`, `ReturnedByUsername`, `ReturnRemarks` | the `PrintedDocumentReturn` row, or the `IsReturned` flag |
| `IsActive` | true for every row (FWUEMIS has no inactive document) |
| `Remarks` | the remark where it is neither a date nor a division (grade letters), and the renumbering note |
| `LegacyPrintedDocumentId` | `PrintedDocumentID` |

After the script the local copy's register continues FWUEMIS's numbering: the next migration certificate of the main office is 6207 (FWUEMIS reached 6082; the 124 renumbered migration certificates took 6083 to 6206), the next transcript 9200, the next provisional 9042, the next original 2644. The Engineering office's documents (1,195) start their own sequences from the FWUEMIS numbers they carried.

## Why this way

- **Through the registration, not the admission map.** The admission map is right, but the registration row of a student with two admissions points at one of them; the document's student is the same either way, and the registration id is what the certificate pages look up.
- **Keep the printed number wherever it can be kept.** 21,358 documents keep the number the office wrote on the certificate. Renumbering is confined to the rows where the FWUEMIS number cannot be a key: unnumbered originals and shared numbers. The FWUEMIS number stays on the row in `Remarks` and the map says which rows these are, so the office can look at the 126 shared cases. The alternative, dropping the unique index, would let the application hand out a number twice from now on.
- **Originals numbered in printing order from 1.** FWUEMIS never gave them a number; the register needs one and the next original the office issues continues the sequence.
- **Parse the remark.** The office used the column for the BS date and the division because FWUEMIS had no field for either; the application has both, and the certificate pages print the BS date. Grade letters stay as remarks, since the register has no grade column and the subject grades live on the result rows.
- **Percentages as printed.** The register is a record of what the certificate said; converting a percentage to a 4-point value would invent a figure. The Details page shows the stored value beside the current computed one.
- **One reprint where a date exists.** The count is a floor; the office may have reprinted more often, but FWUEMIS kept only the last date.
- **The 24 unimportable rows are left out, not placed on a dummy student.** `StudentRegistrationId` is required and the FK is real; a document without a student is not a register entry.

## Decisions taken, for the office to confirm

1. The 126 shared issue numbers: the document with the lower FWUEMIS id keeps the number, the others are renumbered after 6082 (migration) and 9199 (transcript). The office may prefer a different rule; the map (`MatchedBy = 'renumbered'`) and the remark on each row make the set easy to find.
2. Original certificates are numbered 1 to 2,643 (main office) and 1 to 113 (Engineering) in printing order.
3. `Av`-style oddities do not arise here; the 5 documents without a type (printed in May and June 2024, user 2, completion years 2021 to 2023) are left out until the office says what they were.
4. The percentage CGPAs stay as printed.

## How it was checked

- The script ran twice on the local copy; the second pass inserted and mapped nothing (`legacy.ImportRun` rows 70 and 71).
- The reconciliation gained three Phase 6 sections (documents by type, map by match, checks); the local after report is `Plan/import-runs/2026-12-26-1328-local-after-phase6.md` (kept locally, the folder is gitignored). Every check is clean: 0 documents without a student, admission, program or with an office other than the student's; 257 returned; 24 unmapped, all explained. The 25 sample students' document counts now match FWUEMIS on both sides (`L_Documents` = `N_Documents`).
- Spot checks: the three migration certificates that shared number 473 (same day, three students) are 473, 6114 and 6115 with the note; the two transcripts of one student that shared 2974 are 2974 and 8554; a student with four FWUEMIS documents (transcript, provisional, migration, original) has four register rows with the same dates and CGPA; the remark `Jan  6 2074 12:00AM` became `2074-01-06`; `First` became the division; no remark text was lost.

## Run on production, 26 December 2026

Production was at Standard S3. A copy `FWU.Exams-before-phase6-20261226` was made first (S0; a Standard source cannot be copied to Basic). The morning's read-only reconciliation (`Plan/import-runs/2026-12-26-1239-prod-check.md`) had already shown production identical to the state of 24 December, with the `legacy.*` staging equal to the local FWUEMIS copy table for table, and `IssuedDocuments` empty with its unique index and the five certificate permissions in place. Then, over the same token sign-in as the earlier phases, `06a_IssuedDocuments.sql` ran in one transaction: 12.6 seconds, `legacy.ImportRun` row 36. Every count equalled the local run:

| | Production |
| --- | --- |
| Documents inserted | 24,240 |
| FWUEMIS issue number kept | 21,358 |
| Renumbered (unnumbered originals / shared numbers) | 2,882 (2,756 / 126) |
| Returned | 257 |
| With a reprint | 7,227 |
| BS issue date and division from the remark | 2,269 and 930 |
| Not imported (no student / no type) | 19 / 5 |

The after reconciliation (`Plan/import-runs/2026-12-26-1333-prod-after-phase6.md`, kept locally) matches the local one line for line in every Phase 6 section and in the sample students' document counts; the only differences between the two reports are the ones that predate the import (the local copy holds one more form, seven more result rows and one more schedule than production). The second pass was not run on production; the local copy proved it. The register on production now continues FWUEMIS's numbering: next migration certificate 6207, transcript 9200, provisional 9042, original 2644 for the main office.

## Left open

Decisions 1 to 4 above; the 24 documents left out; convocation lists (6.3, built from these transcripts in FWUEMIS), roll coding (6.4) and marks corrections (6.5); the Nepali certificate templates (Phase 7 item 7). Students do not yet see their issued documents on the dashboard.
