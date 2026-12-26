-- FWUEMIS import: the reconciliation report. Read-only. Compares the legacy.* staging tables
-- with the application tables: row counts, fill rates of the student columns, orphan checks and
-- a deterministic sample of students shown side by side. Run before and after every import
-- phase; Run-Reconciliation.ps1 writes the result sets to Plan/import-runs/ as Markdown.
-- A one-column result set named __section is a heading for the result set that follows.
SET NOCOUNT ON;

------------------------------------------------------------------------------------------------
SELECT N'Row counts' AS __section;
SELECT N'StudentRegistration' AS Entity, (SELECT COUNT(*) FROM legacy.StudentRegistration) AS Legacy, (SELECT COUNT(*) FROM StudentRegistrations) AS New,
       (SELECT COUNT(*) FROM StudentRegistrations) - (SELECT COUNT(*) FROM legacy.StudentRegistration) AS Difference
UNION ALL SELECT N'StudentAdmission', (SELECT COUNT(*) FROM legacy.StudentAdmission), (SELECT COUNT(*) FROM StudentAdmissions), (SELECT COUNT(*) FROM StudentAdmissions) - (SELECT COUNT(*) FROM legacy.StudentAdmission)
UNION ALL SELECT N'StudentQualification', (SELECT COUNT(*) FROM legacy.StudentQualification), (SELECT COUNT(*) FROM StudentQualifications), (SELECT COUNT(*) FROM StudentQualifications) - (SELECT COUNT(*) FROM legacy.StudentQualification)
UNION ALL SELECT N'StudentGuardian (father/mother names)', (SELECT COUNT(*) FROM legacy.StudentRegistration WHERE NULLIF(LTRIM(RTRIM(FatherName)), '') IS NOT NULL OR NULLIF(LTRIM(RTRIM(MotherName)), '') IS NOT NULL), (SELECT COUNT(*) FROM StudentGuardians), NULL
UNION ALL SELECT N'ExamRegistration (exam form)', (SELECT COUNT(*) FROM legacy.ExamRegistration), (SELECT COUNT(*) FROM ExamRegistrations), (SELECT COUNT(*) FROM ExamRegistrations) - (SELECT COUNT(*) FROM legacy.ExamRegistration)
UNION ALL SELECT N'ExamSubjectAndMarksRegistration (subject marks)', (SELECT COUNT(*) FROM legacy.ExamSubjectAndMarksRegistration), (SELECT COUNT(*) FROM ExamSubjectResults), (SELECT COUNT(*) FROM ExamSubjectResults) - (SELECT COUNT(*) FROM legacy.ExamSubjectAndMarksRegistration)
UNION ALL SELECT N'ExamSchedule', (SELECT COUNT(*) FROM legacy.ExamSchedule), (SELECT COUNT(*) FROM ExamSchedules), NULL
UNION ALL SELECT N'PrintedDocument / IssuedDocument', (SELECT COUNT(*) FROM legacy.PrintedDocument), (SELECT COUNT(*) FROM IssuedDocuments), (SELECT COUNT(*) FROM IssuedDocuments) - (SELECT COUNT(*) FROM legacy.PrintedDocument)
UNION ALL SELECT N'GraceListDetail (convocation graduates)', (SELECT COUNT(*) FROM legacy.GraceListDetail), 0, NULL
UNION ALL SELECT N'ResultRecords (published results, new only)', NULL, (SELECT COUNT(*) FROM ResultRecords), NULL;

------------------------------------------------------------------------------------------------
SELECT N'Student columns: fill rates (legacy students with a value vs new students with a value)' AS __section;
SELECT N'Father name' AS Field,
       (SELECT COUNT(*) FROM legacy.StudentRegistration WHERE NULLIF(LTRIM(RTRIM(FatherName)), '') IS NOT NULL) AS Legacy,
       (SELECT COUNT(DISTINCT StudentRegistrationId) FROM StudentGuardians WHERE NULLIF(LTRIM(RTRIM(FatherName)), '') IS NOT NULL) AS New
UNION ALL SELECT N'Mother name', (SELECT COUNT(*) FROM legacy.StudentRegistration WHERE NULLIF(LTRIM(RTRIM(MotherName)), '') IS NOT NULL), (SELECT COUNT(DISTINCT StudentRegistrationId) FROM StudentGuardians WHERE NULLIF(LTRIM(RTRIM(MotherName)), '') IS NOT NULL)
UNION ALL SELECT N'Permanent address (district or text)', (SELECT COUNT(*) FROM legacy.StudentRegistration WHERE DistrictID IS NOT NULL OR NULLIF(LTRIM(RTRIM(FullAddress)), '') IS NOT NULL), (SELECT COUNT(*) FROM StudentRegistrations WHERE PermanentAddressId IS NOT NULL)
UNION ALL SELECT N'Nepali name', (SELECT COUNT(*) FROM legacy.StudentRegistration WHERE NULLIF(LTRIM(RTRIM(FullNameNepali)), '') IS NOT NULL), (SELECT COUNT(*) FROM StudentRegistrations WHERE NULLIF(LTRIM(RTRIM(NepaliName)), '') IS NOT NULL)
UNION ALL SELECT N'Ethnic group', (SELECT COUNT(*) FROM legacy.StudentRegistration WHERE EthnicGroupID IS NOT NULL), (SELECT COUNT(*) FROM StudentRegistrations WHERE EthnicityId IS NOT NULL)
UNION ALL SELECT N'Contact number', (SELECT COUNT(*) FROM legacy.StudentRegistration WHERE NULLIF(LTRIM(RTRIM(ContactNo)), '') IS NOT NULL), (SELECT COUNT(*) FROM StudentRegistrations WHERE NULLIF(LTRIM(RTRIM(ContactNumber)), '') IS NOT NULL)
UNION ALL SELECT N'Email', (SELECT COUNT(*) FROM legacy.StudentRegistration WHERE NULLIF(LTRIM(RTRIM(Email)), '') IS NOT NULL), (SELECT COUNT(*) FROM StudentRegistrations WHERE NULLIF(LTRIM(RTRIM(Email)), '') IS NOT NULL)
UNION ALL SELECT N'SLC/SEE qualification', (SELECT COUNT(*) FROM legacy.StudentRegistration WHERE NULLIF(LTRIM(RTRIM(SLCBoard)), '') IS NOT NULL OR SLCPassedYear IS NOT NULL), (SELECT COUNT(DISTINCT StudentRegistrationId) FROM StudentQualifications WHERE PreviousLevelId = 1)
UNION ALL SELECT N'+2 qualification', (SELECT COUNT(*) FROM legacy.StudentRegistration WHERE NULLIF(LTRIM(RTRIM(HSSBoard)), '') IS NOT NULL OR HSSPassedYear IS NOT NULL), (SELECT COUNT(DISTINCT StudentRegistrationId) FROM StudentQualifications WHERE PreviousLevelId = 2)
UNION ALL SELECT N'Bachelor qualification', (SELECT COUNT(*) FROM legacy.StudentRegistration WHERE NULLIF(LTRIM(RTRIM(BachelorBoard)), '') IS NOT NULL OR BachelorPassedYear IS NOT NULL), (SELECT COUNT(DISTINCT StudentRegistrationId) FROM StudentQualifications WHERE PreviousLevelId = 3)
UNION ALL SELECT N'Master qualification', (SELECT COUNT(*) FROM legacy.StudentRegistration WHERE NULLIF(LTRIM(RTRIM(MasterBoard)), '') IS NOT NULL OR NULLIF(LTRIM(RTRIM(MasterPassedYear)), '') IS NOT NULL), (SELECT COUNT(DISTINCT StudentRegistrationId) FROM StudentQualifications WHERE PreviousLevelId = 4)
UNION ALL SELECT N'Thesis title (admissions)', (SELECT COUNT(*) FROM legacy.StudentAdmission WHERE NULLIF(LTRIM(RTRIM(ThesisTitle)), '') IS NOT NULL), NULL
UNION ALL SELECT N'Program group (admissions)', (SELECT COUNT(*) FROM legacy.StudentAdmission WHERE ProgramGroupID IS NOT NULL), NULL
UNION ALL SELECT N'Submitted migration (legacy flag)', (SELECT COUNT(*) FROM legacy.StudentRegistration WHERE HasSubmittedMigration = 1), NULL;

------------------------------------------------------------------------------------------------
SELECT N'Students, admissions and forms not yet carried over' AS __section;
SELECT N'Legacy active registrations with no new registration of the same id' AS Check_, COUNT(*) AS Rows
FROM legacy.StudentRegistration l WHERE l.IsActive = 1 AND NOT EXISTS (SELECT 1 FROM StudentRegistrations n WHERE n.Id = l.StudentRegistrationID)
UNION ALL SELECT N'Legacy registrations whose registration number is not in the new table', COUNT(*)
FROM legacy.StudentRegistration l WHERE NOT EXISTS (SELECT 1 FROM StudentRegistrations n WHERE n.RegistrationNumber = l.RegistrationNo)
UNION ALL SELECT N'Legacy active admissions not in the admission map', COUNT(*)
FROM legacy.StudentAdmission l WHERE l.IsActive = 1 AND NOT EXISTS (SELECT 1 FROM legacy.StudentAdmissionMap m WHERE m.LegacyId = l.StudentAdmissionID)
UNION ALL SELECT N'Legacy students with more than one admission', COUNT(*)
FROM (SELECT StudentRegistrationID FROM legacy.StudentAdmission GROUP BY StudentRegistrationID HAVING COUNT(*) > 1) x
UNION ALL SELECT N'Legacy active qualifications with no new row of the same id', COUNT(*)
FROM legacy.StudentQualification l WHERE l.IsActive = 1 AND NOT EXISTS (SELECT 1 FROM StudentQualifications n WHERE n.Id = l.StudentQualificationID)
UNION ALL SELECT N'Legacy active exam forms not in the exam form map', COUNT(*)
FROM legacy.ExamRegistration l WHERE l.IsActive = 1 AND NOT EXISTS (SELECT 1 FROM legacy.ExamRegistrationMap m WHERE m.LegacyId = l.ExamRegistrationID)
UNION ALL SELECT N'Legacy subject marks rows not in the marks map', COUNT(*)
FROM legacy.ExamSubjectAndMarksRegistration l WHERE l.IsActive = 1 AND NOT EXISTS (SELECT 1 FROM legacy.MarksMap m WHERE m.LegacyId = l.ExamSubjectAndMarksRegistrationID)
UNION ALL SELECT N'Legacy printed documents not in the document map', COUNT(*)
FROM legacy.PrintedDocument l WHERE NOT EXISTS (SELECT 1 FROM legacy.PrintedDocumentMap m WHERE m.LegacyId = l.PrintedDocumentID);

------------------------------------------------------------------------------------------------
SELECT N'Orphans and missing links in the application tables' AS __section;
SELECT N'Student registrations without a program' AS Check_, COUNT(*) AS Rows FROM StudentRegistrations WHERE ProgramId IS NULL
UNION ALL SELECT N'Student registrations without a linked admission', COUNT(*) FROM StudentRegistrations WHERE StudentAdmissionId IS NULL
UNION ALL SELECT N'Admissions not linked from any registration', COUNT(*) FROM StudentAdmissions a WHERE NOT EXISTS (SELECT 1 FROM StudentRegistrations r WHERE r.StudentAdmissionId = a.Id)
UNION ALL SELECT N'Exam forms without a student (StudentRegistrationId null)', COUNT(*) FROM ExamRegistrations WHERE StudentRegistrationId IS NULL AND IsActive = 1
UNION ALL SELECT N'Exam forms without a semester enrollment', COUNT(*) FROM ExamRegistrations WHERE SemesterEnrollmentId IS NULL AND IsActive = 1
UNION ALL SELECT N'Exam forms with neither symbol nor roll number', COUNT(*) FROM ExamRegistrations WHERE SymbolNumber IS NULL AND ExamRollNumber IS NULL AND IsActive = 1
UNION ALL SELECT N'Exam forms whose symbol is only in ExamRollNumber', COUNT(*) FROM ExamRegistrations WHERE SymbolNumber IS NULL AND ExamRollNumber IS NOT NULL AND IsActive = 1
UNION ALL SELECT N'Subject results whose exam form is missing', COUNT(*) FROM ExamSubjectResults r WHERE NOT EXISTS (SELECT 1 FROM ExamRegistrations e WHERE e.Id = r.ExamRegistrationId)
UNION ALL SELECT N'Subject results whose offering is missing', COUNT(*) FROM ExamSubjectResults r WHERE NOT EXISTS (SELECT 1 FROM SubjectOfferings o WHERE o.Id = r.SubjectOfferingId)
UNION ALL SELECT N'Qualifications whose student is missing', COUNT(*) FROM StudentQualifications q WHERE NOT EXISTS (SELECT 1 FROM StudentRegistrations r WHERE r.Id = q.StudentRegistrationId)
UNION ALL SELECT N'Guardians whose student is missing', COUNT(*) FROM StudentGuardians g WHERE NOT EXISTS (SELECT 1 FROM StudentRegistrations r WHERE r.Id = g.StudentRegistrationId)
UNION ALL SELECT N'Addresses referenced by no student', COUNT(*) FROM Addresses a WHERE NOT EXISTS (SELECT 1 FROM StudentRegistrations r WHERE r.PermanentAddressId = a.Id OR r.CurrentAddressId = a.Id);

------------------------------------------------------------------------------------------------
SELECT N'Sample students: legacy (L) beside new (N). Picked deterministically: first registration number per faculty, per level, the yearly BBS (L004), a student with two admissions, one with a Migration certificate, one with a Transcript, then the first of each college until 25.' AS __section;
;WITH legacyStudent AS (
    SELECT sr.StudentRegistrationID AS Id, sr.RegistrationNo, sr.FacultyID, sr.LevelID, sr.CollegeID,
           LTRIM(RTRIM(sr.FirstName + ' ' + ISNULL(sr.MiddleName + ' ', '') + sr.LastName)) AS Name
    FROM legacy.StudentRegistration sr
),
picks AS (
    SELECT Id, N'faculty ' + CAST(FacultyID AS nvarchar(10)) AS Why, 1 AS Prio FROM (SELECT Id, FacultyID, ROW_NUMBER() OVER (PARTITION BY FacultyID ORDER BY RegistrationNo) rn FROM legacyStudent) x WHERE rn = 1
    UNION ALL SELECT Id, N'level ' + CAST(LevelID AS nvarchar(10)), 2 FROM (SELECT Id, LevelID, ROW_NUMBER() OVER (PARTITION BY LevelID ORDER BY RegistrationNo) rn FROM legacyStudent) x WHERE rn = 1
    UNION ALL SELECT TOP 1 ls.Id, N'yearly program L004', 3 FROM legacyStudent ls JOIN legacy.StudentAdmission sa ON sa.StudentRegistrationID = ls.Id JOIN legacy.Program p ON p.ProgramID = sa.ProgramID WHERE p.ProgramCode = N'L004' ORDER BY ls.RegistrationNo
    UNION ALL SELECT TOP 1 ls.Id, N'two legacy admissions', 3 FROM legacyStudent ls WHERE (SELECT COUNT(*) FROM legacy.StudentAdmission sa WHERE sa.StudentRegistrationID = ls.Id) > 1 ORDER BY ls.RegistrationNo
    UNION ALL SELECT TOP 1 ls.Id, N'migration certificate', 3 FROM legacyStudent ls JOIN legacy.StudentAdmission sa ON sa.StudentRegistrationID = ls.Id JOIN legacy.PrintedDocument pd ON pd.StudentAdmissionID = sa.StudentAdmissionID AND pd.DocumentTypeName = N'Migration' ORDER BY ls.RegistrationNo
    UNION ALL SELECT TOP 1 ls.Id, N'transcript', 3 FROM legacyStudent ls JOIN legacy.StudentAdmission sa ON sa.StudentRegistrationID = ls.Id JOIN legacy.PrintedDocument pd ON pd.StudentAdmissionID = sa.StudentAdmissionID AND pd.DocumentTypeName = N'Transcript' ORDER BY ls.RegistrationNo
    UNION ALL SELECT Id, N'college ' + CAST(CollegeID AS nvarchar(10)), 4 FROM (SELECT Id, CollegeID, ROW_NUMBER() OVER (PARTITION BY CollegeID ORDER BY RegistrationNo) rn FROM legacyStudent) x WHERE rn = 1
),
chosen AS (
    SELECT TOP 25 Id, MIN(Why) AS Why, MIN(Prio) AS Prio FROM picks GROUP BY Id ORDER BY MIN(Prio), MIN(Why)
)
SELECT c.Why AS PickedFor,
       ls.RegistrationNo,
       ls.Name AS L_Name,
       n.FirstName + ' ' + ISNULL(n.MiddleName + ' ', '') + n.LastName AS N_Name,
       (SELECT TOP 1 p.ProgramCode FROM legacy.StudentAdmission sa JOIN legacy.Program p ON p.ProgramID = sa.ProgramID WHERE sa.StudentRegistrationID = ls.Id ORDER BY sa.AdmissionDate DESC, sa.StudentAdmissionID DESC) AS L_Program,
       np.ProgramCode AS N_Program,
       lc.CollegeCode AS L_College,
       nc.Code AS N_College,
       (SELECT COUNT(*) FROM legacy.StudentAdmission sa WHERE sa.StudentRegistrationID = ls.Id) AS L_Admissions,
       (SELECT COUNT(*) FROM StudentAdmissions a WHERE a.Id = n.StudentAdmissionId) AS N_Admissions,
       (SELECT COUNT(*) FROM legacy.ExamRegistration er JOIN legacy.StudentAdmission sa ON sa.StudentAdmissionID = er.StudentAdmissionID WHERE sa.StudentRegistrationID = ls.Id AND er.IsActive = 1) AS L_Forms,
       (SELECT COUNT(*) FROM ExamRegistrations e WHERE e.StudentRegistrationId = n.Id AND e.IsActive = 1) AS N_Forms,
       (SELECT COUNT(*) FROM legacy.ExamSubjectAndMarksRegistration m JOIN legacy.ExamRegistration er ON er.ExamRegistrationID = m.ExamRegistrationID JOIN legacy.StudentAdmission sa ON sa.StudentAdmissionID = er.StudentAdmissionID WHERE sa.StudentRegistrationID = ls.Id) AS L_Marks,
       (SELECT COUNT(*) FROM ExamSubjectResults r JOIN ExamRegistrations e ON e.Id = r.ExamRegistrationId WHERE e.StudentRegistrationId = n.Id AND r.IsActive = 1) AS N_Marks,
       (SELECT COUNT(*) FROM legacy.PrintedDocument pd JOIN legacy.StudentAdmission sa ON sa.StudentAdmissionID = pd.StudentAdmissionID WHERE sa.StudentRegistrationID = ls.Id) AS L_Documents,
       (SELECT COUNT(*) FROM IssuedDocuments d WHERE d.StudentRegistrationId = n.Id) AS N_Documents
FROM chosen c
JOIN legacyStudent ls ON ls.Id = c.Id
LEFT JOIN legacy.College lc ON lc.CollegeID = ls.CollegeID
LEFT JOIN StudentRegistrations n ON n.Id = ls.Id
LEFT JOIN Programs np ON np.Id = n.ProgramId
LEFT JOIN Colleges nc ON nc.Id = n.CollegeId
ORDER BY c.Prio, c.Why, ls.RegistrationNo;

------------------------------------------------------------------------------------------------
-- Phase 4: exam forms. The map and the key view come from 04a; the move and duplicate tables
-- from 04e and 04b exist only once those scripts have run, so they are read through dynamic SQL.
SELECT N'Phase 4: exam form map by match (legacy.ExamRegistrationMap)' AS __section;
SELECT COALESCE(m.MatchedBy, N'(none)') AS MatchedBy, COUNT(*) AS Rows,
       SUM(CASE WHEN e.Id IS NULL THEN 1 ELSE 0 END) AS NewIdMissing,
       SUM(CASE WHEN e.IsActive = 0 THEN 1 ELSE 0 END) AS NewFormInactive,
       SUM(CASE WHEN e.StudentRegistrationId IS NULL THEN 1 ELSE 0 END) AS WithoutStudent
FROM legacy.ExamRegistrationMap m LEFT JOIN ExamRegistrations e ON e.Id = m.NewId
GROUP BY m.MatchedBy ORDER BY m.MatchedBy;

SELECT N'Phase 4: exam forms' AS __section;
DECLARE @p4 nvarchar(max) = N'
SELECT N''Legacy active exam forms without a map row'' AS Check_, COUNT(*) AS Rows
FROM legacy.ExamRegistration l WHERE l.IsActive = 1 AND NOT EXISTS (SELECT 1 FROM legacy.ExamRegistrationMap m WHERE m.LegacyId = l.ExamRegistrationID)
UNION ALL SELECT N''Legacy exam forms (any state) without a map row'', COUNT(*)
FROM legacy.ExamRegistration l WHERE NOT EXISTS (SELECT 1 FROM legacy.ExamRegistrationMap m WHERE m.LegacyId = l.ExamRegistrationID)
UNION ALL SELECT N''Mapped forms without a student (StudentRegistrationId null)'', COUNT(*)
FROM legacy.ExamRegistrationMap m JOIN ExamRegistrations e ON e.Id = m.NewId WHERE e.StudentRegistrationId IS NULL
UNION ALL SELECT N''Mapped forms whose LegacyExamRegistrationId is not set or differs from the map'', COUNT(*)
FROM legacy.ExamRegistrationMap m JOIN ExamRegistrations e ON e.Id = m.NewId WHERE e.LegacyExamRegistrationId IS NULL OR e.LegacyExamRegistrationId <> m.LegacyId
UNION ALL SELECT N''Active forms whose schedule program differs from the student''''s admission program'', COUNT(*)
FROM ExamRegistrations e JOIN ExamSchedules s ON s.Id = e.ExamScheduleId JOIN StudentRegistrations sr ON sr.Id = e.StudentRegistrationId
JOIN StudentAdmissions a ON a.Id = sr.StudentAdmissionId WHERE e.IsActive = 1 AND s.ProgramId <> a.ProgramsId
UNION ALL SELECT N''Active forms whose schedule program differs from the form''''s own ProgramsId'', COUNT(*)
FROM ExamRegistrations e JOIN ExamSchedules s ON s.Id = e.ExamScheduleId WHERE e.IsActive = 1 AND e.ProgramsId IS NOT NULL AND s.ProgramId <> e.ProgramsId
UNION ALL SELECT N''Active forms whose AcademicYearId differs from their schedule''''s semester instance year'', COUNT(*)
FROM ExamRegistrations e JOIN ExamSchedules s ON s.Id = e.ExamScheduleId JOIN SemesterInstances si ON si.Id = s.SemesterInstanceId WHERE e.IsActive = 1 AND e.AcademicYearId <> si.AcademicYearId
UNION ALL SELECT N''Forms with LegacyExamRegistrationId set'', COUNT(*) FROM ExamRegistrations WHERE LegacyExamRegistrationId IS NOT NULL
UNION ALL SELECT N''Forms with LegacyResultStatus set'', COUNT(*) FROM ExamRegistrations WHERE LegacyResultStatus IS NOT NULL
UNION ALL SELECT N''Active forms with an SGPA'', COUNT(*) FROM ExamRegistrations WHERE IsActive = 1 AND NULLIF(LTRIM(RTRIM(Sgpa)), '''') IS NOT NULL
UNION ALL SELECT N''Legacy forms with an SGPA (for comparison)'', COUNT(*) FROM legacy.ExamRegistration WHERE NULLIF(LTRIM(RTRIM(SGPA)), '''') IS NOT NULL
UNION ALL SELECT N''Active forms whose symbol is only in ExamRollNumber'', COUNT(*) FROM ExamRegistrations WHERE IsActive = 1 AND SymbolNumber IS NULL AND ExamRollNumber IS NOT NULL
UNION ALL SELECT N''Active forms with neither symbol nor roll number'', COUNT(*) FROM ExamRegistrations WHERE IsActive = 1 AND SymbolNumber IS NULL AND ExamRollNumber IS NULL
UNION ALL SELECT N''Active forms whose SymbolNumber and ExamRollNumber both hold a value and differ'', COUNT(*) FROM ExamRegistrations WHERE IsActive = 1 AND SymbolNumber IS NOT NULL AND ExamRollNumber IS NOT NULL AND SymbolNumber <> ExamRollNumber
UNION ALL SELECT N''Exam schedules created by Phase 4'', COUNT(*) FROM ExamSchedules WHERE Remarks = N''Created for legacy FWUEMIS import (Phase 4)''
UNION ALL SELECT N''Semester instances created by Phase 4'', COUNT(*) FROM SemesterInstances WHERE Remark LIKE N''%(Phase 4)''
UNION ALL SELECT N''Exam schedules with no active form'', COUNT(*) FROM ExamSchedules s WHERE NOT EXISTS (SELECT 1 FROM ExamRegistrations e WHERE e.ExamScheduleId = s.Id AND e.IsActive = 1)';
IF OBJECT_ID('legacy.ExamRegistrationMove') IS NOT NULL
    SET @p4 += N'
UNION ALL SELECT N''Placeholder forms moved to a program schedule (legacy.ExamRegistrationMove)'', COUNT(*) FROM legacy.ExamRegistrationMove';
IF OBJECT_ID('legacy.ExamRegistrationDuplicate') IS NOT NULL
    SET @p4 += N'
UNION ALL SELECT N''Placeholder forms recorded as duplicates (legacy.ExamRegistrationDuplicate)'', COUNT(*) FROM legacy.ExamRegistrationDuplicate';
EXEC sys.sp_executesql @p4;

SELECT N'Phase 4: duplicate placeholder forms by action (legacy.ExamRegistrationDuplicate)' AS __section;
IF OBJECT_ID('legacy.ExamRegistrationDuplicate') IS NOT NULL
    EXEC sys.sp_executesql N'SELECT Action, COUNT(*) AS Rows FROM legacy.ExamRegistrationDuplicate GROUP BY Action ORDER BY Action';
ELSE
    SELECT N'(04b has not run: no duplicate table)' AS Action, 0 AS Rows;

------------------------------------------------------------------------------------------------
-- Phase 5: subject marks. The marks view and the subject map come from 05a; the marks map from
-- 05b and 05c; the difference table from 05b. Tables that exist only once those scripts have
-- run are read through dynamic SQL.
SELECT N'Phase 5: marks map by match (legacy.MarksMap)' AS __section;
IF OBJECT_ID('legacy.MarksMap') IS NOT NULL
    EXEC sys.sp_executesql N'SELECT COALESCE(mm.MatchedBy, N''(none)'') AS MatchedBy, COUNT(*) AS Rows,
       SUM(CASE WHEN r.Id IS NULL THEN 1 ELSE 0 END) AS NewIdMissing,
       SUM(CASE WHEN r.IsActive = 0 THEN 1 ELSE 0 END) AS ResultInactive
FROM legacy.MarksMap mm LEFT JOIN ExamSubjectResults r ON r.Id = mm.NewId
GROUP BY mm.MatchedBy ORDER BY mm.MatchedBy';
ELSE
    SELECT N'(05b/05c have not run: no marks map)' AS MatchedBy, 0 AS Rows, 0 AS NewIdMissing, 0 AS ResultInactive;

SELECT N'Phase 5: subject map by match (legacy.SubjectDetailMap)' AS __section;
IF OBJECT_ID('legacy.SubjectDetailMap') IS NOT NULL
    EXEC sys.sp_executesql N'SELECT COALESCE(sm.MatchedBy, N''(none)'') AS MatchedBy, COUNT(*) AS Rows,
       SUM(CASE WHEN o.Id IS NULL THEN 1 ELSE 0 END) AS OfferingMissing,
       SUM(CASE WHEN o.IsActive = 0 THEN 1 ELSE 0 END) AS OfferingInactive
FROM legacy.SubjectDetailMap sm LEFT JOIN SubjectOfferings o ON o.Id = sm.NewId
GROUP BY sm.MatchedBy ORDER BY sm.MatchedBy';
ELSE
    SELECT N'(05a has not run: no subject map)' AS MatchedBy, 0 AS Rows, 0 AS OfferingMissing, 0 AS OfferingInactive;

SELECT N'Phase 5: subject marks' AS __section;
DECLARE @p5 nvarchar(max) = N'
SELECT N''Legacy subjects (SubjectDetail) without a subject map row'' AS Check_, COUNT(*) AS Rows
FROM legacy.SubjectDetail d WHERE NOT EXISTS (SELECT 1 FROM legacy.SubjectDetailMap sm WHERE sm.LegacyId = d.SubjectDetailID)
UNION ALL SELECT N''Legacy active marks rows without a marks map row'', COUNT(*)
FROM legacy.ExamSubjectAndMarksRegistration l WHERE l.IsActive = 1 AND NOT EXISTS (SELECT 1 FROM legacy.MarksMap mm WHERE mm.LegacyId = l.ExamSubjectAndMarksRegistrationID)
UNION ALL SELECT N''Legacy marks rows whose exam form is missing in FWUEMIS itself (cannot be imported)'', COUNT(*)
FROM legacy.ExamSubjectAndMarksRegistration l WHERE NOT EXISTS (SELECT 1 FROM legacy.ExamRegistration er WHERE er.ExamRegistrationID = l.ExamRegistrationID)
UNION ALL SELECT N''Legacy marks rows whose subject is missing in FWUEMIS itself (cannot be imported)'', COUNT(*)
FROM legacy.ExamSubjectAndMarksRegistration l WHERE NOT EXISTS (SELECT 1 FROM legacy.SubjectDetail d WHERE d.SubjectDetailID = l.SubjectDetailID)
UNION ALL SELECT N''Mapped forms whose active result-row count differs from their legacy marks-row count'', COUNT(*)
FROM legacy.ExamRegistrationMap fm
WHERE (SELECT COUNT(*) FROM legacy.ExamSubjectAndMarksRegistration l WHERE l.ExamRegistrationID = fm.LegacyId AND l.IsActive = 1)
   <> (SELECT COUNT(*) FROM ExamSubjectResults r WHERE r.ExamRegistrationId = fm.NewId AND r.IsActive = 1)
UNION ALL SELECT N''Result rows with LegacyExamSubjectMarksId set'', COUNT(*) FROM ExamSubjectResults WHERE LegacyExamSubjectMarksId IS NOT NULL
UNION ALL SELECT N''Result rows with a legacy grade point'', COUNT(*) FROM ExamSubjectResults WHERE LegacyGradePoint IS NOT NULL
UNION ALL SELECT N''Result rows with a legacy remark (INC, *, **)'', COUNT(*) FROM ExamSubjectResults WHERE LegacyRemark IS NOT NULL
UNION ALL SELECT N''Active result rows with a mark status other than Normal'', COUNT(*) FROM ExamSubjectResults WHERE IsActive = 1 AND MarkStatus <> 0
UNION ALL SELECT N''Active result rows whose grade letter is a status token but whose MarkStatus is Normal'', COUNT(*) FROM ExamSubjectResults WHERE IsActive = 1 AND MarkStatus = 0 AND UPPER(LTRIM(RTRIM(GradeLetter))) IN (N''ABS'', N''EXP'', N''NQ'', N''WH'')
UNION ALL SELECT N''Active result rows whose offering is missing'', COUNT(*) FROM ExamSubjectResults r WHERE r.IsActive = 1 AND NOT EXISTS (SELECT 1 FROM SubjectOfferings o WHERE o.Id = r.SubjectOfferingId)
UNION ALL SELECT N''Active result rows whose form is inactive'', COUNT(*) FROM ExamSubjectResults r JOIN ExamRegistrations e ON e.Id = r.ExamRegistrationId WHERE r.IsActive = 1 AND e.IsActive = 0
UNION ALL SELECT N''Result rows created by the FWUEMIS import'', COUNT(*) FROM ExamSubjectResults WHERE CreatedBy = N''FWUEMIS import''
UNION ALL SELECT N''Import batches of the FWUEMIS database import'', COUNT(*) FROM ExamResultImportBatches WHERE BatchReference LIKE N''FWUEMIS-DB-%''
UNION ALL SELECT N''Marks rows those batches cover'', COALESCE(SUM([RowCount]), 0) FROM ExamResultImportBatches WHERE BatchReference LIKE N''FWUEMIS-DB-%''';
IF OBJECT_ID('legacy.SubjectDetailMap') IS NOT NULL
    SET @p5 += N'
UNION ALL SELECT N''Subject offerings created by Phase 5 (subject map rows matched by ''''inserted'''')'', COUNT(*) FROM legacy.SubjectDetailMap WHERE MatchedBy = N''inserted''';
IF OBJECT_ID('legacy.MarksDifference') IS NOT NULL
    SET @p5 += N'
UNION ALL SELECT N''Marks differences recorded (legacy.MarksDifference)'', COUNT(*) FROM legacy.MarksDifference';
IF OBJECT_ID('legacy.SubjectDetailMap') IS NULL OR OBJECT_ID('legacy.MarksMap') IS NULL
    SET @p5 = REPLACE(REPLACE(@p5,
        N'NOT EXISTS (SELECT 1 FROM legacy.SubjectDetailMap sm WHERE sm.LegacyId = d.SubjectDetailID)', N'1 = 1'),
        N'NOT EXISTS (SELECT 1 FROM legacy.MarksMap mm WHERE mm.LegacyId = l.ExamSubjectAndMarksRegistrationID)', N'1 = 1');
EXEC sys.sp_executesql @p5;

SELECT N'Phase 5: marks differences by column (legacy.MarksDifference; the application value stays, the office decides)' AS __section;
IF OBJECT_ID('legacy.MarksDifference') IS NOT NULL
    EXEC sys.sp_executesql N'SELECT ColumnName, COUNT(*) AS Rows FROM legacy.MarksDifference GROUP BY ColumnName ORDER BY ColumnName';
ELSE
    SELECT N'(05b has not run: no difference table)' AS ColumnName, 0 AS Rows;

------------------------------------------------------------------------------------------------
-- Phase 6: the certificate issue register (06a). The map exists only once 06a has run.
SELECT N'Phase 6: issued documents by type (legacy PrintedDocument beside IssuedDocuments)' AS __section;
SELECT t.TypeName,
       (SELECT COUNT(*) FROM legacy.PrintedDocument pd WHERE LTRIM(RTRIM(pd.DocumentTypeName)) = t.TypeName) AS Legacy,
       (SELECT COUNT(*) FROM IssuedDocuments d WHERE d.DocumentType = t.DocumentType) AS New,
       (SELECT COUNT(*) FROM IssuedDocuments d WHERE d.DocumentType = t.DocumentType AND d.LegacyPrintedDocumentId IS NOT NULL) AS NewFromLegacy,
       (SELECT MAX(d.IssueNumber) FROM IssuedDocuments d WHERE d.DocumentType = t.DocumentType AND d.TenantId = 1) AS MaxIssueNoOffice1,
       (SELECT MAX(d.IssueNumber) FROM IssuedDocuments d WHERE d.DocumentType = t.DocumentType AND d.TenantId = 2) AS MaxIssueNoOffice2
FROM (VALUES (1, N'Transcript'), (2, N'Provisional'), (3, N'Migration'), (4, N'Original')) t(DocumentType, TypeName)
ORDER BY t.DocumentType;

SELECT N'Phase 6: document map by match (legacy.PrintedDocumentMap)' AS __section;
IF OBJECT_ID('legacy.PrintedDocumentMap') IS NOT NULL
    EXEC sys.sp_executesql N'
SELECT m.MatchedBy, COUNT(*) AS Rows,
       SUM(CASE WHEN d.Id IS NULL THEN 1 ELSE 0 END) AS NewIdMissing,
       SUM(CASE WHEN d.IsActive = 0 THEN 1 ELSE 0 END) AS Cancelled
FROM legacy.PrintedDocumentMap m LEFT JOIN IssuedDocuments d ON d.Id = m.NewId
GROUP BY m.MatchedBy ORDER BY m.MatchedBy';
ELSE
    SELECT N'(06a has not run: no document map)' AS MatchedBy, 0 AS Rows, 0 AS NewIdMissing, 0 AS Cancelled;

SELECT N'Phase 6: issued documents' AS __section;
DECLARE @p6 nvarchar(max) = N'
SELECT N''Legacy documents without a map row'' AS Check_, COUNT(*) AS Rows
FROM legacy.PrintedDocument pd WHERE NOT EXISTS (SELECT 1 FROM legacy.PrintedDocumentMap m WHERE m.LegacyId = pd.PrintedDocumentID)
UNION ALL SELECT N''Legacy documents whose admission is missing in FWUEMIS itself (cannot be imported)'', COUNT(*)
FROM legacy.PrintedDocument pd WHERE NOT EXISTS (SELECT 1 FROM legacy.StudentAdmission la WHERE la.StudentAdmissionID = pd.StudentAdmissionID)
UNION ALL SELECT N''Legacy documents with no document type (cannot be imported)'', COUNT(*)
FROM legacy.PrintedDocument pd WHERE LTRIM(RTRIM(pd.DocumentTypeName)) NOT IN (N''Transcript'', N''Provisional'', N''Migration'', N''Original'')
UNION ALL SELECT N''Legacy documents whose FWUEMIS issue number is 0 or shared within its type'', COUNT(*)
FROM legacy.PrintedDocument pd WHERE ISNULL(TRY_CONVERT(int, pd.IssueNo), 0) = 0
   OR EXISTS (SELECT 1 FROM legacy.PrintedDocument o WHERE o.PrintedDocumentID <> pd.PrintedDocumentID AND o.DocumentTypeName = pd.DocumentTypeName AND TRY_CONVERT(int, o.IssueNo) = TRY_CONVERT(int, pd.IssueNo))
UNION ALL SELECT N''Legacy return rows (PrintedDocumentReturn)'', COUNT(*) FROM legacy.PrintedDocumentReturn
UNION ALL SELECT N''Legacy documents flagged returned or with a return row'', COUNT(*)
FROM legacy.PrintedDocument pd WHERE pd.IsReturned = 1 OR EXISTS (SELECT 1 FROM legacy.PrintedDocumentReturn r WHERE r.PrintedDocumentID = pd.PrintedDocumentID)
UNION ALL SELECT N''Issued documents from the import (LegacyPrintedDocumentId set)'', COUNT(*) FROM IssuedDocuments WHERE LegacyPrintedDocumentId IS NOT NULL
UNION ALL SELECT N''Issued documents from the import marked returned'', COUNT(*) FROM IssuedDocuments WHERE LegacyPrintedDocumentId IS NOT NULL AND IsReturned = 1
UNION ALL SELECT N''Issued documents from the import with a reprint'', COUNT(*) FROM IssuedDocuments WHERE LegacyPrintedDocumentId IS NOT NULL AND ReprintCount > 0
UNION ALL SELECT N''Issued documents from the import with a BS issue date'', COUNT(*) FROM IssuedDocuments WHERE LegacyPrintedDocumentId IS NOT NULL AND IssuedDateBs IS NOT NULL
UNION ALL SELECT N''Issued documents from the import with a CGPA'', COUNT(*) FROM IssuedDocuments WHERE LegacyPrintedDocumentId IS NOT NULL AND Cgpa IS NOT NULL
UNION ALL SELECT N''Issued documents from the import with a CGPA above 4 (percentage as printed)'', COUNT(*) FROM IssuedDocuments WHERE LegacyPrintedDocumentId IS NOT NULL AND Cgpa > 4
UNION ALL SELECT N''Issued documents from the import with a division'', COUNT(*) FROM IssuedDocuments WHERE LegacyPrintedDocumentId IS NOT NULL AND Division IS NOT NULL
UNION ALL SELECT N''Issued documents whose student is missing'', COUNT(*) FROM IssuedDocuments d WHERE NOT EXISTS (SELECT 1 FROM StudentRegistrations r WHERE r.Id = d.StudentRegistrationId)
UNION ALL SELECT N''Issued documents whose admission is missing'', COUNT(*) FROM IssuedDocuments d WHERE d.StudentAdmissionId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM StudentAdmissions a WHERE a.Id = d.StudentAdmissionId)
UNION ALL SELECT N''Issued documents whose office differs from the student''''s'', COUNT(*) FROM IssuedDocuments d JOIN StudentRegistrations r ON r.Id = d.StudentRegistrationId WHERE r.TenantId <> d.TenantId
UNION ALL SELECT N''Issued documents without a program'', COUNT(*) FROM IssuedDocuments WHERE ProgramId IS NULL
UNION ALL SELECT N''Issued documents made in the application (no legacy id)'', COUNT(*) FROM IssuedDocuments WHERE LegacyPrintedDocumentId IS NULL';
IF OBJECT_ID('legacy.PrintedDocumentMap') IS NULL
    SET @p6 = REPLACE(@p6, N'NOT EXISTS (SELECT 1 FROM legacy.PrintedDocumentMap m WHERE m.LegacyId = pd.PrintedDocumentID)', N'1 = 1');
EXEC sys.sp_executesql @p6;

-- Phase 6, steps 6.3 and 6.5, and Phase 2 step 2.1: convocations (06b), marks corrections (06c) and
-- the Nepali date table (02a). The tables and maps exist only once the migration and scripts have run.
SELECT N'Phase 6: convocations (legacy GraceList beside Convocations)' AS __section;
IF OBJECT_ID('dbo.Convocations') IS NOT NULL AND OBJECT_ID('legacy.ConvocationMap') IS NOT NULL
    EXEC sys.sp_executesql N'
SELECT g.GraceListId AS LegacyListId, g.GraceListName AS LegacyName,
       (SELECT COUNT(*) FROM legacy.GraceListDetail d WHERE d.GraceListId = g.GraceListId) AS LegacyGraduates,
       c.Id AS NewId, c.Number AS NewNumber, c.Name AS NewName, c.ConvocationDate, c.ConvocationDateBs,
       (SELECT COUNT(*) FROM ConvocationGraduates x WHERE x.ConvocationId = c.Id) AS NewGraduates,
       (SELECT COUNT(*) FROM ConvocationGraduates x WHERE x.ConvocationId = c.Id AND x.LegacyGraceListDetailId IS NOT NULL) AS NewFromLegacy,
       (SELECT COUNT(*) FROM ConvocationGraduates x WHERE x.ConvocationId = c.Id AND x.IssuedDocumentId IS NULL) AS WithoutTranscript,
       (SELECT COUNT(*) FROM ConvocationGraduates x JOIN StudentRegistrations s ON s.Id = x.StudentRegistrationId WHERE x.ConvocationId = c.Id AND s.TenantId <> x.TenantId) AS OtherOfficeStudents,
       (SELECT MAX(x.GraceNumber) FROM ConvocationGraduates x WHERE x.ConvocationId = c.Id) AS MaxGraceNumber
FROM legacy.GraceList g
LEFT JOIN legacy.ConvocationMap m ON m.LegacyId = g.GraceListId
LEFT JOIN Convocations c ON c.Id = m.NewId
ORDER BY g.GraceListId';
ELSE
    SELECT g.GraceListId AS LegacyListId, g.GraceListName AS LegacyName, COUNT(d.GraceListDetailId) AS LegacyGraduates,
           NULL AS NewId, NULL AS NewNumber, N'(06b has not run)' AS NewName, NULL AS ConvocationDate, NULL AS ConvocationDateBs,
           0 AS NewGraduates, 0 AS NewFromLegacy, 0 AS WithoutTranscript, 0 AS OtherOfficeStudents, NULL AS MaxGraceNumber
    FROM legacy.GraceList g LEFT JOIN legacy.GraceListDetail d ON d.GraceListId = g.GraceListId
    GROUP BY g.GraceListId, g.GraceListName ORDER BY g.GraceListId;

SELECT N'Phase 6: convocations, marks corrections and Nepali dates' AS __section;
DECLARE @p6b nvarchar(max) = N'
SELECT N''Legacy convocation lists (GraceList)'' AS Check_, COUNT(*) AS Rows FROM legacy.GraceList
UNION ALL SELECT N''Legacy graduates (GraceListDetail)'', COUNT(*) FROM legacy.GraceListDetail
UNION ALL SELECT N''Legacy graduates whose admission is missing in FWUEMIS itself'', COUNT(*)
FROM legacy.GraceListDetail d WHERE NOT EXISTS (SELECT 1 FROM legacy.StudentAdmission a WHERE a.StudentAdmissionID = d.StudentAdmissionId)
UNION ALL SELECT N''Legacy graduates without a map row'', COUNT(*)
FROM legacy.GraceListDetail d WHERE NOT EXISTS (SELECT 1 FROM legacy.GraceListDetailMap m WHERE m.LegacyId = d.GraceListDetailId)
UNION ALL SELECT N''Convocation graduates from the import (LegacyGraceListDetailId set)'', COUNT(*) FROM ConvocationGraduates WHERE LegacyGraceListDetailId IS NOT NULL
UNION ALL SELECT N''Convocation graduates made in the application'', COUNT(*) FROM ConvocationGraduates WHERE LegacyGraceListDetailId IS NULL
UNION ALL SELECT N''Convocation graduates without a transcript in the register'', COUNT(*) FROM ConvocationGraduates WHERE IssuedDocumentId IS NULL
UNION ALL SELECT N''Convocation graduates whose transcript belongs to another student'', COUNT(*)
FROM ConvocationGraduates g JOIN IssuedDocuments i ON i.Id = g.IssuedDocumentId WHERE i.StudentRegistrationId <> g.StudentRegistrationId
UNION ALL SELECT N''Convocation graduates whose student is missing'', COUNT(*)
FROM ConvocationGraduates g WHERE NOT EXISTS (SELECT 1 FROM StudentRegistrations s WHERE s.Id = g.StudentRegistrationId)
UNION ALL SELECT N''Convocation graduates with a CGPA above 4 (percentage as printed)'', COUNT(*) FROM ConvocationGraduates WHERE Cgpa > 4
UNION ALL SELECT N''Convocation graduates without a division'', COUNT(*) FROM ConvocationGraduates WHERE Division IS NULL
UNION ALL SELECT N''Students on more than one convocation list (a second degree)'', COUNT(*)
FROM (SELECT StudentRegistrationId FROM ConvocationGraduates GROUP BY StudentRegistrationId HAVING COUNT(*) > 1) x
UNION ALL SELECT N''Students listed more than once for the same program'', COUNT(*)
FROM (SELECT StudentRegistrationId, ProgramId FROM ConvocationGraduates GROUP BY StudentRegistrationId, ProgramId HAVING COUNT(*) > 1) x
UNION ALL SELECT N''Legacy marks corrections (ExamSubjectAndMarksCorrection)'', COUNT(*) FROM legacy.ExamSubjectAndMarksCorrection
UNION ALL SELECT N''Legacy marks corrections without a map row'', COUNT(*)
FROM legacy.ExamSubjectAndMarksCorrection c WHERE NOT EXISTS (SELECT 1 FROM legacy.MarksCorrectionMap m WHERE m.LegacyId = c.ExamSubjectAndMarksCorrectionID)
UNION ALL SELECT N''Retotal requests from the import (in legacy.MarksCorrectionMap)'', COUNT(*)
FROM RetotalRequests r WHERE EXISTS (SELECT 1 FROM legacy.MarksCorrectionMap m WHERE m.NewId = r.Id)
UNION ALL SELECT N''Retotal requests from the import whose marks row is missing'', COUNT(*)
FROM RetotalRequests r JOIN legacy.MarksCorrectionMap m ON m.NewId = r.Id WHERE NOT EXISTS (SELECT 1 FROM ExamSubjectResults x WHERE x.Id = r.ExamSubjectResultId)
UNION ALL SELECT N''Retotal requests from the import not Completed'', COUNT(*)
FROM RetotalRequests r JOIN legacy.MarksCorrectionMap m ON m.NewId = r.Id WHERE r.Status <> 5
UNION ALL SELECT N''Retotal requests made in the application'', COUNT(*)
FROM RetotalRequests r WHERE NOT EXISTS (SELECT 1 FROM legacy.MarksCorrectionMap m WHERE m.NewId = r.Id)
UNION ALL SELECT N''Legacy Nepali dates (NepaliDate)'', COUNT(*) FROM legacy.NepaliDate
UNION ALL SELECT N''Nepali dates in the application (NepaliDates)'', COUNT(*) FROM NepaliDates
UNION ALL SELECT N''Nepali dates with no AD date'', COUNT(*) FROM NepaliDates WHERE GregorianDate IS NULL';
IF OBJECT_ID('dbo.Convocations') IS NULL OR OBJECT_ID('legacy.GraceListDetailMap') IS NULL
    SET @p6b = REPLACE(REPLACE(@p6b, N'FROM ConvocationGraduates', N'FROM (SELECT CAST(NULL AS int) AS Id, CAST(NULL AS int) AS StudentRegistrationId, CAST(NULL AS int) AS ProgramId, CAST(NULL AS int) AS IssuedDocumentId, CAST(NULL AS int) AS LegacyGraceListDetailId, CAST(NULL AS decimal(5,2)) AS Cgpa, CAST(NULL AS nvarchar(100)) AS Division WHERE 1 = 0) ConvocationGraduates'),
                             N'NOT EXISTS (SELECT 1 FROM legacy.GraceListDetailMap m WHERE m.LegacyId = d.GraceListDetailId)', N'1 = 1');
IF OBJECT_ID('legacy.MarksCorrectionMap') IS NULL
    SET @p6b = REPLACE(REPLACE(@p6b, N'FROM legacy.MarksCorrectionMap m', N'FROM (SELECT CAST(NULL AS int) AS LegacyId, CAST(NULL AS int) AS NewId WHERE 1 = 0) m'),
                             N'JOIN legacy.MarksCorrectionMap m', N'JOIN (SELECT CAST(NULL AS int) AS LegacyId, CAST(NULL AS int) AS NewId WHERE 1 = 0) m');
IF OBJECT_ID('legacy.NepaliDate') IS NULL
    SET @p6b = REPLACE(@p6b, N'FROM legacy.NepaliDate', N'FROM (SELECT 1 AS x WHERE 1 = 0) NepaliDate');
EXEC sys.sp_executesql @p6b;

-- Phase 6: the anonymised-marking register (06d). The map exists only once 06d has run.
SELECT N'Phase 6: roll coding by academic year (legacy ExamRollNoCoding beside ExamRollCodings)' AS __section;
IF OBJECT_ID('dbo.ExamRollCodings') IS NOT NULL
    EXEC sys.sp_executesql N'
SELECT ay.AcademicYearID AS LegacyYearId, ay.AcademicYearName,
       (SELECT COUNT(*) FROM legacy.ExamRollNoCoding c WHERE c.AcademicYearID = ay.AcademicYearID) AS Legacy,
       (SELECT COUNT(*) FROM legacy.ExamRollNoCoding c WHERE c.AcademicYearID = ay.AcademicYearID AND c.IsVerified = 1) AS LegacyVerified,
       (SELECT COUNT(*) FROM ExamRollCodings x JOIN AcademicYears a ON a.Id = x.AcademicYearId WHERE a.AcademicYearName = ay.AcademicYearName) AS New,
       (SELECT COUNT(*) FROM ExamRollCodings x JOIN AcademicYears a ON a.Id = x.AcademicYearId WHERE a.AcademicYearName = ay.AcademicYearName AND x.LegacyExamRollNoCodingId IS NOT NULL) AS NewFromLegacy,
       (SELECT COUNT(*) FROM ExamRollCodings x JOIN AcademicYears a ON a.Id = x.AcademicYearId WHERE a.AcademicYearName = ay.AcademicYearName AND x.ExamSubjectResultId IS NOT NULL) AS NewLinkedToResult
FROM legacy.AcademicYear ay
WHERE EXISTS (SELECT 1 FROM legacy.ExamRollNoCoding c WHERE c.AcademicYearID = ay.AcademicYearID)
ORDER BY ay.AcademicYearID';
ELSE
    SELECT ay.AcademicYearID AS LegacyYearId, ay.AcademicYearName, COUNT(c.ExamRollNoCodingID) AS Legacy, SUM(CASE WHEN c.IsVerified = 1 THEN 1 ELSE 0 END) AS LegacyVerified, 0 AS New, 0 AS NewFromLegacy, 0 AS NewLinkedToResult
    FROM legacy.AcademicYear ay JOIN legacy.ExamRollNoCoding c ON c.AcademicYearID = ay.AcademicYearID
    GROUP BY ay.AcademicYearID, ay.AcademicYearName ORDER BY ay.AcademicYearID;

SELECT N'Phase 6: roll coding map by match (legacy.ExamRollNoCodingMap)' AS __section;
IF OBJECT_ID('legacy.ExamRollNoCodingMap') IS NOT NULL AND OBJECT_ID('dbo.ExamRollCodings') IS NOT NULL
    EXEC sys.sp_executesql N'
SELECT m.MatchedBy, COUNT(*) AS Rows,
       SUM(CASE WHEN x.Id IS NULL THEN 1 ELSE 0 END) AS NewIdMissing,
       SUM(CASE WHEN x.ExamSubjectResultId IS NOT NULL THEN 1 ELSE 0 END) AS LinkedToResult
FROM legacy.ExamRollNoCodingMap m LEFT JOIN ExamRollCodings x ON x.Id = m.NewId
GROUP BY m.MatchedBy ORDER BY m.MatchedBy';
ELSE
    SELECT N'(06d has not run: no roll coding map)' AS MatchedBy, 0 AS Rows, 0 AS NewIdMissing, 0 AS LinkedToResult;

SELECT N'Phase 6: roll coding' AS __section;
DECLARE @p6d nvarchar(max) = N'
SELECT N''Legacy coding rows without a map row'' AS Check_, COUNT(*) AS Rows
FROM legacy.ExamRollNoCoding c WHERE NOT EXISTS (SELECT 1 FROM legacy.ExamRollNoCodingMap m WHERE m.LegacyId = c.ExamRollNoCodingID)
UNION ALL SELECT N''Legacy coding rows with no decoded symbol'', COUNT(*) FROM legacy.ExamRollNoCoding WHERE NULLIF(LTRIM(RTRIM(DcodeRollNo)), '''') IS NULL
UNION ALL SELECT N''Legacy coding rows with no mark'', COUNT(*) FROM legacy.ExamRollNoCoding WHERE NULLIF(LTRIM(RTRIM(OM)), '''') IS NULL
UNION ALL SELECT N''Legacy coding rows verified'', COUNT(*) FROM legacy.ExamRollNoCoding WHERE IsVerified = 1
UNION ALL SELECT N''Legacy coding rows whose subject has no offering (legacy.SubjectDetailMap)'', COUNT(*) FROM legacy.ExamRollNoCoding c WHERE NOT EXISTS (SELECT 1 FROM legacy.SubjectDetailMap s WHERE s.LegacyId = c.SubjectDetailID)
UNION ALL SELECT N''Coding rows from the import (LegacyExamRollNoCodingId set)'', COUNT(*) FROM ExamRollCodings WHERE LegacyExamRollNoCodingId IS NOT NULL
UNION ALL SELECT N''Coding rows from the import linked to a form'', COUNT(*) FROM ExamRollCodings WHERE LegacyExamRollNoCodingId IS NOT NULL AND ExamRegistrationId IS NOT NULL
UNION ALL SELECT N''Coding rows from the import linked to a result row'', COUNT(*) FROM ExamRollCodings WHERE LegacyExamRollNoCodingId IS NOT NULL AND ExamSubjectResultId IS NOT NULL
UNION ALL SELECT N''Coding rows from the import with a decoded symbol but no form'', COUNT(*) FROM ExamRollCodings WHERE LegacyExamRollNoCodingId IS NOT NULL AND DecodedSymbolNumber IS NOT NULL AND ExamRegistrationId IS NULL
UNION ALL SELECT N''Coding rows from the import with a mark'', COUNT(*) FROM ExamRollCodings WHERE LegacyExamRollNoCodingId IS NOT NULL AND ObtainedMark IS NOT NULL
UNION ALL SELECT N''Coding rows from the import whose mark was scaled (entered differs from obtained)'', COUNT(*) FROM ExamRollCodings WHERE LegacyExamRollNoCodingId IS NOT NULL AND EnteredMark <> ObtainedMark
UNION ALL SELECT N''Coding rows from the import verified'', COUNT(*) FROM ExamRollCodings WHERE LegacyExamRollNoCodingId IS NOT NULL AND IsVerified = 1
UNION ALL SELECT N''Coding rows whose result row belongs to another form'', COUNT(*) FROM ExamRollCodings x JOIN ExamSubjectResults r ON r.Id = x.ExamSubjectResultId WHERE r.ExamRegistrationId <> x.ExamRegistrationId
UNION ALL SELECT N''Coding rows whose result row sits on another offering'', COUNT(*) FROM ExamRollCodings x JOIN ExamSubjectResults r ON r.Id = x.ExamSubjectResultId WHERE r.SubjectOfferingId <> x.SubjectOfferingId
UNION ALL SELECT N''Coding rows whose obtained mark differs from the result row''''s theory mark'', COUNT(*) FROM ExamRollCodings x JOIN ExamSubjectResults r ON r.Id = x.ExamSubjectResultId WHERE x.ObtainedMark IS NOT NULL AND r.ObtainedMarksTheory IS NOT NULL AND x.ObtainedMark <> CAST(r.ObtainedMarksTheory AS decimal(6,2))
UNION ALL SELECT N''Coding rows whose office differs from the form''''s'', COUNT(*) FROM ExamRollCodings x JOIN ExamRegistrations f ON f.Id = x.ExamRegistrationId WHERE f.TenantId <> x.TenantId
UNION ALL SELECT N''Coding rows whose academic year differs from the form''''s'', COUNT(*) FROM ExamRollCodings x JOIN ExamRegistrations f ON f.Id = x.ExamRegistrationId WHERE f.AcademicYearId <> x.AcademicYearId
UNION ALL SELECT N''Coding rows whose exam type differs from the form''''s schedule (coded as one type, form of another)'', COUNT(*) FROM ExamRollCodings x JOIN ExamRegistrations f ON f.Id = x.ExamRegistrationId JOIN ExamSchedules s ON s.Id = f.ExamScheduleId WHERE s.ExamTypeId <> x.ExamTypeId
UNION ALL SELECT N''Code numbers shared within one office, year, exam type and offering'', COUNT(*) FROM (SELECT 1 AS x FROM ExamRollCodings GROUP BY TenantId, AcademicYearId, ExamTypeId, SubjectOfferingId, CodeRollNumber HAVING COUNT(*) > 1) k
UNION ALL SELECT N''Coding rows made in the application (no legacy id)'', COUNT(*) FROM ExamRollCodings WHERE LegacyExamRollNoCodingId IS NULL';
IF OBJECT_ID('legacy.ExamRollNoCodingMap') IS NULL
    SET @p6d = REPLACE(@p6d, N'NOT EXISTS (SELECT 1 FROM legacy.ExamRollNoCodingMap m WHERE m.LegacyId = c.ExamRollNoCodingID)', N'1 = 1');
IF OBJECT_ID('dbo.ExamRollCodings') IS NOT NULL
    EXEC sys.sp_executesql @p6d;
ELSE
    SELECT N'(dbo.ExamRollCodings is missing: apply migration 20261226091926_AddExamRollCodings)' AS Check_, 0 AS Rows;

------------------------------------------------------------------------------------------------
SELECT N'Import runs recorded so far' AS __section;
SELECT RunId, Phase, Script, StartedAt, FinishedAt, RowsAffected, Notes FROM legacy.ImportRun ORDER BY RunId;

SELECT N'Map tables' AS __section;
SELECT * FROM legacy.vImportStatus ORDER BY MapTable;
