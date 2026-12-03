# C11 · Result lookups by registration can use an index

On results day every marksheet, admit-card and dashboard lookup scanned the whole `ExamSubjectResults` table, because the only index that starts with the registration was filtered. The index is now unfiltered and covers the columns those lookups need, and `ResultRecords` gets an index on `RegistrationNumber`. The other half of C11, the in-memory "Download All" admit cards, is not done.

## What was wrong

- `AppDbContext` declared the `ExamSubjectResults` index on `(ExamRegistrationId, ExamScheduleId, IsActive)` with `.HasFilter("[ExamScheduleId] IS NOT NULL")`. Migration `20260915103739_Perf_AddCompositeIndexes` created it and dropped the plain `IX_ExamSubjectResults_ExamRegistrationId`. From then on, the only index starting with `ExamRegistrationId` was filtered.
- SQL Server can use a filtered index only when the query's own conditions rule out the rows the filter leaves out. Marksheets, admit cards and the student dashboard look results up by registration alone, with no condition on `ExamScheduleId` (for example, `AdmitCardService` filters on `ExamRegistrationId` and `IsActive`). So SQL Server scanned the table. The audit measured it on the dev database (993,374 result rows): one student's lookup read 19,945 pages; with a schedule filter, 3.
- `ResultRecords` had no index on `RegistrationNumber`, the column a student's published results are looked up by (`StudentDashboardService.GetResultRecordsAsync`).
- The audit also found that "Download All" admit cards runs 2 to 3 queries per card and builds the whole ZIP in a `MemoryStream`. That is not changed here.

## What changed

- The `ExamSubjectResult` index keeps its key columns and its name, `IX_ExamSubjectResults_ExamRegistrationId_ExamScheduleId_IsActive`, loses the filter, and includes `SubjectOfferingId` and `TenantId` (`IncludeProperties`).
- `ResultRecord` gets an index on `RegistrationNumber` (`IX_ResultRecords_RegistrationNumber`). The column is already `nvarchar(50)`, so no column change is needed.
- This commit changes the EF model only. The migration that builds the indexes, `20261202122204_AddSettlementKeyStudentLinkAndResultIndexes`, follows in the next commit together with the schema changes of other audit items, with a hand-run SQL script beside it.
- Two new tests in `CompositeIndexTests`.

## Why this way

- **Drop the filter rather than add a second index.** The key starts with `ExamRegistrationId`, so one unfiltered index serves lookups by registration alone and by registration and schedule. This is the audit's fix, and the code comment says the index must stay unfiltered.
- **Included columns.** In the code comment's words, they "cover the subject join and the tenant filter": `ExamSubjectResult` is tenant-scoped, so EF adds the tenant filter to these queries, and the lookups join to the subject offering. Both columns are then read from the index.
- **`ExamScheduleId` stays nullable.** The audit suggested making it required, since it holds no NULLs today. This change does not. Once the filter is gone, NULLs do not affect whether the index can be used.

## How it was checked

`CompositeIndexTests` gets 2 test cases, both `[Fact]`:

- `ExamSubjectResults_RegistrationIndex_IsNotFiltered` finds the index on `(ExamRegistrationId, ExamScheduleId, IsActive)` in the EF model and asserts it has no filter. It fails if the filter comes back.
- `ResultRecords_HasIndexOnRegistrationNumber` asserts the model has an index on `ResultRecords (RegistrationNumber)`.

The existing `ExamSubjectResults_HasCompositeIndexOnRegistrationAndSchedule` still checks the key columns. The tests read the model built for the SQLite test database; they do not check the included columns, the migration, or SQL Server's query plans. No measurement on SQL Server is recorded for this change; the page-read figures above are the audit's.

At this commit the full suite has 367 tests, and all pass except the three `StudentDashboardServiceTests` cases that already failed on `develop` (the H19 commit marks them `Category=KnownFailure`).

## Deploying it

- The indexes exist only after the combined migration's script has run: `FWU.Exam.Management.Infrastructure/Data/Migrations/20261202122204_AddSettlementKeyStudentLinkAndResultIndexes.sql`, added in the next commit. Run it before the deploy. Until it runs, the app works as before, without the faster lookups.
- The script drops and rebuilds `IX_ExamSubjectResults_ExamRegistrationId_ExamScheduleId_IsActive` and creates `IX_ResultRecords_RegistrationNumber` inside one transaction. Queries on `ExamSubjectResults` (about a million rows in the audit's dev count) wait until it commits, so run it in a quiet window.
- The script starts with a check that belongs to another fix: if two grade bands in one grading scheme start at the same percentage, it stops before changing anything, so these indexes are not built either. Correct the bands under Exams > Grading Schemes and run it again. It is safe to run twice.
- After release, a lookup of one student's results should read a handful of `ExamSubjectResults` pages, not the whole table. `SET STATISTICS IO ON` on such a query shows it.

## Left open

- "Download All" admit cards (`AdmitCardsController.DownloadAll`, `AdmitCardService.GetAdmitCardsForDownloadAsync`, `Web/Helpers/AdmitCardPdfExporter.cs`) still runs 2 to 3 queries per card and builds the whole ZIP in memory. The audit's fix: require a schedule, load subjects and photos for all cards in one batched query, and stream the ZIP to a temporary file, or to Blob storage from a background job. Listed in `AUDIT-REMAINING-WORK.md` (size M).
- `ExamSubjectResults.ExamScheduleId` stays nullable.
- The index tests run on SQLite; nothing checks the SQL Server side (audit M11).
