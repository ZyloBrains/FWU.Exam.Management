# Production readiness report: FWU Exam Management

| | |
| --- | --- |
| Date | 1 January 2027 |
| Code audited | branch `develop` at commit `c7f74c0d`; `master`, which deploys, has the same files (merge `5f35cac4`) |
| Fixes | branch `chore/production-readiness-audit`, **not committed, not deployed** |
| Goal assessed | a secure, maintainable system that reliably serves 50,000+ students |

How to read the evidence column used throughout:

- **Measured**: a number produced by a test or query run for this report.
- **Confirmed**: read in the code and checked by running it, or checked against the production database (read-only).
- **Reviewed**: found by reading the code; not exercised at runtime. Treat as a finding to verify when it is fixed.

Section 17 lists everything that could not be verified.

---

## 1. Executive summary

**Verdict: NOT READY FOR PRODUCTION** for the goal of serving 50,000+ students.

The system is live today at a far smaller scale: 1,207 accounts (1,197 of them students) and an average of 136 requests per hour over the last 30 days. Nothing in this audit says it must be taken offline. It says the present system, on its present hosting, has not been shown to carry the target load, and that several defects would become serious at that load.

The five reasons, in order of weight:

1. **The production database is already at its limit.** It is an Azure SQL Standard S0 (10 DTU, the second-smallest size sold). Over the last 30 days it reached 100% of its capacity in at least 5% of all hours, at today's load of 136 requests per hour.
2. **Capacity is shown only on a test rig, and only to about 1,000 concurrent users.** With 60,000 synthetic students, the application on 2 logical CPUs and a local database with no throughput cap served 1,000 concurrent active users (244 requests per second) with a p95 of 96 ms and no failures, provided they arrived gradually. At 1,500 the median passed half a second. When everyone arrived within 90 seconds, 1,000 users already missed the target, and at 5,000 only 4% of sign-ins succeeded. None of this could be tested against the production database tier, and no test supports a claim of 50,000 concurrent users.
3. **The database does not enforce the core academic rules.** Production has none of the unique rules the code relies on. It holds 21 pairs of accounts with the same login name and 59 exam forms with two active admit cards, and a copy of its data holds 1,549 groups of duplicate active exam forms. In a concurrency test, ten simultaneous identical requests enrolled every student ten times.
4. **Security.** One high-severity authorization bypass was found, fixed and verified (any signed-in user could open another exam office's pages). It is fixed only on the branch. Still open: a student's first password is their date of birth, uploaded documents can be fetched without signing in by anyone who has the link, and no account uses two-factor sign-in.
5. **Operations.** Every push to `master` goes straight to production with no staging step. Database changes are applied by hand. Backups are kept 7 days with no long-term retention and no tested restore. There is no alerting.

What this work changed (all on the branch, all covered by tests, 1,043 tests passing):

| Measure (same test rig, before and after) | Before | After |
| --- | --- | --- |
| 100 concurrent users, p95 response time | 100 ms | 29 ms |
| 500 concurrent users, p95 response time | 702 ms | 94 ms |
| 500 concurrent users, p99 response time | 7,069 ms | 377 ms |
| Application CPU per request | 9.6 ms | 6.7 ms |
| Database CPU per request | 16.8 ms | 8.8 ms |
| Database pages read by the sign-in lookup | 2,779 | 7 |
| Cross-office page request by a college admin | page returned | redirected to own office |
| Ten simultaneous identical enrollments of 25 students (with the unique rule applied) | nine requests fail with an error page | all accepted, 25 rows, no duplicates |

The medians, the CPU figures and the pages read are the dependable comparisons. The p95 and p99 values from the test machine moved a great deal between identical runs, for a reason found and explained in section 5.3.

What is needed next is in section 12 (remaining risks), section 13 (deployment checklist) and section 18 (decisions that need approval).

---

## 2. Existing architecture

Everything in this section was read from the repository or from the hosting account (read-only). Nothing is assumed.

### 2.1 Application

| Item | What is there |
| --- | --- |
| Runtime | .NET 10 (`net10.0`) |
| Web | ASP.NET Core MVC with Areas, plus Razor Pages for the Identity screens. Server-rendered views; no single-page front end. |
| Data access | Entity Framework Core 10 on SQL Server. 93 tables in the model. |
| Projects | `Web`, `Infrastructure` (EF Core, services), `Application` (DTOs, interfaces), `Domain` (entities), `Api` (in the solution; not published by the deployment workflow), and one test project |
| Front end | Tailwind CSS 4 (built and committed), Alpine.js, jQuery, select2 |
| Documents | ClosedXML and NPOI for Excel, QuestPDF for PDF |
| Logging | Serilog to the console and to a daily file `logs/log-.txt` on the app server's disk |
| Tests | xUnit on SQLite in memory: 1,006 tests before this work, 1,043 after |

### 2.2 How a request is handled

In the order the code runs them:

1. Security headers are added.
2. The exam office ("tenant") is read from the URL prefix `/tenant/{code}/`. There are two offices in production: the central office (OCE) and one standard office.
3. Static files are served, then routing and rate limiting run.
4. Authentication: ASP.NET Core Identity cookie. Everything requires sign-in unless marked otherwise.
5. A middleware checks that the signed-in user may use the office named in the URL.
6. Authorization: four roles (SuperAdmin, FacultyAdmin, CollegeAdmin, Student) and about 200 named permissions checked by `[RequirePermission]`.
7. A middleware loads the user's roles, college and faculty into a per-request object, cached in memory for 2 minutes.
8. Data access goes through global query filters that limit every query to the current office. Limiting to a college inside an office is done by each service.

### 2.3 Shared state, caches and background work

| Item | Where it lives |
| --- | --- |
| Caches (office, user scope, permissions, dashboard counts, page header) | Process memory, 2 to 10 minutes. Per user or per office; none is shared or public. |
| Session and TempData | Process memory and cookies |
| Rate limits (sign-in, password reset, entrance verification) | Process memory |
| Semester promotion job | In-process background service; runs at every start |
| Payment reconciliation job | In-process background service; switched off by configuration |
| Bulk account creation | A fire-and-forget task inside the web process |
| Uploaded files (photos, signatures, documents) | The web root folder on the app server's disk |

All of this assumes exactly one running instance.

### 2.4 Hosting (read from Azure on 1 January 2027)

| Item | Value |
| --- | --- |
| Web app | Azure App Service `examsv2`, Linux |
| Plan | Basic B2: 2 vCPU, 3.5 GB memory, 1 instance, **shared by 4 apps** |
| Plan settings | Always On: on. HTTPS only: on. Health check path: none. Deployment slots: none (the Basic tier does not offer them). Auto-heal: off. |
| Database | Azure SQL Database, Standard **S0 (10 DTU)**, maximum size 5 GB, about 1.9 GB used |
| Database settings | Read-committed snapshot: on. Query Store: on. Automatic index creation: off. |
| Backups | Point-in-time restore, 7 days. No long-term retention policy. |
| Deployment | GitHub Actions on push to `master`: build, run tests, publish, deploy to the production slot |

### 2.5 Size and usage (production, 1 January 2027)

| Table | Rows |
| --- | --- |
| Subject results | 1,275,618 |
| Exam forms | 399,348 |
| Published result records | 151,100 |
| Audit log | 66,089 |
| Student qualifications | 63,966 |
| Student admissions | 49,042 |
| Student registrations | 44,651 |
| Student guardians | 44,484 |
| User accounts | 1,207 |
| Admit cards | 950 |
| Colleges | 53 |

Only 1,197 of the 44,651 registered students have an account. Most of the data was imported from the earlier system; most students have never signed in. Onboarding them all multiplies the number of accounts by about 40.

Usage over the last 30 days: 97,619 requests (136 per hour on average). App Service plan CPU averaged 8.7% with a peak of 97%. Plan memory averaged 70% with a peak of 99%. The database reached 100% DTU in at least 5% of hours.

---

## 3. Identified vulnerabilities: the risk register

The most important problems across all areas, ranked. Details are in sections 4 to 8.

### Critical

| ID | Problem | Evidence | Status |
| --- | --- | --- | --- |
| CAP-1 | Production database tier (S0, 10 DTU) is saturated at today's load | Measured (Azure metrics) | Open: needs approval to change the tier |
| DATA-1 | No database rule stops duplicate exam forms, subject results, admit cards or enrollments; duplicates exist and can be created by concurrent requests | Measured | Open: migration exists, needs clean-up and approval |
| PERF-1 | Opening "create" or "edit" for a subject result loads every exam form in scope (399,348 in production) to fill a dropdown | Measured: one request took 7.9 s and 628 MB on the synthetic data | Open |
| PERF-2 | "Download all" admit cards builds every PDF and the ZIP file in memory inside one request | Reviewed | Open |
| PERF-3 | Excel exports load whole tables with no limit | Measured: one exam-form export took 18.7 s and 938 MB | Open |
| OPS-1 | A push to `master` deploys to production with no staging, no schema step and no rollback path | Confirmed | Open |

### High

| ID | Problem | Evidence | Status |
| --- | --- | --- | --- |
| SEC-1 | Any signed-in user could open another exam office's pages by ending the URL in `.js`, `.css` or `.png` | Confirmed at runtime | **Fixed on branch** |
| SEC-2 | A student's first password is their date of birth; the forced password change can be skipped | Confirmed | Open: needs a decision |
| SEC-4 | Deleting a user needed only the "view users" permission | Confirmed | **Fixed on branch** |
| DATA-2 | Publishing results deletes and re-inserts without a lock; published records have no key | Reviewed; 712 duplicate groups measured | Open |
| DATA-3 | Marks, confirmation and re-totalling are last-writer-wins; no version check | Reviewed | Open |
| DATA-4 | Deletes cascade through payment and academic history | Confirmed (22 cascading foreign keys in production) | Open: needs a decision |
| DATA-5 | Roll numbers are generated as "count plus one" with no unique rule | Reviewed; 17,171 duplicate groups measured | Open: needs a decision |
| DATA-6 | A payment already recorded as paid can be overwritten as failed by a stale write | Confirmed in code | Open |
| DATA-7 | 21 login names are each held by two active student accounts | Measured (production) | Open: needs clean-up |
| CAP-2 | Sign-in is limited by CPU: about 16 sign-ins per second on 2 logical CPUs, with requests queuing for seconds | Measured | Open: sizing |
| CAP-3 | The application can run on one instance only | Confirmed | Open |
| PERF-4 | Every text search scans whole tables (`LIKE '%text%'` over 3 to 7 columns) | Measured | Open: needs a decision |
| OPS-2 | Backups: 7 days, no long-term retention, restore never tested; uploaded files not backed up | Confirmed | Open: needs approval |
| OPS-3 | No monitoring or alerting; errors under overload are not visible as HTTP errors | Measured | Partly addressed (health endpoints) |
| OPS-4 | Schema changes are applied by hand; production has 61 migrations recorded, the repository has 73 | Confirmed | Open |

Medium and low findings are listed in sections 7 and 8.

---

## 4. Database performance analysis

### 4.1 What production has, compared with the model

| Item | EF model | Production |
| --- | --- | --- |
| Non-clustered indexes | 256 | 80 |
| Unique indexes defined in the model | all | 23 missing |
| The four "new rows only" unique indexes (`UX_*`) from migration `20261223134940` | created by the migration | none exist |
| CHECK constraints | 0 | 0 |
| Foreign keys | 211 | 200, of which 22 cascade on delete |
| Tables | 93 | 5 model tables absent (convocations, grade groups, grade points, roll codings); 1 table the model does not know |
| Migrations | 73, in two folders | 61 recorded |

Twelve of the larger production tables have no index other than their primary key, among them `Users`, `UserRoles`, `UserClaims`, `StudentGuardians`, `StudentQualifications`, `HallTickets` and `Addresses`. The production schema is therefore not what the code was written against. The migration history is not a reliable record either: some changes were applied by hand.

The 23 missing unique indexes include the login name and email on `Users`, the email on `StudentRegistrations`, and the name columns of `Roles` and `Permissions`.

### 4.2 What the missing indexes cost (measured)

Cost per execution on the synthetic database, which was first set to production's index state. "Pages read" is the number of 8 KB database pages the statement touched.

| Statement | Before: CPU / pages read | After: CPU / pages read |
| --- | --- | --- |
| Find the account at sign-in (`Users` by normalized login name) | 9.3 ms / 2,779 | 0.1 ms / 7 |
| Find a student's registration by email (every student page) | 8.3 ms / 925 | 0.1 ms / 6 |
| Guardians of one registration | 18.0 ms / 1,586 | 0.1 ms / 5 |
| Qualifications of one registration | 8.0 ms / 684 | 0.1 ms / 5 |
| Admit cards of one registration | 3.1 ms / 109 | 0.1 ms / 2 |

Before the indexes, each of these read the whole table. SQL Server's own missing-index statistics pointed at the same columns (for example 28,906 lookups of `StudentRegistrations` by email with an estimated 99.8% saving).

### 4.3 The index script

`Migrations/Readiness_2027-01_01_PerformanceIndexes.sql` creates 17 non-unique indexes. It is idempotent, skips any index whose table or column is missing or that already has an equivalent, builds online, and has a matching rollback script. It has been run only on the synthetic database (17 created, 37 MB in total; a second run reported all 17 as already present). **It has not been run on production.**

| Table | Index | Why |
| --- | --- | --- |
| Users | normalized login name; normalized email | Sign-in lookup |
| UserClaims | user id | Read at every sign-in and security re-check |
| StudentRegistrations | email; college with active flag | Student pages; college-scoped lists |
| StudentGuardians, StudentQualifications | registration id | Profile pages |
| HallTickets | registration id; exam form id; schedule id | Admit card pages |
| ExamRegistrations, StudentAdmissions, ResultRecords | college id | Every list a college admin opens |
| ResultRecords | schedule id with college id | Publishing and result lists |
| AuditLogs | timestamp | Audit log page |
| PaymentRequestLogs | invoice number; transaction id | Payment callbacks |

About 175 model indexes remain missing from production. They were deliberately left out: no measured query needs them. One further suggestion from the statistics, an index on `Users (CollegeId)` for a dashboard count, was rejected because that count is cached and runs once per user every two minutes.

### 4.4 Queries and round trips

| Finding | Evidence | Status |
| --- | --- | --- |
| The page layout and side menu ran 5 to 8 queries on every page | Confirmed | **Fixed on branch**: the layout reads the user's roles from the per-request object and the header from a 2-minute per-user cache |
| A successful payment return runs about 45 to 50 database round trips; starting a payment 27 to 33 | Reviewed | Open |
| The student's registration is re-read 2 to 3 times per request with a 14-join query | Reviewed | Open |
| Security re-check loads about 8 queries per signed-in user every 2 minutes | Reviewed | Open: the interval is a configuration value |
| Paging is done in SQL on every large list, capped at 100 rows per page | Confirmed | Sound |
| Exports and three "All" options bypass the page cap (`int.MaxValue`, 99,999, 9,999) | Reviewed | Open (PERF-3) |

### 4.5 Connections, transactions, locking

- **Connection pool.** The pool holds at most 100 connections (the default). With everyone arriving at once it peaked at 49 with 500 users and reached 100 from 1,000 upward. With a gradual arrival it stayed at 76 to 81 up to 1,000 users and filled at 1,500. In the 5,000-user runs the application logged about 69,000 pool time-outs.
- **Command time-out** is 120 seconds, so a runaway query holds a connection for two minutes.
- **Isolation.** Read-committed snapshot is on in production, so readers do not block writers. No deadlock was seen in any test; the tests were read-heavy, so this does not prove their absence on write paths.
- **Transactions.** Payment completion is done once, inside a transaction with an application lock, and is sound. Result publishing, re-total approval and bulk marks entry are multi-step writes without one (DATA-2, DATA-3).
- **Soft delete** is a per-query `IsActive` condition, not a global rule, so each query must remember it.

### 4.6 Data integrity counts

The first four rows were measured on production. The rest were measured on a local copy of production data, because my database login is not allowed to run long scans there; they should be repeated on production with `Migrations/Readiness_2027-01_00_PreChecks.sql`, which only reads.

| Check | Result |
| --- | --- |
| Login names held by more than one account | 21 names, 42 accounts, all active students |
| Email addresses held by more than one account | 9 |
| Exam forms with two active admit cards | 59 (118 cards, one exam schedule) |
| Duplicate semester enrollments | 0 |
| Active exam forms duplicated for the same student and schedule | 1,549 groups, 4,036 forms |
| Active subject results duplicated for the same form and subject | 0 |
| Published result records duplicated for the same schedule, college and registration number | 712 groups, 2,049 records |
| Active exam forms with no link to a student | 27,376 of 288,334 |
| Exam forms whose office or program differs from their schedule's | 10,984 |
| Active exam forms sharing a roll number within one schedule | 17,171 groups, 35,408 forms |
| Active subject results with a mark above the full marks | 3,673 |
| Registrations whose college, office or program differs from their admission's | 297 |
| Admissions that no registration points to | 4,403 |
| Payment records sharing a transaction id | 2 |
| Subject results whose exam form is missing | 0 |

Some of these may be legitimate in the legacy data (for example one result record per part of an exam). Each needs a decision by someone who knows the records before a unique rule can be added for all rows.

---

## 5. Scalability assessment

### 5.1 Three different meanings of "50,000"

| Meaning | What it demands | Status |
| --- | --- | --- |
| **50,000 registered students** | Data volume. Tables of this size, indexed. | Tested with 60,000 synthetic students, 289,834 exam forms and 1.74 million subject results. Production already holds 44,651 registrations. Achievable once the indexes are applied and the 5 GB database size cap is raised. |
| **50,000 daily active users** | Depends on how the day is spread. If each user opens 10 pages and half of the day's traffic falls in 2 hours, that is about 35 requests per second, or roughly 140 concurrent active users. | Well within what the rig measured for the application (244 requests per second). **Not shown for the production database tier.** |
| **50,000 concurrent users** | About 12,500 requests per second by this report's definition of an active user. | About 50 times the highest rate the rig served within the target. No evidence, and no realistic need for a university of this size. |

The load that matters is the peak: the last hours before an exam-form deadline and the minutes after results are published. If 20% of 50,000 students arrive within 15 minutes, that is 11 sign-ins per second and a few thousand concurrent users. The measurements below say the present design does not carry that on 2 logical CPUs: it carried 1,000 users arriving at 4 sign-ins per second, and not 1,000 arriving at 11 per second.

### 5.2 Scenarios A to E

"N concurrent active users" means N signed-in people who each open a page every 2 to 6 seconds: about N / 4 requests per second. Ninety percent are students and ten percent staff. In these runs all users arrive and sign in during a short ramp (45 seconds to 4 minutes), which is itself a sign-in rush.

Before (code as deployed, production's index state):

| Scenario | Users | Requests/s | p50 | p95 | p99 | Failed | Sign-in ok | App CPU (cores) | App memory peak | DB CPU (cores) | DB connections peak |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| A | 100 | 21.8 | 14 ms | 100 ms | 207 ms | 0% | 100% | 0.21 | 403 MB | 0.41 | not sampled |
| B | 500 | 92.5 | 23 ms | 702 ms | 7,069 ms | 0% | 100% | 0.89 | 517 MB | 1.56 | 100 |
| C | 1,000 | 158.8 | 586 ms | 4,662 ms | 7,616 ms | 0% | 100% | 1.61 | 854 MB | 2.94 | 100 |
| D | 2,000 | 99.8 | 6.1 s | 38.8 s | 60 s | 1.23% | 99.9% | 1.68 | 1,167 MB | 1.71 | 100 |
| E | 5,000 | 119.9 | 21.1 s | 60 s | 60 s | 13.67% | 3.7% | 1.62 | 1,529 MB | 0.26 | 100 |

After (branch code, 17 performance indexes):

| Scenario | Users | Requests/s | p50 | p95 | p99 | Failed | Sign-in ok | App CPU (cores) | App memory peak | DB CPU (cores) | DB connections peak |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| A | 100 | 21.9 | 7 ms | 29 ms | 115 ms | 0% | 100% | 0.17 | 471 MB | 0.12 | 6 |
| B | 500 | 105.3 | 8 ms | 94 ms | 377 ms | 0% | 100% | 0.70 | 460 MB | 0.93 | 49 |
| C | 1,000 | 151.8 | 40 ms | 7,867 ms | 17,670 ms | 0% | 100% | 1.28 | 818 MB | 1.56 | 100 |
| D | 2,000 | 82.3 | 6.1 s | 58.0 s | 60 s | 4.26% | 90.2% | 1.45 | 970 MB | 1.71 | 100 |
| E | 5,000 | 105.4 | 19.2 s | 60 s | 60 s | 11.42% | 4.3% | 1.44 | 1,557 MB | 0.23 | 100 |

Reading these tables:

- **A and B improved clearly.** At 500 users the p95 fell from 702 ms to 94 ms and the database did 40% less work.
- **C did not pass in either state.** The median fell from 586 ms to 40 ms, but the p95 is dominated by the sign-in rush in the 90-second ramp (11 sign-ins per second), by long searches, and possibly by the test-machine effect described in section 5.3. The p95 after the changes is worse than before; both are far outside the target. Section 5.3 separates the steady state from the ramp.
- **D and E are beyond capacity in both states.** The differences between "before" and "after" at these levels are noise in an overloaded system, not a result. At 2,000 users the changed build had more failed requests (4.26% against 1.23%).
- **Indexes alone** (deployed code, new indexes) gave p95 131 ms at 500 users and did not help at 1,000 (p95 8,827 ms).

### 5.3 Steady state, separated from the sign-in rush

A second series used the branch build with users arriving at about 4 sign-ins per second. The percentiles below cover only the "hold" phase, after every user has arrived.

**First pass (150-second hold).**

| Users | p50 | p95 | p99 | Failed | Sign-in ok | DB connections peak |
| --- | --- | --- | --- | --- | --- | --- |
| 500 | 8 ms | 216 ms | 693 ms | 0% | 100% | 68 |
| 750 | 9 ms | 723 ms | 3,162 ms | 0% | 100% | 100 |
| 1,000 | 16 ms | 1,309 ms | 4,910 ms | 0% | 100% | 100 |
| 1,500 | 69 ms | 1,791 ms | 5,482 ms | 0% | 100% | 100 |

Medians were low and nothing failed, but every page, including trivial ones, had a multi-second tail. That pattern is periodic stalling, and the cause was the test machine:

- The laptop's memory was 89% committed, mostly by other programs.
- The database engine's own log shows Windows sending it a system-wide "memory is low" signal about every 65 seconds during these runs. Each time, the engine emptied its query-plan cache (one statement was left in it when checked), so every query had to be compiled again at the same moment.
- Database CPU jumped to its 4-core limit for several seconds at those same times, at every load level.

**Second pass (300-second hold, every request recorded).** By then the system-wide signals had mostly stopped.

| Users | Requests/s | p50 | p95 | p99 | Failed | Sign-in ok | App CPU (of 2) | App CPU per request | DB CPU (cores) | App memory | DB connections peak |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 750 | 183 | 10 ms | 78 ms | 378 ms | 0% | 100% | 1.01 | 5.5 ms | 1.69 | 553 to 602 MB | 81 |
| 1,000 | 244 | 16 ms | 96 ms | 242 ms | 0% | 100% | 1.35 | 5.6 ms | 2.16 | 596 to 635 MB | 76 |
| 1,500 | 306 | 527 ms | 2,823 ms | 4,559 ms | 0% | 100% | 1.75 | 5.7 ms | 2.26 | 833 to 1,012 MB | 100 |

In the 750-user run three low-memory signals still arrived during the first minute of the hold, which let the effect be measured. Requests that started in the five seconds after a signal had a p95 of 654 ms, and 9.0% of them took longer than 500 ms. For all other requests that share was 0.2% to 0.4%. Of all requests over 500 ms in that run, 72% were in flight at a signal or started within 15 seconds after one. With those seconds left out, the p95 was 63 ms.

What this establishes:

- With a gradual arrival, the branch build on 2 logical CPUs carried **1,000 concurrent active users (244 requests per second)** inside the target, using two thirds of its CPU.
- **1,500 users is past the limit.** The application's two CPUs were 88% busy and the median was over half a second. The slowness was uniform, not tied to the memory signals. No request failed.
- The first pass is kept because it shows how far a database that is short of memory moves the tail while the median stays low. Monitoring that watches only averages would miss it.
- The scenario tables in section 5.2 were measured on the same machine earlier the same day. Their medians, CPU figures and failure rates stand. Their p95 and p99 values may be inflated in the same way. The engine's log no longer covered those runs when the effect was found, so this could not be checked.
- In both passes four text searches stayed above 500 ms at p95 (section 6).

### 5.4 Sign-in rush

Twenty new sign-ins per second for 90 seconds, each followed by the dashboard:

| | Before | After |
| --- | --- | --- |
| Sign-in time, p50 | 7,300 ms | 6,118 ms |
| Sign-in time, p95 | 13,157 ms | 11,123 ms |
| Failed | 0% | 0% |
| App CPU | 1.88 cores | 1.95 cores |
| DB CPU | 0.21 cores | 0.10 cores |

The application's CPU is the limit, not the database: the rig completed about 16 sign-in sequences per second with both CPUs fully busy and requests queuing for seconds. Each sequence (sign-in page, password check, dashboard) costs about 0.12 seconds of CPU, much of it the deliberate cost of password hashing, which must not be weakened. Saturation is therefore about **8 sign-in sequences per second per logical CPU**. Plan well below that: 4 per second was comfortable on two CPUs that were also serving 1,000 users (section 5.3), and 11 per second was not (section 5.2).

### 5.5 Where the limits are

| Limit | Evidence |
| --- | --- |
| Application CPU: 5.5 to 5.7 ms per request in steady state; 6.7 ms when the sign-in ramp is included | Measured (sections 5.3 and 5.2) |
| Sign-in CPU: about 120 ms per sign-in sequence | Measured |
| Database work per request: about 9 ms of CPU on a laptop core after the changes | Measured |
| Text searches: 115 to 317 ms median at 500 users even with no database cap | Measured (section 6) |
| Connection pool of 100 per instance | Measured: 76 to 81 in use at 750 to 1,000 users, full at 1,500, time-outs at 5,000 |
| Memory: about 0.6 GB at 750 to 1,000 users, 1.0 GB at 1,500, 1.5 GB under overload; one large export adds up to 0.9 GB | Measured. The B2 plan has 3.5 GB shared by four apps and already averages 70% used. |

### 5.6 Vertical or horizontal scaling

**Scale up first.** The application cannot run correctly on two instances today: caches, session, rate limits, import tokens and background jobs live in one process's memory, uploaded files sit on one server's disk, and the Basic plan offers neither slots nor autoscale. A larger single instance on a dedicated plan, and a larger database tier, need no code change.

**Scale out later, and only if a staging test shows one large instance is not enough.** The work needed before a second instance is listed under CAP-3 in section 12. Nothing measured here justifies microservices, Kubernetes, a message broker or a separate search service.

---

## 6. Search optimisation results

Response times of the search and list pages at 500 concurrent users. The "before" column comes from a run on a freshly started process, so compare medians rather than p95.

| Page | Before: p50 | Indexes only: p50 / p95 | Indexes and code: p50 / p95 |
| --- | --- | --- | --- |
| Student search (paged) | 429 ms | 351 / 633 ms | 317 / 553 ms |
| Result search | 225 ms | 199 / 1,018 ms | 148 / 974 ms |
| Exam form search | 136 ms | 132 / 2,267 ms | 115 / 3,076 ms |
| Admission search | 66 ms | 39 / 627 ms | 38 / 768 ms |
| Subject search | 26 ms | 17 / 117 ms | 13 / 110 ms |
| Exam form list (no search) | 130 ms | 27 / 159 ms | 24 / 54 ms |
| Result list (no search) | 117 ms | 29 / 132 ms | 24 / 97 ms |
| Student list (no search, paged) | 11 ms | 10 / 43 ms | 9 / 21 ms |

**What improved.** The lists a college admin opens: they filter by college, and the college columns had no index in production.

**What did not.** Student, result and exam-form searches remain the slowest pages and miss the 500 ms p95 target. The cause is the shape of the search, which was left unchanged because changing it changes what users find:

- `Contains` becomes `LIKE '%text%'`, which no ordinary index can serve, so the whole table is read.
- Each search looks in 3 to 7 columns, often across 3 or 4 joined tables. The exam-form search tests seven columns across four joins ([ExamRegistrationService.cs](FWU.Exam.Management.Infrastructure/Services/ExamRegistrationService.cs), lines 264 to 271).
- The same scan runs a second time to count the total.
- Two pages search as the user types, after a 600 ms pause, with no minimum length.

The cleanest run (750 users, gradual arrival, section 5.3) gives the same picture: exam-form search 184 ms median and 2,273 ms p95; result search 157 and 853 ms; student search 297 and 554 ms; admission search 35 and 515 ms. Every other page in that run had a p95 below 190 ms.

These times are from a database with no throughput cap. On a 10 DTU database they would be much longer.

**Options, each needing a decision because it changes behaviour:**

1. Require at least 3 characters and cancel the previous request when a new one starts (front end only).
2. When the text looks like a registration number, symbol number or roll number, match it exactly or by prefix on the indexed column first, and fall back to "contains" only if nothing is found.
3. Add a SQL Server full-text index for names (available on Azure SQL at no extra cost).
4. Drop the exact total on search results and show "more results" instead.

Options 1 and 2 are small changes and are the ones to try first. Their effect has not been measured.

---

## 7. Security findings

Reviewed against the OWASP Top 10 and ASVS areas: access control, authentication, session management, input handling, output encoding, cryptography, logging, configuration and dependencies.

### 7.1 Findings

| ID | Severity | Finding | Where | Evidence | Status |
| --- | --- | --- | --- | --- | --- |
| SEC-1 | High | The office check was skipped for any URL ending in a static file extension, including URLs routed to controllers. A college admin of one office could open another office's pages. | [TenantAuthorizationMiddleware.cs](FWU.Exam.Management.Web/Middleware/TenantAuthorizationMiddleware.cs) | Confirmed at runtime: before, `/tenant/ENG/Dashboard/Index/x.js` returned the page; after, it redirects to the user's own office | **Fixed** |
| SEC-2 | High | First password is the date of birth, set past the password policy. The "must change password" flag is only a redirect at sign-in. The password is also stored in the SMS log. | [StudentRegistrationService.cs](FWU.Exam.Management.Infrastructure/Services/StudentRegistrationService.cs), [BulkUserCreationService.cs](FWU.Exam.Management.Infrastructure/Services/BulkUserCreationService.cs), [Login.cshtml.cs](FWU.Exam.Management.Web/Areas/Identity/Pages/Account/Login.cshtml.cs) | Confirmed | Open |
| SEC-3 | Medium | Bill titles (fees) and payment types can be edited and deleted by id with no college scope. In production only FacultyAdmin and SuperAdmin hold these permissions, so it is latent; the default grants for a new installation give them to CollegeAdmin. | [BillTitleService.cs](FWU.Exam.Management.Infrastructure/Services/BillTitleService.cs) | Confirmed (code and production grants) | Open |
| SEC-4 | High | `users.delete` was on a private helper, where the framework ignores it. The delete form needed only `users.view`, which 9 non-super accounts hold in production. | [UserController.cs](FWU.Exam.Management.Web/Controllers/UserController.cs) | Confirmed | **Fixed** |
| SEC-5 | Medium | No global antiforgery filter. Seven POST actions accepted requests without a token and one GET action changed data. The cookies are `SameSite=Lax`, which blocks cross-site POSTs in current browsers but not the GET. | Student registrations, boards, users, subject offerings controllers | Confirmed at runtime: 400 without the token, 200 with it; GET now returns 405 | **Fixed** |
| SEC-6 | Medium | Two-factor sign-in can be enabled but is never asked for at sign-in. No production account has it enabled, so every staff account is protected by a password alone. | [Login.cshtml.cs](FWU.Exam.Management.Web/Areas/Identity/Pages/Account/Login.cshtml.cs) | Confirmed (code; production count 0) | Open: needs a decision |
| SEC-7 | Medium | Semester enrollment pages check only the role. Any college admin can run the office-wide promotion and edit payment and result status on enrollments. | [SemesterEnrollmentsController.cs](FWU.Exam.Management.Web/Areas/Students/Controllers/SemesterEnrollmentsController.cs) | Reviewed | Open |
| SEC-8 | Medium | Password-reset and confirmation pages reveal whether an email has an account. Links in emails are built from the request's host name; `AllowedHosts` is `*`. | Identity pages, `appsettings.json` | Reviewed | Open |
| SEC-9 | Medium | CSV exports passed values starting with `=`, `+`, `-` or `@` through, so a name typed by an anonymous applicant could run as a formula when staff open the file. | [StringExtensions.cs](FWU.Exam.Management.Domain/Extensions/StringExtensions.cs) | Confirmed | **Fixed** |
| SEC-10 | Medium | Sign-in is limited per address and account together, so one password tried against many accounts is never slowed. With SEC-2 this matters. The anonymous entrance payment start has no limit. | [EntryPoint.cs](FWU.Exam.Management.Web/EntryPoint.cs), [EntranceController.cs](FWU.Exam.Management.Web/Areas/Exams/Controllers/EntranceController.cs) | Reviewed | Open |
| SEC-11 | Medium | Several by-id reads and writes rely on the office filter alone, so a user can act outside their college but inside their office: symbol-number lists and export, registration notifications, a posted college id, subject results, subject assignments. | Listed services | Reviewed | Open |
| SEC-12 | Medium | Excel imports had no size or row limit. | Student registration and subject catalog imports | Confirmed | **Fixed** for these two; the result import has a size limit but no row limit |
| SEC-13 | Medium | The eSewa callback signature is checked over whatever field list the callback itself names. The server-to-server status call still protects the exam-fee flow. The entrance flow does not compare the paid amount with the fee. | [ESewaService.cs](FWU.Exam.Management.Infrastructure/Services/ESewaService.cs), [EntranceExamApplicationService.cs](FWU.Exam.Management.Infrastructure/Services/EntranceExamApplicationService.cs) | Reviewed | Open |
| SEC-14 | Low | Login names were written to the log at warning level; a gateway response was printed to the console; reset links are stored in the email log. | Login page, eSewa service, email log | Confirmed | **Partly fixed** (first two) |
| SEC-15 | Medium | Uploaded photos, signatures and documents are public files under the web root. Names are random, so a link must be known, but no sign-in is needed. Files are checked by extension only. | [FileUploadHelper.cs](FWU.Exam.Management.Web/Helpers/FileUploadHelper.cs) | Confirmed | Open |
| SEC-16 | Low | Content Security Policy allows inline script. No HTTPS redirect in the app (the platform's "HTTPS only" is on). | [SecurityHeadersMiddleware.cs](FWU.Exam.Management.Web/Middleware/SecurityHeadersMiddleware.cs) | Confirmed | **Partly fixed**: `object-src 'none'` and `base-uri 'self'` added |
| SEC-17 | Low | The two FacultyAdmin accounts can send free-text SMS and email through the university's gateway from the "test" pages. | Test SMS and email controllers | Confirmed (code and production grants) | Open |
| SEC-18 | Low | A few actions bind whole entities, so fields not on the form can be posted, including the office id on new rows. | Tenants, entrance schedules, college admin assignments | Reviewed | Open |
| SEC-19 | Low | The scaffolded account pages let a student delete their own login or change the login name by changing email. | Identity "Manage" pages | Reviewed | Open |
| SEC-20 | Low | Two payment pages write a gateway status into the page without encoding. | eSewa and payment verification views | Reviewed | Open |
| SEC-21 | Low | A few actions need only a view permission or a role to change data. | Boards, entrance, payment reconciliation | Reviewed | Open |
| SEC-22 | Low | The permission editor replaces a role's whole set for every office. Only SuperAdmin holds the permission in production. | Permission controllers | Confirmed (production grants) | No action now |
| SEC-23 | Low | Any signed-in user can list all offices; an unknown sort name causes an error page. | Tenant controllers | Reviewed | Open |
| DEP-1 | High | Two published advisories in `Microsoft.Extensions.Identity.Core` 10.0.7, which the Identity packages pull in (GHSA-fq9x-gv3c-8fxr, high; GHSA-47j5-f64q-w7xc, moderate). | Project files | Measured (`dotnet list package --vulnerable`) | **Fixed**: 10.0.16 |
| DEP-2 | Low | `npm audit` reports one high-severity advisory in `source-map-js`, a build-time dependency of the CSS tooling that is not shipped to the server. | `package-lock.json` | Measured | Open: `npm audit fix` |

### 7.2 Checked and found sound

- No SQL injection: the only raw SQL is parameterised.
- Everything needs sign-in unless marked. Self-registration is off.
- Cookies are HttpOnly, Secure and `SameSite=Lax`.
- Production configuration holds no secrets; the database is reached with a managed identity.
- No account named like the development seed accounts exists in production.
- Student pages are keyed on the signed-in user: a student cannot open another student's admit card, marksheet or payments.
- The exam-fee payment returns check ownership, the gateway's status, the amount and replay.
- Marks entry, exam forms, admit cards, re-totals and result records check college scope.
- Deactivated users lose access within two minutes.

### 7.3 Multi-college isolation

Isolation between **offices** is enforced in the database layer by query filters and, after the SEC-1 fix, at the URL. Isolation between **colleges inside an office** is applied by each service and has gaps (SEC-7, SEC-11). The acceptance target "no unauthorized cross-college data access" is therefore **not yet met in full**.

---

## 8. Code quality findings

### 8.1 Performance defects in code

| ID | Severity | Finding | Where | Status |
| --- | --- | --- | --- | --- |
| PERF-1 | Critical | Subject result create and edit load every exam form in scope, then send all their ids back to the database, to fill one dropdown | [ExamSubjectResultService.cs](FWU.Exam.Management.Infrastructure/Services/ExamSubjectResultService.cs) | Open |
| PERF-2 | Critical | Admit card "download all": no required filter, every PDF rendered in the request, the logo re-read for each card, the ZIP held in memory | [AdmitCardsController.cs](FWU.Exam.Management.Web/Areas/Exams/Controllers/AdmitCardsController.cs), [AdmitCardPdfExporter.cs](FWU.Exam.Management.Web/Helpers/AdmitCardPdfExporter.cs) | Open |
| PERF-3 | Critical | Exports bypass the page cap. The student registration Excel export joins two child collections in one query and ignores the search text. | Students, admissions, enrollments, exam forms, results controllers | Open |
| PERF-4 | High | Searches scan whole tables (section 6) | Search services | Open |
| PERF-5 | High | Layout and menu queries on every page | [_Layout.cshtml](FWU.Exam.Management.Web/Views/Shared/_Layout.cshtml), [_SideMenu.cshtml](FWU.Exam.Management.Web/Views/Shared/_SideMenu.cshtml) | **Fixed** |
| PERF-6 | High | Student registration import runs row by row in the request, with a password hash and two messages per row | [StudentRegistrationsController.cs](FWU.Exam.Management.Web/Areas/Students/Controllers/StudentRegistrationsController.cs) | **Partly fixed**: capped at 10 MB and 2,000 rows |
| PERF-7 | High | Bulk account creation is a fire-and-forget task with a table scan per student; a restart leaves the job "running" forever | [BulkUserCreationService.cs](FWU.Exam.Management.Infrastructure/Services/BulkUserCreationService.cs) | Open |
| PERF-8 | High | "Check all pending" payments calls the gateway for every pending payment in one request | [PaymentReconciliationService.cs](FWU.Exam.Management.Infrastructure/Services/PaymentReconciliationService.cs) | Open |
| PERF-9 | High | Result import has no row cap and keeps the parsed file in memory for 60 minutes | [ExamResultImportService.cs](FWU.Exam.Management.Infrastructure/Services/ExamResultImportService.cs) | Open |
| PERF-10 | High | Payment verification loads every voucher to match a 6-character suffix in memory | [PaymentVerificationService.cs](FWU.Exam.Management.Infrastructure/Services/PaymentVerificationService.cs) | Open |
| PERF-11 | Medium | Outbound calls to the SMS, email and payment services had no time-out (100 seconds by default) | [EntryPoint.cs](FWU.Exam.Management.Web/EntryPoint.cs) | **Fixed**: 30 seconds |
| PERF-12 | Medium | One log line per saved entity at information level | Save interceptors | **Fixed**: debug level |
| PERF-13 | Medium | The promotion job runs at every process start, loads every active enrollment and has no lock | [SemesterPromotionBackgroundService.cs](FWU.Exam.Management.Infrastructure/Services/SemesterPromotionBackgroundService.cs) | Open |
| PERF-14 | Medium | Reference data (levels, programs, grading schemes, gateway settings) is re-read on every use | Several services | Open |

PERF-1 and three of the exports in PERF-3 were measured with one signed-in exam-office user, nobody else using the application, and the synthetic database (289,834 exam forms, 60,000 students):

| Request | Time | Response size | Application memory added | CPU time |
| --- | --- | --- | --- | --- |
| Open "create subject result" | 7.9 s | 12.8 MB page | 628 MB | 9.0 s |
| Student registrations, Excel export | 14.9 s | 7.2 MB | 271 MB | 18.5 s |
| Student registrations, CSV export | 0.6 s | 5.5 MB | 52 MB | 0.7 s |
| Exam forms, Excel export, no filter | 18.7 s | 8.7 MB | 938 MB | 23.2 s |

The process grew from 239 MB to 1.8 GB over these four requests and had not given the memory back when the check ended. It ran with a 2 GB managed-heap cap for this check so that it could not exhaust the test machine. On the production plan (3.5 GB shared by four apps, 70% used on average) a few such requests at the same time would be enough to run out of memory. Production has 38% more exam forms than the synthetic database.

The other "Open" rows in this table are **Reviewed**: found by reading the code and not exercised. PERF-2 was not run.

### 8.2 Error handling and logging

| Finding | Evidence | Status |
| --- | --- | --- |
| About 279 of 367 `catch` blocks neither log nor rethrow (counted by a script, so approximate) | Reviewed | Open |
| Under overload the server logged about 69,000 database errors while clients saw no HTTP 5xx: failures appeared as time-outs, redirects or pages with status 200 | Measured (5,000-user run) | Open |
| Exception text is shown to users in several places | Reviewed | Open |
| The log is a plain-text file on the app server's disk, with no request id, URL or user. One series of load runs wrote a 252 MB log file, most of it stack traces from the overloaded 5,000-user run. | Measured | Open |
| Sign-in attempts were logged at warning level: 37,918 warning lines in the "before" runs, 9 after | Measured | **Fixed** |

### 8.3 Maintainability

| Finding | Status |
| --- | --- |
| Migrations live in two folders plus hand-written SQL scripts; production does not match any of them exactly | Open |
| Two service registrations for the same interface (dead duplicate) | **Fixed** |
| The student "Profile" menu link returned 404 | **Fixed** |
| Three tests are marked `KnownFailure` and excluded from the build gate | Open |
| Nothing is tested through HTTP; payment callbacks have no tests; SQLite in the tests hides SQL Server behaviour | Open |
| Every page loads about 451 KB of unbundled CSS and JavaScript before compression | Partly addressed: versioned files are now cached by the browser for a year |

---

## 9. Infrastructure requirements

| Need | Why | Minimum |
| --- | --- | --- |
| A larger database tier | CAP-1 | See section 14 |
| A dedicated App Service plan on a tier with deployment slots | The plan is shared by 4 apps at 70% memory; Basic has no slots and no autoscale | Premium v3 |
| A staging slot or environment with its own database | OPS-1, and to load-test on real hosting | One slot, one small database with synthetic data |
| Longer backup retention and a tested restore | OPS-2 | Section 14 |
| Private file storage for uploads | SEC-15, CAP-3, OPS-2 | An Azure Storage container, files served through an authorised action |
| Monitoring and alerts | OPS-3 | Application Insights and Azure Monitor alerts |
| A health check | So the platform can restart an unhealthy instance | `/healthz/ready`, added on the branch |

Not required by anything measured: a container orchestrator, a message broker, a separate search engine, a CDN, a second region.

---

## 10. Load testing results

### 10.1 Method

| Item | Value |
| --- | --- |
| Tool | k6 2.4.0, scripts in [tests/load](tests/load) |
| Data | Synthetic only: database `FwuExam_LoadTest` with 60,000 generated students and accounts, 289,834 exam forms, 1.74 million subject results, 53 colleges. No real student data. |
| Machine | Intel Core i5-11400H (6 cores, 12 threads), 16 GB, Windows 11 |
| Application | Release build, limited to 2 logical CPUs to resemble the B2 plan's 2 vCPU |
| Database | SQL Server LocalDB on the same machine |
| Production | Never load-tested. Production was only read, with small read-only queries. |

Limits of this rig, which matter for every number in this report:

- **The database is not comparable to production's.** LocalDB has no DTU cap. Production's S0 is far smaller. The runs measure the application and the query plans, not the production database's ceiling.
- The load generator and the database ran on the same machine as the application and were not kept off its two CPUs.
- **The machine was short of memory**, which inflated p95 and p99 in some runs by a factor of up to ten (section 5.3). Medians were not affected.
- Runs are short (3 to 12 minutes). There was no soak test.
- The mixed workload only reads. Payment, exam-form submission, marks entry, publishing and imports were not load-tested.
- SMS, email and payment gateways were pointed at a closed port and never called.

### 10.2 The ten requested workloads

| Workload | Covered by | Result at 500 users, after (p50 / p95) |
| --- | --- | --- |
| 1. Student login | Sign-in in every run; sign-in rush | 70 / 154 ms; rush in section 5.4 |
| 2. Student profile | `student profile` | 14 / 99 ms |
| 3. College listing | `colleges list` (exam office users; added after the 500-user runs) | 18 / 34 ms, measured at 750 users |
| 4. Program listing | `programs list` | 5 / 49 ms |
| 5. Subject searching | `subjects search` | 13 / 110 ms |
| 6. Academic session retrieval | `academic years`, `semesters list` | 4 / 35 ms and 4 / 27 ms |
| 7. Student enrollment | Concurrency test, section 10.4 | See below |
| 8. Administrative dashboards | `staff dashboard` | 8 / 80 ms |
| 9. Paginated student search | `students search (paged)`, `students list (paged)` | 317 / 553 ms and 9 / 21 ms |
| 10. Report generation | `exam forms export csv` for one schedule | 3 / 62 ms. Whole-table exports were measured one at a time: 15 to 19 s each (section 8.1). |

### 10.3 Acceptance targets

Everyone arriving within a short ramp (scenarios A to E, branch build):

| Target | 100 users | 500 users | 1,000 users | 2,000 users | 5,000 users |
| --- | --- | --- | --- | --- | --- |
| p95 below 500 ms for read-only requests | Met (20 ms) | Met (86 ms) | Missed (8.0 s) | Missed | Missed |
| Error rate below 1% | Met (0%) | Met (0%) | Met (0%) | Missed (4.26%) | Missed (11.42%) |
| Stable database connections | Met (6) | Met (49 of 100) | At the limit (100) | At the limit | Pool time-outs |

Gradual arrival at 4 sign-ins per second, measured after everyone has arrived (section 5.3, second pass):

| Target | 750 users | 1,000 users | 1,500 users |
| --- | --- | --- | --- |
| p95 below 500 ms | Met (78 ms) | Met (96 ms) | Missed (2.8 s) |
| Error rate below 1% | Met (0%) | Met (0%) | Met (0%) |
| Stable database connections | Met (81 of 100) | Met (76 of 100) | At the limit (100) |

Other targets:

| Target | Result |
| --- | --- |
| No unauthorized cross-college access | One bypass found, fixed and verified (SEC-1). Gaps inside an office remain (SEC-7, SEC-11). **Not met in full.** |
| No duplicate enrollment under concurrency | **Not met** in production's present state. Met with the unique rule and the branch code (section 10.4). |
| No unbounded memory growth | Not verified. Memory followed load (about 0.6 GB at 1,000 users, 1.0 GB at 1,500, 1.5 GB under overload). After 70 minutes of runs the process stood at 897 MB. After four heavy single requests it stood at 1.8 GB and had not given the memory back. No soak test was run. |

### 10.4 Duplicate enrollment under concurrency

Ten staff sessions opened the batch-enrollment form, waited for the same instant, and submitted the same 25 students for the same semester.

| Database and code | Requests accepted | Rows created | Students enrolled more than once |
| --- | --- | --- | --- |
| No unique rule (production today), deployed code | 10 of 10 | 250 | 25 of 25, ten times each |
| Unique rule from migration `20261223134940`, deployed code | 1 of 10; nine returned an error page | 25 | 0 |
| Unique rule, branch code | 10 of 10 | 25 | 0 |

The rule in the database is what prevents the duplicates. The code change makes the losing requests finish normally ("already enrolled, skipped") instead of failing.

---

## 11. Implemented improvements

All changes are on branch `chore/production-readiness-audit`, uncommitted. No API route, form field name or academic rule was changed. No test was removed or weakened.

| # | Change | Main files | Tests and verification |
| --- | --- | --- | --- |
| 1 | Office check no longer skipped for controller URLs ending like a file (SEC-1) | [TenantAuthorizationMiddleware.cs](FWU.Exam.Management.Web/Middleware/TenantAuthorizationMiddleware.cs) | 5 new tests; runtime check before and after |
| 2 | `users.delete` moved to the action that runs (SEC-4) | [UserController.cs](FWU.Exam.Management.Web/Controllers/UserController.cs) | 2 new tests, one of which fails if any authorization attribute is placed on a non-public method |
| 3 | Antiforgery token required on seven POST actions; subject-offering archive is POST only (SEC-5) | Four controllers, six views | 3 new tests, one of which fails if a future state-changing action lacks the token; runtime check |
| 4 | CSV exports neutralise formula prefixes (SEC-9) | [StringExtensions.cs](FWU.Exam.Management.Domain/Extensions/StringExtensions.cs) | New tests; phone numbers and signed numbers unchanged |
| 5 | Import limits: 10 MB; 2,000 rows (students), 5,000 rows (subjects); at most 30 errors shown (SEC-12) | Two controllers | Build and existing tests |
| 6 | Less sensitive and less noisy logging (SEC-14, PERF-12) | Login page, eSewa service, save interceptors | Warning lines in the load runs: 37,918 before, 9 after |
| 7 | 30-second time-out on outbound SMS, email and payment calls (PERF-11) | [EntryPoint.cs](FWU.Exam.Management.Web/EntryPoint.cs) | Build |
| 8 | Layout and menu no longer query the database on every page (PERF-5). The header is cached per user, in process memory, for 2 minutes. It holds a display name, office name and logo path; nothing is cached in a shared or public cache. | [LayoutHeaderProvider.cs](FWU.Exam.Management.Web/Helpers/LayoutHeaderProvider.cs), layout, menu, 15 section views | 5 new tests; load tests |
| 9 | Health endpoints `/healthz/live` and `/healthz/ready` (OPS-3) | [DatabaseHealthCheck.cs](FWU.Exam.Management.Web/Health/DatabaseHealthCheck.cs) | New tests; runtime check (both return 200) |
| 10 | Versioned CSS and JavaScript cached by the browser for a year | [EntryPoint.cs](FWU.Exam.Management.Web/EntryPoint.cs) | Runtime check |
| 11 | Content Security Policy: `object-src 'none'`, `base-uri 'self'` (SEC-16) | [SecurityHeadersMiddleware.cs](FWU.Exam.Management.Web/Middleware/SecurityHeadersMiddleware.cs) | Build |
| 12 | Identity and EF Core packages 10.0.7 to 10.0.16 (DEP-1) | Three project files | All tests |
| 13 | Student "Profile" link no longer returns 404 | [StudentDashboardController.cs](FWU.Exam.Management.Web/Areas/Students/Controllers/StudentDashboardController.cs) | Runtime check |
| 14 | Batch enrollment survives a concurrent duplicate (DATA-1) | [SemesterEnrollmentService.cs](FWU.Exam.Management.Infrastructure/Services/SemesterEnrollmentService.cs) | 1 new test; concurrency test |
| 15 | Database scripts: read-only pre-checks, 17 performance indexes, rollback | [Migrations](Migrations) (`Readiness_2027-01_*`) | Run twice on the synthetic database. **Not run on production.** |
| 16 | Load-test kit and instructions, including a check for the test-machine effect in section 5.3 | [tests/load](tests/load) | Used for every load figure in this report |

Test suite: 1,006 passed before; **1,043 passed, 0 failed** after (37 new tests). Build: 0 errors.

---

## 12. Remaining risks

Ordered by what should be done first. "Decision" marks items that change an academic or business rule, or production infrastructure, and so need approval before any work.

### Before the next exam cycle at today's scale

| Risk | What to do | Decision |
| --- | --- | --- |
| CAP-1: database at 100% | Raise the tier (section 14) | Yes |
| SEC-1, SEC-4, SEC-5 and the other branch fixes are not deployed | Review, merge and deploy the branch | Yes |
| Missing indexes | Run the index script in a quiet window | Yes |
| DATA-1: no unique rules | Run the pre-checks on production, decide which duplicate survives, deactivate the others, then apply migration `20261223134940` | Yes |
| DATA-7: 21 duplicated login names | Decide which account each student keeps; then add the unique index on the login name | Yes |
| OPS-2: backups | Lengthen retention, add long-term retention, restore once into a scratch database to prove it works | Yes |
| OPS-1: deployment | Add a staging slot, a manual approval before production, and a schema step | Yes |

### Before all 50,000 students are onboarded

| Risk | What to do | Decision |
| --- | --- | --- |
| SEC-2: date-of-birth passwords | Enforce the forced change on every request; stop storing the password in the SMS log; consider one-time random passwords | Yes |
| SEC-6: no two-factor sign-in | Honour two-factor at sign-in and require it for staff | Yes |
| SEC-10: password spraying | Add a per-address sign-in limit | Yes (thresholds) |
| SEC-15: public uploads | Move to private storage | Yes |
| PERF-1 to PERF-3: requests that can exhaust the server | Single-row dropdown on edit; a required schedule filter; streamed exports | Partly |
| PERF-4: searches | Options in section 6 | Yes |
| DATA-2, DATA-3: publishing and marks without locks | Application lock around publish, confirm and marks save; transaction around re-total approval | No |
| DATA-6: paid payment overwritten | Conditional update in the two "mark failed" paths | No |
| SEC-7, SEC-11: college scope gaps | Apply the existing scope to each by-id path | Partly |
| OPS-3: no monitoring | Application Insights and alerts (section 14) | Yes (cost) |
| Capacity is unproven on real hosting | Repeat the load tests on a staging copy of the chosen tiers | Yes |

### Before a second instance is added (CAP-3)

- Move session, rate limits and import tokens to a shared store, or accept per-instance behaviour where that is safe.
- Persist the Data Protection key ring explicitly.
- Add a database lock to the promotion and reconciliation jobs so only one instance runs them.
- Move uploads off the local disk.
- Send logs to a central store instead of a local file.

### Data decisions

DATA-4 (cascading deletes), DATA-5 (roll-number uniqueness) and the counts in section 4.6 need someone who knows the records to say what the rule is. Until then no constraint can be added for existing rows.

---

## 13. Deployment checklist

Nothing below has been done. Nothing was deployed and no production setting or data was changed.

### 13.1 Before deploying the branch

- [ ] Code review of the branch (43 changed files and 20 new files, besides this report).
- [ ] Back up the database (or confirm the point-in-time window covers the deployment).
- [ ] Run `Readiness_2027-01_00_PreChecks.sql` on production. It only reads. Save the output.
- [ ] Confirm every page that posts through JavaScript has been tried in a browser on staging: approve, delete and "generate number" on student registrations; "add country" on boards; bulk account creation.
- [ ] Tell users that a student registration import is now limited to 2,000 rows and 10 MB per file.

### 13.2 Database, in a quiet window

- [ ] Raise the database tier first (index builds need capacity).
- [ ] Run `Readiness_2027-01_01_PerformanceIndexes.sql`. Expect 17 "created" lines. It can be re-run safely.
- [ ] Rollback if needed: `Readiness_2027-01_01_PerformanceIndexes_Rollback.sql` drops only these 17 indexes.
- [ ] Only after duplicates are resolved and the choice is approved: apply migration `20261223134940` using its `.sql` file.

### 13.3 Deploy

- [ ] Deploy to a staging slot and open `/healthz/ready` (expect `Healthy`).
- [ ] Sign in as a super admin, a college admin and a student. Open the dashboard, a list, a search and an export.
- [ ] As a college admin, request another office's URL ending in `/x.js` and confirm the redirect to the user's own office.
- [ ] Swap to production. Set the App Service health check path to `/healthz/ready`.

### 13.4 After

- [ ] Watch the database DTU, response times and the error log for one working day.
- [ ] Rollback for code: swap the slots back. The index script and the branch code are independent; either can stay while the other is rolled back.

---

## 14. Recommended server configuration

These are recommendations to confirm with a load test on the real tiers. They follow from the measurements; they are not proven on Azure.

### Application

| Setting | Now | Recommended |
| --- | --- | --- |
| Plan | Basic B2, shared by 4 apps | A dedicated Premium v3 plan for this app |
| Size, normal weeks | 2 vCPU, 3.5 GB (shared) | P1v3: 2 vCPU, 8 GB |
| Size, exam-form deadlines and result days | same | P2v3 (4 vCPU, 16 GB) or P3v3 (8 vCPU, 32 GB), scaled up beforehand and down afterwards |
| Instances | 1 | 1, until the CAP-3 work is done |
| Health check path | none | `/healthz/ready` |
| Deployment slots | none | `staging`, swapped into production |
| Auto-heal | off | Restart on sustained slow requests or memory above a threshold |

Why these sizes: the application used about 5.6 ms of CPU per request in steady state and about 120 ms per sign-in sequence. Two logical CPUs carried 1,000 concurrent users who arrived gradually, and did not carry 1,000 who arrived within 90 seconds. A result-day peak of 10 to 20 sign-ins per second needs 4 to 8 vCPU for sign-in alone. A laptop CPU thread is not an Azure vCPU, so these are starting points for a staging test, not guarantees.

### Database

| Setting | Now | Recommended |
| --- | --- | --- |
| Tier | Standard S0, 10 DTU | At least Standard S3 (100 DTU) or General Purpose 2 vCores for normal weeks; 4 vCores or more for peaks |
| Maximum size | 5 GB (1.9 GB used) | 50 GB or more |
| Point-in-time retention | 7 days | 35 days |
| Long-term retention | none | Weekly for 12 weeks, monthly for 12 months, yearly for as long as exam records must be kept |
| Automatic tuning | index creation off | Leave off; add indexes deliberately |
| Access to Query Store for the team | denied to the audit login | Grant `VIEW DATABASE STATE` to the people who tune the system |

Why: on the rig the database needed 0.12 of a laptop CPU core at 100 concurrent users, 0.9 at 500, 1.7 at 750 and 2.2 at 1,000. Microsoft's rule of thumb is about 100 Standard DTU per vCore, so 10 DTU is about one tenth of a core: too small even for 100 concurrent users, which matches what production shows today. The figure for the recommended tiers is an estimate and must be measured.

### Connection and time-outs

- Keep the pool at its default of 100 per instance; at most 81 were in use up to 1,000 users arriving gradually.
- Lower the 120-second command time-out to 30 seconds for interactive requests once PERF-1 to PERF-3 are fixed.

### Monitoring (OPS-3)

Application Insights fits this hosting and needs no extra servers. Sentry, Prometheus and Grafana are not needed at this size.

| Watch | Alert when |
| --- | --- |
| Health check | `/healthz/ready` fails for 2 minutes |
| Response time | p95 above 1 second for 5 minutes |
| Failed requests and logged exceptions | Above a small baseline. Alert on exceptions, not only HTTP 5xx (section 8.2). |
| Database | DTU or CPU above 80% for 10 minutes; storage above 80% |
| App Service | CPU above 80% or memory above 85% for 10 minutes |
| Sign-in | Failed sign-ins or lockouts well above normal |
| Backups | Long-term backup missing |

### Background work

Keep the in-process jobs; add a database application lock so that one instance runs each job, and a fixed time of day for promotion. Move bulk account creation and large imports to a queued in-process worker with a job row in the database. No external queue is needed.

---

## 15. Estimated capacity

Every figure here is tied to a measurement and to the rig described in section 10.1. None is a promise about Azure.

| Question | Answer | Basis |
| --- | --- | --- |
| Can the data model hold 50,000 students? | Yes. | 60,000 synthetic students and 1.74 million results; production holds 44,651 registrations. |
| Concurrent active users on 2 logical CPUs with an adequate database, arriving gradually | About 1,000 (244 requests per second, p95 96 ms, no failures). Saturated at 1,500. | Section 5.3 |
| Concurrent active users on 2 logical CPUs when everyone arrives within 1 to 2 minutes | Fewer than 1,000; 500 was comfortable. | Section 5.2 |
| New sign-ins per second | 4 per second was comfortable on 2 logical CPUs (sign-in p95 under 200 ms). At 16 per second both CPUs were full and sign-in took 6 to 11 seconds. | Sections 5.3 and 5.4 |
| Database needed for 1,000 concurrent users | About 2.2 laptop CPU cores with today's queries, before any work on the text searches. | Section 5.3 |
| Concurrent users on production **as it is today** (S0 database) | Unknown, and low. The database is saturated at today's load. An estimate from DTU arithmetic is well under 100. | Azure metrics; section 14 |
| 50,000 daily active users | Plausible on the recommended configuration if the peak hour stays near a few hundred concurrent users. Not demonstrated. | Section 5.1 |
| 50,000 concurrent users | No. Not with this design on any single instance, and there is no evidence for any configuration. | Section 5.1 |

---

## 16. Final production readiness verdict

**NOT READY FOR PRODUCTION** for reliably serving 50,000+ students.

The verdict rests on measured facts: a production database already at 100% of its capacity; a capacity of about 1,000 concurrent users that was measured only on a test rig, only with a gradual arrival, and never on the real hosting; single requests that take 8 to 19 seconds and up to 0.9 GB of memory each; duplicate academic records that the database does not prevent; open high-severity security findings; and a release process with no staging, no schema step and 7 days of backups.

It would move to **READY WITH CONDITIONS** when all of these are true:

1. The branch fixes are reviewed and deployed.
2. The database tier is raised and the index script has been run.
3. Existing duplicates are resolved and the unique rules are in production.
4. Backups are retained for longer and one restore has been tested.
5. Deployments go through a staging slot with a health check.
6. The first-password and two-factor decisions are made and implemented.
7. PERF-1 to PERF-3 are fixed.
8. A load test on a staging copy of the chosen hosting meets the targets at the peak the university expects, with synthetic data.

Until then the system can keep serving its present small load. The conditions above are what stand between that and the goal.

---

## 17. What was not verified

1. **The production database under load.** Only LocalDB was load-tested. Nothing is known about response times on S0 or on any other Azure tier.
2. **Production query statistics.** The audit login is denied access to Query Store and the performance views, so slow queries in production were not read.
3. **Large-table duplicate counts on production.** Measured on a local copy of production data. Account, admit-card and enrollment counts were measured on production.
4. **Security findings marked "Reviewed".** They were found by reading code and were not exploited. Only SEC-1 (before and after) and SEC-5 (after) were exercised at runtime.
5. **Production permission grants** were read for the permissions named in this report, not for all of them.
6. **Write paths under load**: exam-form submission, payment, marks entry, publishing, imports. Only batch enrollment was tested for concurrency.
7. **Long runs.** No soak test, so slow memory growth is not ruled out.
8. **External services.** SMS, email and payment gateways were never called.
9. **The browser.** Page weight was read from files, not measured in a browser.
10. **Azure front-end behaviour**: the 230-second request limit, host-header handling, whether uploaded files survive a redeployment, and where Data Protection keys are kept on this Linux plan.
11. **Backup restore.** Not attempted.
12. **PERF-1 to PERF-3 at production size.** PERF-1 and the exports were measured for one user on the synthetic database, not at production size and not with several users at once. Admit card "download all" (PERF-2) was not run.
13. **Tail response times.** p95 and p99 on the test machine differed by up to ten times between identical runs because the machine was short of memory (section 5.3). The figures from the recorded runs are the most reliable; none replaces a test on real hosting.

---

## 18. Decisions that need approval

Nothing in this list was done.

| # | Decision | Affects |
| --- | --- | --- |
| 1 | Merge and deploy branch `chore/production-readiness-audit` | Production code |
| 2 | Run the 17-index script on production | Production database (additive, reversible) |
| 3 | Change the database tier, size cap and backup retention | Production infrastructure, cost |
| 4 | Move to a dedicated Premium v3 plan with a staging slot | Production infrastructure, cost |
| 5 | Resolve duplicates (exam forms, admit cards, logins) and apply the unique-index migration | Production data: deactivation only, no deletion |
| 6 | Replace date-of-birth first passwords; enforce password change; two-factor for staff | Sign-in rules |
| 7 | Search behaviour (minimum length, exact match first) | What users find |
| 8 | Caps or required filters on exports and "download all" | What users can export at once |
| 9 | Which deletes may cascade; which reference data may only be deactivated | Academic and financial records |
| 10 | Roll-number rule: unique per schedule or not | Academic rule |
| 11 | Permissions for semester enrollment and promotion; who may edit fees | Access rules |
| 12 | Monitoring service and alert recipients | Cost, on-call |
