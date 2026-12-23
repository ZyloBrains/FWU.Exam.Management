# P5 · The certificate issue register: transcript, provisional, migration and original certificates

FWUEMIS kept a register of every certificate the office issued (`PrintedDocument`, 24,264 rows: 9,199 transcripts, 6,198 migration certificates, 6,106 provisional certificates, 2,756 original certificates, plus 257 returns), each with the office's running issue number for that document type, the serial numbers of the printed forms, what was printed (program, completion year, CGPA, division), who printed it, reprints and returns. The new application had no register and no certificate. It now has one: Exams › Certificate Register lists and searches the issued documents, Issue looks a student up, shows what their published results give, numbers and records the document, and prints it; Details prints again, counts reprints, records returns and cancels. The Phase 6 import maps the FWUEMIS rows onto it.

This is the fifth item of the rule-parity work (Phase 7 of the roadmap). It sits on top of P1 to P4 and uses the CGPA and division of P4.

## What changed

- **Domain.** `IssuedDocumentType` (Transcript, Provisional, Migration, Original) and `IssuedDocument`: the office's issue number per type and tenant (FWUEMIS `IssueNo`), up to three form serial numbers (`DocumentNo`, `DocumentNo2`, `DocumentNo3`), the student and admission, the program, and a snapshot of what was printed: completion year (`EndYear`), CGPA, division in English and Nepali. Then prepared, issued (AD and BS) and printed dates and users, reprint count and last reprint, return date, user and remarks, cancellation date, user and reason, and `LegacyPrintedDocumentId` for the import. A unique index keeps one issue number per type within an office.
- **Rules** (`CertificateRegisterService`). Issue numbers run per office and per document type, counting cancelled documents too, so a number is never reused. A transcript needs at least one published result and, when a counted subject is failed, the clerk must tick "issue anyway" (a transcript of an incomplete program). Provisional and original certificates need a published result and no failed subject. A migration certificate needs no result. Provisional, migration and original: one live document per student and type; the earlier one must be cancelled first. Transcripts are unlimited, as duplicates are routine. The CGPA, division and default completion year come from the published results exactly as the student's marksheet computes them (latest published attempt per subject, failed and token subjects at 0 points, the division from the program scheme's bands). Every issue, first print, reprint, return and cancellation is written to the audit log; cancellation with Warning severity. Students, and therefore their documents, are limited to the signed-in user's colleges and faculty.
- **Pages** (Exams › Certificate Register). Register with search (registration number, name, issue or form number), type, date range and a cancelled toggle. Issue: find the student, see identity, Nepali name, program, college, published exams, credits, CGPA, division and the documents already issued, then the form with the next issue number shown as the type changes. Details with Print, Reprint, Return and Cancel, each gated by its permission and the document's state. Print: an A4 layout per type with the office header and logo, issue number and dates in AD and BS, the student block with Nepali names, the transcript body (one table per published exam with marks, grades and grade points, then SGPA and result, then CGPA and division), the certificate wording for the other three, the Controller of Examinations signature, a REPRINT mark and a CANCELLED stamp where they apply.
- **Permissions** `certificates.view`, `.issue`, `.reprint`, `.return`, `.cancel` (group certificates), granted to SuperAdmin and FacultyAdmin by the development seeders and by the production script; none to CollegeAdmin, as in FWUEMIS, where certificates were the office's "Level 4 Certificate" users' work.
- **Menu.** "Certificate Register" in the Results section.
- **Database.** Migration `20261223202645_AddIssuedDocuments`: the table and its indexes. Nothing else changes.

## Why this way

- **One running number per type.** That is what the office prints on the certificate and what FWUEMIS's `IssueNo` is; counting cancelled rows keeps the register's numbers unique for ever, which a reused number would break.
- **Snapshot what was printed.** A later republish or a corrected mark must not change what an issued certificate says; the register keeps the CGPA and division of the day of issue, and Details shows the current values beside them.
- **Published results only.** A student's unpublished marks are not theirs to see (R1) and not the office's to certify.
- **Status on the row, not a return table.** FWUEMIS had 257 returns in a separate table, each a single event; a return and a cancellation are each at most one event per document, so they live on the document and in the audit log.
- **English pages with Nepali names.** The FWUEMIS certificates carried the student's and college's Nepali names and the Nepali division; those fields exist and are printed. Full Nepali templates wait for the office's wording (roadmap Phase 7 item 7).

## How it was checked

`CertificateRegisterServiceTests`, 17 cases: issue numbers run per document type and skip a cancelled number; per office; a transcript is refused without a published result and needs "issue anyway" with a failed subject; a provisional certificate is refused with a failed subject and allowed when every subject passed; one live original per student until cancelled; a migration certificate needs no result; the snapshot stores CGPA, division, completion year and user; the student summary reports published results and issued documents, with CGPA but no division when the scheme has no bands; reprint counts each reprint and refuses a cancelled document; return records who, when and why, once; cancel needs a reason, deactivates and keeps the row; the first print is recorded and the transcript body built; search filters by registration number, type and cancellation; student lookup by registration number or name; a college admin of another college sees nothing.

The full suite with the CI filter has 890 tests at this commit, all passing. The solution builds.

Both production scripts were run on a throwaway database holding the parent tables and the three roles: the table with six indexes including the unique issue-number index, five permissions, ten grants, one history row; a second run changed nothing. Then on the local copy of production: table created, 0 rows, 10 grants.

The work was done by three parallel workers (service and tests, pages, scripts) against a contract laid down first (entity, DTOs, interface, permissions, migration); one test seeded a document for a second office without that office's tenant row and was corrected.

## Deploying it

Run, before the new code goes out:

1. `FWU.Exam.Management.Infrastructure/Data/Migrations/20261223202645_AddIssuedDocuments.sql`: the table.
2. `Migrations/Prod_AddCertificatePermissions.sql`: the five permissions and their grants.

Both are safe to run twice and change no existing row. The register starts empty; the FWUEMIS register comes in with Phase 6 of the roadmap, which needs the admission map of Phase 3 and sets `LegacyPrintedDocumentId`. Until then the next issue number per type starts at 1; the office may prefer to import the legacy register first so the numbers continue from FWUEMIS (Migration 6082, and so on).

## Left open

- Nepali certificate wording and templates (Phase 7 item 7), and the certificate fees (FWUEMIS `FeeName`: transcript, provisional, migration, duplicate) for the payment flow.
- Convocation (grace) lists are built from issued transcripts in FWUEMIS; this register is their source once Phase 6 has imported the old transcripts.
- Students do not yet see their own issued documents on the dashboard.
