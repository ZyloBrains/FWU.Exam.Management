/*
    Readiness audit (DATA-1, DATA-5, DATA-7). Run by hand; the application and the deploy
    workflow never run it.

    Purpose:  Read-only checks to run before adding the unique indexes and constraints
              described in PRODUCTION_READINESS_REPORT.md (sections 4 and 13).
              It answers two questions for every rule the application relies on:
                1. Is the rule already broken by existing rows (duplicates, orphans)?
                2. Is the index that should enforce it present?

    Data:     SELECT only. Nothing is inserted, updated or deleted. Section A returns
              counts only. Section B lists the offending keys (registration numbers,
              login names) so the office can decide which row to keep; run it only when
              section A shows a non-zero count.

    Cost:     Sections A1-A3 read small tables. A4 reads ExamRegistrations and
              ExamSubjectResults in full (about 1.7 million rows on 1 January 2027):
              run it in a quiet hour on the production tier, or on a restored copy.

    Result on production, 1 January 2027 (A1-A3 only; A4 was run on a copy restored on
    18 December 2026):
        Users.NormalizedUserName        21 duplicate groups (42 active student accounts)
        Users.Email                      9 duplicate groups
        StudentRegistrations.Email       1 duplicate group
        HallTickets per exam form       59 forms with two active admit cards (one schedule)
        everything else in A1-A3         0
*/
SET NOCOUNT ON;
SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;

---------------------------------------------------------------------------------------
-- A1. Which enforcing indexes exist?
---------------------------------------------------------------------------------------
SELECT t.name AS TableName, i.name AS IndexName, i.is_unique AS IsUnique, ISNULL(i.filter_definition, N'') AS Filter
FROM sys.indexes i
JOIN sys.tables t ON t.object_id = i.object_id
WHERE i.is_primary_key = 0 AND i.type = 2
  AND ((t.name = N'Users' AND i.name IN (N'UserNameIndex', N'EmailIndex', N'IX_Users_Email', N'IX_Perf_Users_NormalizedUserName', N'IX_Perf_Users_NormalizedEmail'))
       OR i.name LIKE N'UX[_]%'
       OR (t.name = N'StudentRegistrations' AND i.is_unique = 1)
       OR (t.name IN (N'Roles', N'Permissions', N'Programs', N'ExamSchedules', N'GradingSchemePrograms', N'CollegePrograms') AND i.is_unique = 1))
ORDER BY t.name, i.name;

---------------------------------------------------------------------------------------
-- A2. Accounts: one account per login name and per email
---------------------------------------------------------------------------------------
SELECT N'Users.NormalizedUserName' AS Rule_, COUNT(*) AS DuplicateGroups, ISNULL(SUM(n - 1), 0) AS ExtraRows
FROM (SELECT COUNT(*) AS n FROM dbo.Users GROUP BY NormalizedUserName HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'Users.Email', COUNT(*), ISNULL(SUM(n - 1), 0)
FROM (SELECT COUNT(*) AS n FROM dbo.Users WHERE Email IS NOT NULL GROUP BY Email HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'Users: normalized name out of step with the name', COUNT(*), 0
FROM dbo.Users WHERE NormalizedUserName IS NULL OR NormalizedUserName <> UPPER(UserName)
UNION ALL
SELECT N'Users: normalized email out of step with the email', COUNT(*), 0
FROM dbo.Users WHERE Email IS NOT NULL AND (NormalizedEmail IS NULL OR NormalizedEmail <> UPPER(Email));

---------------------------------------------------------------------------------------
-- A3. Reference data and small tables
---------------------------------------------------------------------------------------
SELECT N'StudentRegistrations.Email' AS Rule_, COUNT(*) AS DuplicateGroups, ISNULL(SUM(n - 1), 0) AS ExtraRows
FROM (SELECT COUNT(*) AS n FROM dbo.StudentRegistrations WHERE Email IS NOT NULL GROUP BY Email HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'HallTickets: one active admit card per exam form', COUNT(*), ISNULL(SUM(n - 1), 0)
FROM (SELECT COUNT(*) AS n FROM dbo.HallTickets WHERE IsActive = 1 GROUP BY ExamRegistrationId HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'SemesterEnrollments: one per admission and semester instance', COUNT(*), ISNULL(SUM(n - 1), 0)
FROM (SELECT COUNT(*) AS n FROM dbo.SemesterEnrollments GROUP BY StudentAdmissionId, SemesterInstanceId HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'CollegePrograms: one row per college and program', COUNT(*), ISNULL(SUM(n - 1), 0)
FROM (SELECT COUNT(*) AS n FROM dbo.CollegePrograms GROUP BY CollegeId, ProgramId HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'ExamSchedules: code per office', COUNT(*), ISNULL(SUM(n - 1), 0)
FROM (SELECT COUNT(*) AS n FROM dbo.ExamSchedules WHERE ExamScheduleCode IS NOT NULL GROUP BY TenantId, ExamScheduleCode HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'Programs.ProgramCode', COUNT(*), ISNULL(SUM(n - 1), 0)
FROM (SELECT COUNT(*) AS n FROM dbo.Programs GROUP BY ProgramCode HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'Roles.NormalizedName', COUNT(*), ISNULL(SUM(n - 1), 0)
FROM (SELECT COUNT(*) AS n FROM dbo.Roles GROUP BY NormalizedName HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'Permissions.Name', COUNT(*), ISNULL(SUM(n - 1), 0)
FROM (SELECT COUNT(*) AS n FROM dbo.Permissions GROUP BY Name HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'StudentAdmissions: college roll number per college and program', COUNT(*), ISNULL(SUM(n - 1), 0)
FROM (SELECT COUNT(*) AS n FROM dbo.StudentAdmissions WHERE CollegeRollNumber IS NOT NULL AND CollegeRollNumber <> N''
      GROUP BY CollegeId, ProgramsId, CollegeRollNumber HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'StudentAdmissions nobody points at', COUNT(*), 0
FROM dbo.StudentAdmissions a WHERE NOT EXISTS (SELECT 1 FROM dbo.StudentRegistrations r WHERE r.StudentAdmissionId = a.Id)
UNION ALL
SELECT N'PaymentRequestLogs.InvoiceNumber', COUNT(*), ISNULL(SUM(n - 1), 0)
FROM (SELECT COUNT(*) AS n FROM dbo.PaymentRequestLogs WHERE InvoiceNumber IS NOT NULL GROUP BY InvoiceNumber HAVING COUNT(*) > 1) d;

---------------------------------------------------------------------------------------
-- A4. Large tables (quiet hour, or a restored copy)
---------------------------------------------------------------------------------------
SELECT N'ExamRegistrations: one active form per student and schedule' AS Rule_, COUNT(*) AS DuplicateGroups, ISNULL(SUM(n - 1), 0) AS ExtraRows
FROM (SELECT COUNT(*) AS n FROM dbo.ExamRegistrations WHERE IsActive = 1 AND StudentRegistrationId IS NOT NULL
      GROUP BY StudentRegistrationId, ExamScheduleId HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'ExamSubjectResults: one active result per form and subject', COUNT(*), ISNULL(SUM(n - 1), 0)
FROM (SELECT COUNT(*) AS n FROM dbo.ExamSubjectResults WHERE IsActive = 1 GROUP BY ExamRegistrationId, SubjectOfferingId HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'ExamRegistrations: exam roll number per schedule', COUNT(*), ISNULL(SUM(n - 1), 0)
FROM (SELECT COUNT(*) AS n FROM dbo.ExamRegistrations WHERE IsActive = 1 AND ExamRollNumber IS NOT NULL AND ExamRollNumber <> N''
      GROUP BY ExamScheduleId, ExamRollNumber HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'ResultRecords: one per schedule, college and registration number', COUNT(*), ISNULL(SUM(n - 1), 0)
FROM (SELECT COUNT(*) AS n FROM dbo.ResultRecords WHERE ExamScheduleId IS NOT NULL AND RegistrationNumber IS NOT NULL
      GROUP BY ExamScheduleId, CollegeId, RegistrationNumber HAVING COUNT(*) > 1) d
UNION ALL
SELECT N'Active exam forms with no student link', COUNT(*), 0
FROM dbo.ExamRegistrations WHERE IsActive = 1 AND StudentRegistrationId IS NULL
UNION ALL
SELECT N'Subject results whose schedule differs from their form', COUNT(*), 0
FROM dbo.ExamSubjectResults r JOIN dbo.ExamRegistrations e ON e.Id = r.ExamRegistrationId
WHERE r.ExamScheduleId IS NOT NULL AND r.ExamScheduleId <> e.ExamScheduleId
UNION ALL
SELECT N'Result records matching no student registration number', COUNT(*), 0
FROM dbo.ResultRecords rr
WHERE rr.RegistrationNumber IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM dbo.StudentRegistrations s WHERE s.RegistrationNumber = rr.RegistrationNumber);

---------------------------------------------------------------------------------------
-- B. Detail, for the clean-up decision. Uncomment what section A flags.
--    These return login names and registration numbers: treat the output as personal data.
---------------------------------------------------------------------------------------
/*
-- B1. The two accounts behind each duplicated login name. "LinkedAdmissions" shows which
--     one the student's admission points at; the other one is the candidate to retire.
SELECT u.NormalizedUserName, u.Id, u.IsActive, u.Email, u.CreatedDate,
       (SELECT COUNT(*) FROM dbo.StudentAdmissions a WHERE a.AppUserId = u.Id) AS LinkedAdmissions
FROM dbo.Users u
WHERE u.NormalizedUserName IN (SELECT NormalizedUserName FROM dbo.Users GROUP BY NormalizedUserName HAVING COUNT(*) > 1)
ORDER BY u.NormalizedUserName, LinkedAdmissions DESC;

-- B2. Exam forms with two active admit cards
SELECT h.ExamScheduleId, h.ExamRegistrationId, h.Id AS HallTicketId, h.IsDownloaded
FROM dbo.HallTickets h
WHERE h.IsActive = 1
  AND h.ExamRegistrationId IN (SELECT ExamRegistrationId FROM dbo.HallTickets WHERE IsActive = 1 GROUP BY ExamRegistrationId HAVING COUNT(*) > 1)
ORDER BY h.ExamRegistrationId, h.Id;
*/
