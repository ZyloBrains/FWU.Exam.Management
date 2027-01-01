# Load tests

k6 tests for the web app. They run against a **synthetic** database on the developer's own
machine. Never point them at production or at a copy of real student data.

Part of the production readiness audit of January 2027. Every load figure in
[PRODUCTION_READINESS_REPORT.md](../../PRODUCTION_READINESS_REPORT.md) was produced with this kit.

## What is here

| File | Purpose |
| --- | --- |
| `generate-synthetic.sql` | Fills an empty `FwuExam_LoadTest` database with generated data: 60,000 students with accounts, about 290,000 exam forms, about 1.7 million subject results. It refuses to run in any other database. |
| `more-staff.sql` | Adds the staff accounts the tests sign in with: 10 super admins and 5 college admins for each college. |
| `app.ps1` | Starts or stops a published build of the app against that database, optionally limited to a number of CPU cores. |
| `run-load.ps1` | Runs one test and records CPU, memory and database connections of the app and SQL Server while it runs. |
| `fwu-load.js` | The workload: mixed browsing (default) or a sign-in storm. |
| `duplicate-enrollment.js` | Several staff sessions submit the same enrollment at the same instant. |
| `memory-signals.sql`, `tail-by-memory-signal.py` | Check whether the test machine, not the app, caused a slow tail (see "Check the test machine"). |

Results are written to `.work/results/` (ignored by git).

## One-time setup

1. Install [k6](https://k6.io/) and make sure `sqlcmd` works from PowerShell.
2. Create the database and its schema. Set the connection string to
   `Server=(localdb)\MSSQLLocalDB;Database=FwuExam_LoadTest;Trusted_Connection=True;TrustServerCertificate=True`
   and start the app once in the `Development` environment so that migrations and the
   development seeders run, then stop it.
3. Generate the data (about ten minutes):

   ```powershell
   sqlcmd -S "(localdb)\MSSQLLocalDB" -d FwuExam_LoadTest -b -i tests\load\generate-synthetic.sql
   sqlcmd -S "(localdb)\MSSQLLocalDB" -d FwuExam_LoadTest -b -i tests\load\more-staff.sql
   ```

4. Every synthetic account uses the development seed password. Put it in an environment
   variable for the session; do not write it into a file in the repository:

   ```powershell
   $env:LT_PASSWORD = '<development seed password>'
   ```

## Running

```powershell
dotnet publish FWU.Exam.Management.Web -c Release -o tests\load\.work\publish
tests\load\app.ps1 start tests\load\.work\publish -Cores 2      # 2 cores, similar to a small cloud plan

tests\load\run-load.ps1 -Label A-100  -Vus 100  -Ramp 45s -Hold 2m
tests\load\run-load.ps1 -Label B-500  -Vus 500  -Ramp 60s -Hold 2m
tests\load\run-load.ps1 -Label C-1000 -Vus 1000 -Ramp 90s -Hold 2m
tests\load\run-load.ps1 -Label login-20 -Mode login -Rate 20 -Hold 90s   # 20 new sign-ins per second

tests\load\app.ps1 stop
```

`app.ps1` starts the app in an environment named `LoadTest`. That is deliberate: it is not
`Development` (so production cookie and error settings apply) and not `Production` (so
`appsettings.Production.json`, which names the real database, is never loaded). Outbound
calls to the SMS, email and payment services are pointed at a closed local port.

## What "N concurrent users" means here

N signed-in people who each open a page every 2 to 6 seconds, so about N / 4 requests per
second. Ninety percent are students; ten percent are staff, capped at 100 staff. A student
signs in once and then moves between dashboard, exam forms, marksheet, admit cards,
notices, subjects, profile and payment history. Staff use the dashboard, paged student
list and search, exam forms, admissions, results, exam schedules, programs, subjects,
academic years, semesters, admit cards and a CSV export. Exam-office users also open the
college list; college admins are not allowed to, so the script does not send them there.

Every request is tagged `phase: ramp` or `phase: hold`. The summary prints a `hold ms:` line
with the percentiles after every user has arrived, so a slow ramp can be separated from the
steady state.

The mixed workload only reads. The write path is covered by `duplicate-enrollment.js`.

## Duplicate enrollment under concurrency

Pick a semester instance and some admissions that are not enrolled in it, then:

```powershell
k6 run --insecure-skip-tls-verify -e LT_PASSWORD=$env:LT_PASSWORD -e SEMESTER_INSTANCE=<id> -e ADMISSIONS=<id,id,...> -e USERS=10 tests\load\duplicate-enrollment.js
```

Count the duplicates afterwards:

```sql
SELECT COUNT(*) AS duplicate_pairs
FROM (SELECT StudentAdmissionId, SemesterInstanceId
      FROM SemesterEnrollments
      GROUP BY StudentAdmissionId, SemesterInstanceId
      HAVING COUNT(*) > 1) d;
```

## Reading the results

- `<label>.txt`: requests per second, failure rate, p50 / p95 / p99, sign-in success. The
  `hold ms:` line covers only the time after every user has arrived.
- `<label>.pages.txt`: the same percentiles for each page.
- `<label>.proc.txt`: average CPU cores used by the app and by SQL Server, peak memory,
  peak database connections and peak statements running at once.

A k6 exit code of 99 means a threshold was missed (p95 above 500 ms or more than 1%
failures). It does not mean the script failed.

## Check the test machine

On 1 January 2027 the same 750-user run gave a p95 of 723 ms once and 78 ms the next time.
The difference was the laptop, not the app: its memory was almost fully committed by other
programs, Windows told SQL Server that memory was low about once a minute, and LocalDB emptied
its query-plan cache each time. Every page then stalled for a few seconds while queries were
compiled again. Medians were unaffected; p95 and p99 were not.

Before trusting a tail figure:

1. Close what you can, and look at the committed memory in Task Manager.
2. Add `-Csv` to `run-load.ps1`. It records every request and saves the engine's memory
   notifications.
3. Read them together:

   ```powershell
   python tests\load\tail-by-memory-signal.py tests\load\.work\results\<label>.requests.csv tests\load\.work\results\<label>.memnotify.csv
   ```

   It prints how many low-memory signals fell in the hold phase, the percentiles by seconds
   since the last signal, and the percentiles with the seconds after each signal left out.

## Limits of these numbers

LocalDB on a developer machine has no throughput cap. The production database tier does
(its capacity is sold in DTUs), so these runs measure the application and the query plans,
not the production database's ceiling. Repeat the tests against a staging copy of the real
hosting plan, filled with synthetic data, before relying on any capacity figure.
