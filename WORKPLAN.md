# Workplan: what is left on FWU Exam Management

Date: 26 December 2026, `develop` at `0a1ff43d` (after pull request #365, import Phase 6 certificates). This file is the one place that lists the remaining work across the three tracks the project has been running: the FWUEMIS data import, the rule-parity features, and the pre-launch audit. It says what is left, in what order, and what each item is waiting on. Detail stays where it is:

- `AUDIT-REMAINING-WORK.md`: the audit items (C, H, M, L, R) with their status, checked on 23 December.
- `Plan/FWUEMIS-Gap-Analysis-and-Import-Roadmap.md`: the import roadmap, phases 0 to 8, and the open decisions.
- `docs/fwuemis-import/`, `docs/fwuemis-parity/`, `docs/audit-fixes/`: one document per finished change.
- `docs/UX-UI-AUDIT.md`: the 185 interface findings and their six-phase roadmap.

Sizes: **S** under two hours, **M** up to a day, **L** several days. "Decision" marks work that cannot start until the Exam Controller Office or the team answers a question listed in section 2.

## 1. Where things stand

| Track | Done | Left |
| --- | --- | --- |
| FWUEMIS import (roadmap phases) | 0, 1, 3, 4, 5, 6.1, 6.2 on production (24 and 26 Dec) | 6.3 convocations, 6.4 roll coding (decision), 6.5 marks corrections, 2.1 Nepali date table, freeze-date delta and cut-over (Phase 8) |
| Rule parity (Phase 7) | P1 to P7, G1 to G3 | Nepali certificate templates, convocation list generation, roll coding workflow (decision), DNS result (decision), students seeing their own certificates |
| Audit: Critical | C1 to C11 | the batched "Download All" part of C11 |
| Audit: High | 10 of 24 in full, 4 in part | H2, H10, H12, H16, H18, H20, H21, H23, H24 and the rest of H4, H11, H13, H15, H17 |
| Audit: Medium and Low | M1, M18, M19, M25, most of M2, half of M12, most of L1 | 24 Medium items, L2 to L8 |
| UX audit | about half of Phase 0 | the rest of Phase 0 (quick wins 3, 4, 7 to 40), Phases 1 to 5 |
| Tests | 936 passing at #358, 3 `KnownFailure` | SQL Server test run (M11), HTTP tests (H24) |

## 2. Decisions needed before some work can start

Nothing below can be settled by reading the code. Each blocks the items marked "decision" in sections 3 to 7.

**Exam Controller Office**

1. **Freeze date for FWUEMIS** and who owns data entered there until then (roadmap decision 1). Blocks the Phase 8 delta and cut-over.
2. **DNS**: what "DNS" means on the 1,250 FWUEMIS forms that carry it; 1,249 have graded subjects (roadmap decision 8, `docs/fwuemis-parity/P2-component-pass-rule.md`).
3. **Grading scheme for the programs and years with none** (B.Ed., BBS, B.A., BBA from 2020, about 40,000 forms; roadmap decision 10). Without it the application computes no SGPA for them.
4. **Roll coding**: does anonymised marking continue in the new application (roadmap decision 6)? Decides whether `ExamRollNoCoding` (79,590 rows) is imported and a workflow built, or the rows are archived.
5. **Phase 6 renumbering**: the 126 shared issue numbers and the originals numbered 1 to 2,643 in printing order (`docs/fwuemis-import/Phase6-certificates.md`, decisions 1 to 4).
6. **Phase 4 and 5 leftovers**: the 1,081 active placeholder forms whose symbol differs from FWUEMIS, the 3,697 forms in the other office, the SGPA and result-status differences from the Phase 5 comparison, the OLD/NEW division-rule mapping (P4).
7. **First passwords for students (H2)**: random one-time password by SMS or email, or a set-password link.
8. **Pass rules (R6)**: absent as Fail at 0, theory and practical pass marks on re-exams only, grade denominator without practical-internal marks.
9. **Marginal pass and threshold moderation**: history only, or implement (roadmap decision 5).
10. **Convocation ownership**: the nine FWUEMIS lists include 402 Engineering graduates; this plan treats a convocation as the Exam Controller Office's (tenant 1) and lists graduates of both offices in it. Confirm.

**Team**

11. The three `KnownFailure` tests in `StudentDashboardServiceTests` (H19): the tests or the re-exam rule.
12. Backup and Restore (H5): remove, since it cannot work on Azure SQL.
13. Re-total deletes need `retotaling.reject`; no re-total against an unpublished result (H9).
14. Message provider fixed to `message.gumpnow.com` (H7).
15. Category for a converted entrance applicant; who may set `HasFeeExemption`; QuestPDF licensee (M28).
16. Exam schedule delete: remove inactive forms without marks or payment, or change the message to "deactivate only".
17. Offline exam-fee payment (C3): needed or not.
18. The unmerged branches in section 8: finish, merge or drop each.

## 3. Import track: finish Phase 6, then the delta

In order. Every script is idempotent and follows `Migrations/LegacyImport/README.md`; each run gets a reconciliation report before and after, and a document in `docs/fwuemis-import/`.

| # | Item | Size | Waits on |
| --- | --- | --- | --- |
| A1 | **6.3 Convocations.** Entities `Convocation` and `ConvocationGraduate`, migration and `Prod_*` script, permissions, a Convocations page (list, details, create, build the graduate list from transcripts issued in a date window, export), import script `06b_Convocations.sql` for the 9 lists and 7,846 graduates, reconciliation sections, document. | L | nothing (decision 10 to confirm afterwards) |
| A2 | **6.5 Marks corrections.** `06c_MarksCorrections.sql`: the 248 FWUEMIS corrections as completed `RetotalRequests` through `legacy.MarksMap`, marks untouched (they already carry the corrected values). | S | nothing |
| A3 | **2.1 Nepali date table.** Add `NepaliDate` to the staging loader; `02a_NepaliDates.sql` fills the empty `NepaliDates` table (29,586 rows, BS 2000-01-01 to 2080-12-30). | S | nothing |
| A4 | **Students see their certificates.** A "My documents" list on the student portal from `IssuedDocuments`. | S | nothing |
| A5 | **Nepali certificate templates** (Phase 7 item 7, P5 left open). | M | wording from the office |
| A6 | **6.4 Roll coding**: entity, import of 79,590 rows, and the coding and decoding workflow. | L | decision 4 |
| A7 | **6.6 FeePaidDetail** (23 rows): skip; note in the Phase 6 document. | S | nothing |
| A8 | **Run A1 to A3 on production** after the local copy proves them twice: copy the database, stage the new tables, run, reconcile. | S | A1 to A3 reviewed |
| A9 | **Phase 8 cut-over**: freeze, final FWUEMIS backup, loader, scripts 00 to 06 as a delta, reconciliation, sign-off on the 25 sample students, FWUEMIS read-only. | M | decision 1 |

## 4. Production operations (no code)

| # | Item | Size |
| --- | --- | --- |
| B1 | Run `Migrations/Perf_AddMissingLookupIndexes.sql` in a quiet window after a verified backup (the cheapest speed gain available on the Basic tier). | S |
| B2 | Confirm `Prod_AddPaymentHistoryPermission.sql` and, optionally, `Prod_RevokeBackupRestoreFromFacultyAdmin.sql` are applied. | S |
| B3 | Rotate the SMS and email gateway keys and the SMTP password (readable in the audit log before H6). | S |
| B4 | Clear the payments waiting for verification (31 on 23 December); those students see "Payment under verification" until staff act. | S |
| B5 | Check re-exam forms and admission links created while C10 was live. | M |
| B6 | Make the CI `test` job a required check on `develop` and `master`. | S |

## 5. Audit track: the order to take the remaining items

**5.1 One sitting each, no decision needed** (from Step 2 of `AUDIT-REMAINING-WORK.md`; one branch, one commit per item):

- M6 CSV formula escaping in `EscapeCsv`; M4 size and row limits on the two Excel imports; M2 `AutoValidateAntiforgeryToken` globally and `Archive` as POST; M20 `NormalizedUserName` in bulk user creation; M10 `/healthz/live` and `/healthz/ready`; L1 `UseHttpsRedirection`; M8 neutral account-recovery messages and links from a configured site address; H4 one IP-wide limit on login POSTs; M16 one change-tracker scan per SaveChanges; M7 send 2FA users through `PasswordSignInAsync`; H11 skip the promotion job's start-up run and take an application lock; the C2 loose ends (email must match the account; deleting a registration disables its login).

**5.2 Data integrity** (needs migrations and hand-run scripts until H18): H10 the four unique indexes after removing duplicates; M3 named-field copies on the remaining edit screens; M13 mark range checks; M14 widen `ResultRecords` mark columns; M12 finish `TimeProvider`; H12 `Restrict` on the dangerous foreign keys.

**5.3 Performance**: H13 re-measure per-page queries; M17 cache provinces, districts, local levels and gateway settings; M21 join instead of 5,000-id parameters; H17 stream exports and page the "All" lists; C11 batch "Download All"; H16 job queue for imports and bulk creation; M9 queue notifications.

**5.4 Delivery**: H18 one migrations folder and a reconciling migration, then the script applied in CI; M26 permissions seeded at start-up; H23 structured logs and alerts; H21 private document storage and a shared Data Protection key ring; M10 then H20 staging slot and swap; M11 SQL Server test run; H24 `WebApplicationFactory` tests; L7 `global.json`; M28 drop the CodeGeneration package.

**5.5 Needs a decision first**: H2 (decision 7), H5 (12), R4 and the reopen step for published results, R6 (8), C9 fallback, C10 wider back-fill, exam schedule delete (16).

**5.6 After launch**: M22, M23, M24, M27, M29, M30, M5, M15, L2 to L8.

## 6. UX track

Phase 0 quick wins still open, cheapest first: 7 (`Layout = null` on nine PrintPdf views), 19 (`user-scalable=no`), 3 (`deleteRecord` on two lists), 4 (Active ticked on Create), 11 (Delete hidden on built-in roles), 13 (two "Clear All" links), 17 and 18 (sort glyphs and raw labels), 9 and 10 (confirmations), then 20 to 40. Phase 1 (shared confirmation dialog, message region, submit guard, pager, filter bar, page header, form field, status badge, print layout, tokens, shell accessibility) is the first L item and should start once Phase 0 is closed, because Phase 2 builds on it. `feat/student-forms-redesign` (section 8) overlaps with UX-EXM-01.

## 7. Sequence

1. **Now**: A1, A2, A3, A7 (this branch), then A8 on production. B1 to B6 in parallel, by whoever holds production access.
2. **Next**: 5.1 in one branch; A4; UX quick wins 7, 19, 3, 4, 11, 13.
3. **Then**: 5.2 (H10 first, the duplicates are a cut-over risk), 5.3 (H17 and C11 first, they hit at peak).
4. **Before cut-over**: 5.4 (H18, M26, H23, M10 and H20), A9 once decision 1 is taken.
5. **After launch**: 5.5 as decisions arrive, 5.6, UX Phases 1 to 5.

## 8. Unmerged branches to triage

`tranferStudent` (student transfer, 15 commits), `feat/tenant-admin-setup` (office set-up, T1, T2, U2), `feat/student-forms-redesign` and `feat/edit-subjects-after-admit-card` (same commits), `origin/feat/unlock-students` (locked accounts page), `docs/project-documentation-dec-2026` (local only, not pushed), `feature/marks-ledger` (probably superseded by I4), `feature/exam-schedule-expiry-nepal-time` (superseded by M12). Each needs decision 18.

## 9. This session (26 December 2026)

- [x] This plan.
- [x] A1 convocations: entities, migration `20261226093842_AddConvocations`, permissions, Convocation Lists pages, `06b_Convocations.sql`, reconciliation sections, `docs/fwuemis-import/Phase6-convocations-corrections.md`.
- [x] A2 marks corrections import (`06c_MarksCorrections.sql`, 248 completed re-total requests).
- [x] A3 Nepali date table import (`02a_NepaliDates.sql`, 29,586 rows; `NepaliDate` added to the staging loader).
- [x] A7 step 6.6 skipped and noted in the Phase 6 document.
- [x] All three scripts run twice on the local copy (second pass inserts nothing); after reconciliation; Release build and the full suite green.
- [ ] A8 run on production (needs the database copy and the staging of `NepaliDate` first).
- A6 roll coding was taken by a parallel session the same day (`06d_ExamRollCoding.sql`, `docs/fwuemis-import/Phase6-roll-coding.md`): the history is imported, the workflow still waits on decision 4.
