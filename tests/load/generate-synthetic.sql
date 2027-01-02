/* Readiness audit: synthetic data for the load-test database (FwuExam_LoadTest only).
   Every person, number and mark below is generated; nothing is copied from real data.
   Sized a little above production: 60,000 students with accounts, about 290,000 exam forms,
   about 1.7 million subject results. Safe to run once; it stops if students already exist. */
SET NOCOUNT ON; SET XACT_ABORT ON; SET QUOTED_IDENTIFIER ON;
IF DB_NAME() <> N'FwuExam_LoadTest' THROW 51000, 'Run this only in FwuExam_LoadTest.', 1;
IF EXISTS (SELECT 1 FROM StudentRegistrations WHERE RegistrationNumber LIKE 'LT-%') THROW 51001, 'Synthetic students already exist.', 1;
GO

/* ---------- 1. reference data the dev seeders leave empty ---------- */
UPDATE Faculties SET TenantId = 1;
UPDATE Tenants SET TenantType = 2 WHERE Id = 2;
UPDATE SmsConfigurations SET IsActive = 0;           -- no outbound SMS from a load test
IF NOT EXISTS (SELECT 1 FROM ExamTypes)
    INSERT ExamTypes (Name, Code, IsActive) VALUES (N'Regular','1',1),(N'Partial','2',1),(N'Supplementary','3',1),(N'Chance','4',1),(N'Special Chance','5',1);
IF NOT EXISTS (SELECT 1 FROM StudentCategories) INSERT StudentCategories (StudentCategoryName, IsActive) VALUES (N'General', 1);
IF NOT EXISTS (SELECT 1 FROM SubjectTypes) INSERT SubjectTypes (Code, Name, IsDefault, IsActive) VALUES ('COMP', N'Comp', 1, 1), ('OPT1', N'OptI', 0, 1);
IF NOT EXISTS (SELECT 1 FROM Countries) INSERT Countries (CountryName, IsActive) VALUES (N'Nepal', 1);
IF NOT EXISTS (SELECT 1 FROM Boards) INSERT Boards (CountryId, BoardName, IsActive) SELECT TOP 1 Id, N'Synthetic Examinations Board', 1 FROM Countries;
INSERT CollegeFaculties (CollegeId, FacultyId, TenantId)
SELECT DISTINCT cp.CollegeId, p.FacultyId, 1 FROM CollegePrograms cp JOIN Programs p ON p.Id = cp.ProgramId
WHERE p.FacultyId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM CollegeFaculties cf WHERE cf.CollegeId = cp.CollegeId AND cf.FacultyId = p.FacultyId);
INSERT Notices (TenantId, NoticeTitle, NoticePreview, PublishedDate, NoticeContent)
SELECT 1, CONCAT(N'Synthetic notice ', v.n), N'Preview text for a generated notice.', DATEADD(day, -v.n, SYSDATETIME()), N'<p>Generated notice body for load testing.</p>'
FROM (VALUES (1),(2),(3),(4),(5),(6),(7),(8),(9),(10),(11),(12)) v(n);
PRINT 'reference data ready';
GO

/* ---------- 2. curriculum: one version per program, six subjects per semester ---------- */
INSERT CurriculumVersions (TenantId, Name, ProgramId, EffectiveAcademicYearId, IsActive)
SELECT 1, N'LT curriculum', p.Id, (SELECT MIN(Id) FROM AcademicYears WHERE TenantId = 1), 1 FROM Programs p;

;WITH k AS (SELECT v FROM (VALUES (1),(2),(3),(4),(5),(6)) x(v))
INSERT SubjectCatalogs (TenantId, SubjectCode, SubjectName, CreditHours, SubjectTypeId, IsActive)
SELECT 1, CONCAT('LT', p.Id, '-', s.Number, '0', k.v), CONCAT(N'Synthetic Subject ', p.Id, N'.', s.Number, N'.', k.v), 3, (SELECT MIN(Id) FROM SubjectTypes), 1
FROM Programs p JOIN Semesters s ON s.Number <= p.Duration CROSS JOIN k;

;WITH k AS (SELECT v FROM (VALUES (1),(2),(3),(4),(5),(6)) x(v))
INSERT SubjectOfferings (TenantId, SubjectCatalogId, ProgramId, SemesterId, CurriculumVersionId, IsActive, IsCompulsory, DisplayOrder,
    HasTheory, HasPractical, HasInternal, TheoryFullMarks, TheoryPassMarks, PracticalFullMarks, PracticalPassMarks, InternalTheoryFullMarks, InternalTheoryPassMarks)
SELECT 1, sc.Id, p.Id, s.Id, cv.Id, 1, 1, k.v, 1, CASE WHEN k.v = 6 THEN 1 ELSE 0 END, 1, 60, 27,
    CASE WHEN k.v = 6 THEN 20 ELSE 0 END, CASE WHEN k.v = 6 THEN 9 ELSE 0 END, CASE WHEN k.v = 6 THEN 20 ELSE 40 END, CASE WHEN k.v = 6 THEN 9 ELSE 18 END
FROM Programs p JOIN Semesters s ON s.Number <= p.Duration CROSS JOIN k
JOIN SubjectCatalogs sc ON sc.SubjectCode = CONCAT('LT', p.Id, '-', s.Number, '0', k.v)
JOIN CurriculumVersions cv ON cv.ProgramId = p.Id;
PRINT CONCAT('subject offerings: ', @@ROWCOUNT);
GO

/* ---------- 3. exam schedules: one regular exam per semester instance ----------
   Semester n of a cohort that started in year c runs in academic year c + (n-1)/2.
   "Now" is the second half of 2026, so even semesters of 2026 are open for forms. */
INSERT ExamSchedules (TenantId, ExamScheduleName, StartDate, EndDate, PublishedDate, StartTime, EndTime, IsActive, ExamFee, PracticalSubjectFee,
    MinElectiveSubjects, ExamScheduleCode, ProgramId, SemesterInstanceId, ExamTypeId, LevelId)
SELECT 1, LEFT(CONCAT(N'LT ', p.ShortName, N' S', s.Number, N' ', ay.AcademicYearCode, N' Regular'), 50),
    CASE WHEN ay.AcademicYearCode = '2026' AND s.Number % 2 = 0 THEN DATEADD(day, -10, CAST(GETDATE() AS date)) ELSE DATEFROMPARTS(CAST(ay.AcademicYearCode AS int), CASE WHEN s.Number % 2 = 1 THEN 3 ELSE 9 END, 1) END,
    CASE WHEN ay.AcademicYearCode = '2026' AND s.Number % 2 = 0 THEN DATEADD(day, 45, CAST(GETDATE() AS date)) ELSE DATEFROMPARTS(CAST(ay.AcademicYearCode AS int), CASE WHEN s.Number % 2 = 1 THEN 4 ELSE 10 END, 1) END,
    CASE WHEN ay.AcademicYearCode = '2026' AND s.Number % 2 = 0 THEN NULL ELSE DATEFROMPARTS(CAST(ay.AcademicYearCode AS int), CASE WHEN s.Number % 2 = 1 THEN 6 ELSE 12 END, 1) END,
    '07:00', '10:00', CASE WHEN ay.AcademicYearCode = '2026' AND s.Number % 2 = 0 THEN 1 ELSE 0 END, 1500, 200, 0,
    CONCAT('LT-', si.Id), si.ProgramId, si.Id, (SELECT Id FROM ExamTypes WHERE Name = N'Regular'), p.LevelId
FROM SemesterInstances si JOIN Semesters s ON s.Id = si.SemesterId JOIN Programs p ON p.Id = si.ProgramId JOIN AcademicYears ay ON ay.Id = si.AcademicYearId
WHERE s.Number <= p.Duration;
PRINT CONCAT('exam schedules: ', @@ROWCOUNT);
GO

/* ---------- 4. students ---------- */
DECLARE @N int = 60000;
CREATE TABLE #pairs (rn int PRIMARY KEY, CollegeId int, ProgramId int, FacultyId int, LevelId int, Duration int);
INSERT #pairs SELECT ROW_NUMBER() OVER (ORDER BY cp.CollegeId, cp.ProgramId), cp.CollegeId, cp.ProgramId, p.FacultyId, p.LevelId, p.Duration
FROM CollegePrograms cp JOIN Programs p ON p.Id = cp.ProgramId;
DECLARE @P int = (SELECT COUNT(*) FROM #pairs);

CREATE TABLE #first (id int IDENTITY(0,1) PRIMARY KEY, name nvarchar(30));
INSERT #first (name) VALUES (N'Aarav'),(N'Sita'),(N'Ram'),(N'Gita'),(N'Hari'),(N'Maya'),(N'Bikash'),(N'Sunita'),(N'Rajesh'),(N'Anita'),(N'Dipak'),(N'Sarita'),(N'Suman'),(N'Puja'),(N'Nabin'),(N'Rekha'),
 (N'Kiran'),(N'Laxmi'),(N'Prakash'),(N'Mina'),(N'Santosh'),(N'Kamala'),(N'Ramesh'),(N'Binita'),(N'Ganesh'),(N'Saraswati'),(N'Manoj'),(N'Nirmala'),(N'Roshan'),(N'Pramila'),(N'Sagar'),(N'Rita'),
 (N'Bishal'),(N'Shanti'),(N'Anil'),(N'Durga'),(N'Sunil'),(N'Parbati'),(N'Rabin'),(N'Radha');
CREATE TABLE #last (id int IDENTITY(0,1) PRIMARY KEY, name nvarchar(30));
INSERT #last (name) VALUES (N'Joshi'),(N'Bhatta'),(N'Chaudhary'),(N'Bista'),(N'Bohara'),(N'Saud'),(N'Dhami'),(N'Pant'),(N'Ojha'),(N'Rawal'),(N'Thapa'),(N'Singh'),(N'Rana'),(N'Awasthi'),(N'Khadka'),
 (N'Bhandari'),(N'Shahi'),(N'Kunwar'),(N'Air'),(N'Chand'),(N'Paneru'),(N'Lekhak'),(N'Tamang'),(N'Mahara'),(N'Negi');

CREATE TABLE #stu (i int PRIMARY KEY, CollegeId int, ProgramId int, FacultyId int, LevelId int, Duration int, Cohort int, AcademicYearId int, CurSem int,
    UserId nvarchar(450), RegNo nvarchar(30), FirstName nvarchar(30), LastName nvarchar(30), Email nvarchar(50), Dob nvarchar(10), GenderId int, LocalLevelId int,
    AdmissionId int NULL, RegistrationId int NULL, AddressId int NULL, EnrollmentId int NULL);

;WITH n AS (SELECT TOP (@N) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i FROM sys.all_objects a CROSS JOIN sys.all_objects b),
c AS (SELECT i, 1 + CAST(FLOOR(@P * POWER((i - 0.5) / @N, 2.5)) AS int) AS pairRn,
        CASE WHEN i % 8 < 4 THEN 2023 WHEN i % 8 < 6 THEN 2024 WHEN i % 8 = 6 THEN 2025 ELSE 2026 END AS Cohort FROM n)
INSERT #stu (i, CollegeId, ProgramId, FacultyId, LevelId, Duration, Cohort, AcademicYearId, CurSem, UserId, RegNo, FirstName, LastName, Email, Dob, GenderId, LocalLevelId)
SELECT c.i, p.CollegeId, p.ProgramId, p.FacultyId, p.LevelId, p.Duration, c.Cohort, ay.Id, 2 * (2026 - c.Cohort) + 2,
    LOWER(CONVERT(nvarchar(36), NEWID())), CONCAT('LT-', c.Cohort, '-', RIGHT('000000' + CAST(c.i AS varchar(10)), 6)),
    f.name, l.name, CONCAT('lt', c.i, '@loadtest.invalid'),
    CONCAT(2055 + c.i % 8, '-', RIGHT('0' + CAST(1 + c.i % 12 AS varchar(2)), 2), '-', RIGHT('0' + CAST(1 + c.i % 28 AS varchar(2)), 2)),
    1 + c.i % 2, 1 + c.i % (SELECT COUNT(*) FROM LocalLevels)
FROM c JOIN #pairs p ON p.rn = CASE WHEN c.pairRn > @P THEN @P ELSE c.pairRn END
JOIN AcademicYears ay ON ay.TenantId = 1 AND ay.AcademicYearCode = CAST(c.Cohort AS varchar(4))
JOIN #first f ON f.id = (c.i * 7) % 40 JOIN #last l ON l.id = (c.i * 11 + c.i / 40) % 25;
PRINT CONCAT('students staged: ', @@ROWCOUNT);

DECLARE @hash nvarchar(max) = (SELECT PasswordHash FROM Users WHERE UserName = 'student@fwu.edu.np');
DECLARE @studentRole nvarchar(450) = (SELECT Id FROM Roles WHERE Name = 'Student');
DECLARE @collegeRole nvarchar(450) = (SELECT Id FROM Roles WHERE Name = 'CollegeAdmin');

INSERT Users (Id, IsActive, RecentLockoutCount, FacultyId, CollegeId, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, PasswordHash,
    SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount, FullName, CreatedDate)
SELECT UserId, 1, 0, FacultyId, CollegeId, RegNo, UPPER(RegNo), Email, UPPER(Email), 1, @hash,
    UPPER(REPLACE(CONVERT(nvarchar(36), NEWID()), '-', '')), CONVERT(nvarchar(36), NEWID()), 0, 0, 1, 0, CONCAT(FirstName, N' ', LastName), SYSDATETIME()
FROM #stu;
INSERT UserRoles (UserId, RoleId) SELECT UserId, @studentRole FROM #stu;

-- one college administrator per college
INSERT Users (Id, IsActive, RecentLockoutCount, CollegeId, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, PasswordHash,
    SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount, FullName, CreatedDate)
SELECT CONCAT('lt-college-admin-', c.Id), 1, 0, c.Id, CONCAT('ltcollege', c.Id, '@loadtest.invalid'), UPPER(CONCAT('ltcollege', c.Id, '@loadtest.invalid')),
    CONCAT('ltcollege', c.Id, '@loadtest.invalid'), UPPER(CONCAT('ltcollege', c.Id, '@loadtest.invalid')), 1, @hash,
    UPPER(REPLACE(CONVERT(nvarchar(36), NEWID()), '-', '')), CONVERT(nvarchar(36), NEWID()), 0, 0, 1, 0, CONCAT(N'College Admin ', c.Id), SYSDATETIME()
FROM Colleges c;
INSERT UserRoles (UserId, RoleId) SELECT CONCAT('lt-college-admin-', Id), @collegeRole FROM Colleges;

INSERT StudentAdmissions (TenantId, ProgramsId, CollegeId, AcademicYearId, AdmissionDate, IsCompleted, IsActive, CollegeRollNumber, FirstName, LastName,
    DateOfBirthBS, GenderId, ContactNumber, Email, HasFeeExemption, AppUserId, CreatedDate)
SELECT 1, ProgramId, CollegeId, AcademicYearId, DATEFROMPARTS(Cohort, 2, 1), 1, 1, CONCAT('LTR', i), FirstName, LastName, Dob, GenderId,
    CONCAT('98', RIGHT('00000000' + CAST(i AS varchar(10)), 8)), Email, 0, UserId, SYSDATETIME() FROM #stu;
UPDATE s SET AdmissionId = a.Id FROM #stu s JOIN StudentAdmissions a ON a.CollegeRollNumber = CONCAT('LTR', s.i);

INSERT Addresses (LocalLevelId, WardNumber, FullAddress, AddressType, IsActive) SELECT LocalLevelId, 1 + i % 12, CONCAT('LT-ADDR-', i), 1, 1 FROM #stu;
UPDATE s SET AddressId = a.Id FROM #stu s JOIN Addresses a ON a.FullAddress = CONCAT('LT-ADDR-', s.i);

INSERT StudentRegistrations (TenantId, LevelId, CollegeId, FacultyId, ProgramId, RegistrationNumber, FirstName, LastName, ContactNumber, Email, DateOfBirthBS,
    GenderId, Nationality, PermanentAddressId, IsActive, StudentCategoryId, IsRegistrationNumberGenerated, StudentRegistrationIndex, AcademicYearId,
    StudentAdmissionId, HasSubmittedMigration, LocalLevelId)
SELECT 1, LevelId, CollegeId, FacultyId, ProgramId, RegNo, FirstName, LastName, CONCAT('98', RIGHT('00000000' + CAST(i AS varchar(10)), 8)), Email, Dob,
    GenderId, N'Nepali', AddressId, 1, (SELECT MIN(Id) FROM StudentCategories), 1, i, AcademicYearId, AdmissionId, 0, LocalLevelId FROM #stu;
UPDATE s SET RegistrationId = r.Id FROM #stu s JOIN StudentRegistrations r ON r.RegistrationNumber = s.RegNo;

INSERT StudentGuardians (TenantId, StudentRegistrationId, FatherName, MotherName, GuardianName, GuardianContactNumber, RelationWithStudent, CreatedDate)
SELECT 1, RegistrationId, CONCAT(N'Father ', LastName), CONCAT(N'Mother ', LastName), CONCAT(N'Guardian ', LastName), CONCAT('97', RIGHT('00000000' + CAST(i AS varchar(10)), 8)), N'Father', SYSDATETIME() FROM #stu;
INSERT StudentQualifications (TenantId, StudentRegistrationId, BoardId, PreviousLevelId, InstituteName, PassedYear, Percentage, IsHigherDegree, IsActive)
SELECT 1, RegistrationId, (SELECT MIN(Id) FROM Boards), (SELECT MIN(Id) FROM PreviousLevels), CONCAT(N'Synthetic School ', i % 500), CAST(Cohort - 1 AS varchar(4)), 50 + i % 45, 0, 1 FROM #stu;

-- current-semester enrolment (students whose programme is still running)
INSERT SemesterEnrollments (TenantId, StudentAdmissionId, SemesterInstanceId, EnrollmentStatus, EnrollmentType, PaymentStatus, EnrolledDate, TotalCredits, GradePoints, TotalFee, PaidAmount, Deficiency, ResultStatus)
SELECT 1, s.AdmissionId, si.Id, 1, 1, 1, DATEADD(day, -60, SYSDATETIME()), 0, 0, 0, 0, 0, 0
FROM #stu s JOIN Semesters sem ON sem.Number = s.CurSem
JOIN AcademicYears ay ON ay.TenantId = 1 AND ay.AcademicYearCode = '2026'
JOIN SemesterInstances si ON si.ProgramId = s.ProgramId AND si.SemesterId = sem.Id AND si.AcademicYearId = ay.Id
WHERE s.CurSem <= s.Duration;
UPDATE s SET EnrollmentId = e.Id FROM #stu s JOIN SemesterEnrollments e ON e.StudentAdmissionId = s.AdmissionId;
DECLARE @cntStu int = (SELECT COUNT(*) FROM StudentRegistrations), @cntEnr int = (SELECT COUNT(*) FROM SemesterEnrollments);
PRINT CONCAT('students: ', @cntStu, ', enrolments: ', @cntEnr);

/* ---------- 5. exam forms ---------- */
CREATE TABLE #form (i int, SemNo int, ExamScheduleId int, AcademicYearId int, IsCurrent bit, Status int, PRIMARY KEY (i, SemNo));
;WITH sem AS (SELECT Number FROM Semesters)
INSERT #form (i, SemNo, ExamScheduleId, AcademicYearId, IsCurrent, Status)
SELECT s.i, sem.Number, es.Id, si.AcademicYearId,
    CASE WHEN sem.Number = s.CurSem THEN 1 ELSE 0 END,
    CASE WHEN sem.Number < s.CurSem THEN 4 WHEN s.i % 6 = 0 THEN 4 WHEN s.i % 6 = 2 THEN 2 ELSE 1 END
FROM #stu s JOIN sem ON sem.Number <= s.Duration AND sem.Number <= s.CurSem
JOIN AcademicYears ay ON ay.TenantId = 1 AND ay.AcademicYearCode = CAST(s.Cohort + (sem.Number - 1) / 2 AS varchar(4))
JOIN SemesterInstances si ON si.ProgramId = s.ProgramId AND si.SemesterId = sem.Number AND si.AcademicYearId = ay.Id
JOIN ExamSchedules es ON es.SemesterInstanceId = si.Id
WHERE sem.Number < s.CurSem OR s.i % 2 = 0;      -- half of the current cohort has not applied yet

INSERT ExamRegistrations (TenantId, AcademicYearId, CollegeId, FeeEnclosed, RegistrationDate, Status, IsResultConfirmed, IsActive, ExamScheduleId, IsAppliedByStudent,
    ProgramsId, SymbolNumber, SemesterEnrollmentId, StudentRegistrationId, IsSupplementary, IsBack, IsWithHeld, Sgpa)
SELECT 1, f.AcademicYearId, s.CollegeId, 1500, DATEADD(day, -f.SemNo * 30, SYSDATETIME()), f.Status, CASE WHEN f.IsCurrent = 0 THEN 1 ELSE 0 END, 1, f.ExamScheduleId, 1,
    s.ProgramId, CASE WHEN f.Status = 4 THEN CAST(CAST(f.ExamScheduleId AS bigint) * 1000000 + s.i AS varchar(30)) END,
    CASE WHEN f.IsCurrent = 1 THEN s.EnrollmentId END, s.RegistrationId, 0, 0, 0,
    CASE WHEN f.IsCurrent = 0 THEN CAST(CAST(2.0 + (s.i * 13 + f.SemNo * 7) % 200 / 100.0 AS decimal(3,2)) AS varchar(10)) END
FROM #form f JOIN #stu s ON s.i = f.i;
PRINT CONCAT('exam forms: ', @@ROWCOUNT);

/* ---------- 6. subject results, in slices of 5,000 students ---------- */
DECLARE @from int = 1, @examType int = (SELECT Id FROM ExamTypes WHERE Name = N'Regular');
WHILE @from <= @N
BEGIN
    INSERT ExamSubjectResults (TenantId, ExamRegistrationId, ExamTypeId, SubjectOfferingId, ExamScheduleId, ObtainedMarksTheory, ObtainedMarksPractical,
        ObtainedMarksTheoryInternal, TheoryMarkStatus, PracticalMarkStatus, InternalMarkStatus, MarkStatus, GradeLetter, IsActive, IsTheoryRegistered,
        IsPracticalRegistered, IsSupplementary, IsSubmitted, ObtainedMarks, CreatedDate)
    SELECT 1, er.Id, @examType, so.Id, er.ExamScheduleId,
        CASE WHEN f.IsCurrent = 0 THEN 25 + x.r % 36 END,
        CASE WHEN f.IsCurrent = 0 AND so.HasPractical = 1 THEN 8 + x.r % 13 END,
        CASE WHEN f.IsCurrent = 0 THEN CAST(so.InternalTheoryFullMarks * 0.5 AS int) + x.r % CAST(so.InternalTheoryFullMarks * 0.5 AS int) END,
        0, 0, 0, 0,
        CASE WHEN f.IsCurrent = 0 THEN CASE WHEN 25 + x.r % 36 < 27 THEN 'F' WHEN x.r % 36 > 28 THEN 'A' WHEN x.r % 36 > 18 THEN 'B+' WHEN x.r % 36 > 8 THEN 'B' ELSE 'C' END END,
        1, 1, so.HasPractical, 0, CASE WHEN f.IsCurrent = 0 THEN 1 ELSE 0 END,
        CASE WHEN f.IsCurrent = 0 THEN 25 + x.r % 36 END, SYSDATETIME()
    FROM #form f JOIN #stu s ON s.i = f.i
    JOIN ExamRegistrations er ON er.StudentRegistrationId = s.RegistrationId AND er.ExamScheduleId = f.ExamScheduleId
    JOIN SubjectOfferings so ON so.ProgramId = s.ProgramId AND so.SemesterId = f.SemNo
    CROSS APPLY (SELECT ABS(CHECKSUM(NEWID())) AS r) x
    WHERE f.i BETWEEN @from AND @from + 4999;
    SET @from += 5000;
END;
DECLARE @cntRes bigint = (SELECT SUM(p.rows) FROM sys.partitions p WHERE p.object_id = OBJECT_ID('ExamSubjectResults') AND p.index_id < 2);
PRINT CONCAT('subject results: ', @cntRes);

/* ---------- 7. published results and admit cards ---------- */
INSERT ResultRecords (TenantId, AcademicYearId, LevelId, ProgramsId, ExamTypeId, CollegeId, Year, Part, RegistrationNumber, SymbolNumber, DateOfBirthBs, Sex,
    TotalObtainedMarks, Gpa, Result, StudentName, ExamScheduleId, CreatedDate)
SELECT 1, f.AcademicYearId, s.LevelId, s.ProgramId, @examType, s.CollegeId, CAST((f.SemNo + 1) / 2 AS varchar(3)), CASE WHEN f.SemNo % 2 = 1 THEN 'I' ELSE 'II' END,
    s.RegNo, er.SymbolNumber, s.Dob, CASE WHEN s.GenderId = 1 THEN 'Male' ELSE 'Female' END,
    CAST(300 + (s.i + f.SemNo * 17) % 250 AS varchar(5)), er.Sgpa, CASE WHEN (s.i + f.SemNo) % 5 = 0 THEN 'Fail' ELSE 'Pass' END,
    CONCAT(s.FirstName, N' ', s.LastName), f.ExamScheduleId, SYSDATETIME()
FROM #form f JOIN #stu s ON s.i = f.i
JOIN ExamRegistrations er ON er.StudentRegistrationId = s.RegistrationId AND er.ExamScheduleId = f.ExamScheduleId
WHERE f.IsCurrent = 0;
PRINT CONCAT('result records: ', @@ROWCOUNT);

INSERT HallTickets (TenantId, ExamRegistrationId, ExamScheduleId, StudentRegistrationId, HallTicketNumber, ExamRollNo, RegistrationNumber, GeneratedDate, IsDownloaded, IsActive)
SELECT 1, er.Id, er.ExamScheduleId, s.RegistrationId, CONCAT('HT', er.Id), er.SymbolNumber, s.RegNo, SYSDATETIME(), 0, 1
FROM #form f JOIN #stu s ON s.i = f.i
JOIN ExamRegistrations er ON er.StudentRegistrationId = s.RegistrationId AND er.ExamScheduleId = f.ExamScheduleId
WHERE f.IsCurrent = 1 AND f.Status = 4;
PRINT CONCAT('admit cards: ', @@ROWCOUNT);
GO

EXEC sp_updatestats;
GO
SELECT t.name AS tbl, SUM(p.rows) AS row_count FROM sys.tables t JOIN sys.partitions p ON p.object_id = t.object_id AND p.index_id < 2
WHERE t.name IN ('Users','StudentRegistrations','StudentAdmissions','StudentGuardians','StudentQualifications','Addresses','SemesterEnrollments','ExamSchedules',
                 'ExamRegistrations','ExamSubjectResults','ResultRecords','HallTickets','SubjectOfferings','SubjectCatalogs','Colleges','Programs')
GROUP BY t.name ORDER BY row_count DESC;

GO

