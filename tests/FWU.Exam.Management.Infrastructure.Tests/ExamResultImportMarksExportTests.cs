using ClosedXML.Excel;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Infrastructure.Data;
using FWU.Exam.Management.Web.Helpers;
using Microsoft.Extensions.Caching.Memory;
using QuestPDF.Infrastructure;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Exam marks export: every student's marks for one exam at one college, as an
/// Excel file in the result import layout or as a PDF ledger. A mark that has
/// not been entered is a blank cell, never 0.
/// </summary>
public class ExamResultImportMarksExportTests
{
    private const int ScheduleId = ResultImportSeed.ScheduleId;
    private const int FirstOfferingId = MarksEntryTestSeed.CurrentOfferingId;   // code SUB1
    private const int SecondOfferingId = ResultImportSeed.SecondOfferingId;    // code SUB2

    static ExamResultImportMarksExportTests() => QuestPDF.Settings.License = LicenseType.Community;

    /// <summary>
    /// Student 1 (roll R101) has SUB1 marked and SUB2 registered without marks;
    /// student 2 (roll R102) has SUB1 registered without marks and does not take SUB2.
    /// </summary>
    private static void SeedMarks(AppDbContext ctx)
    {
        ResultImportSeed.AddSecondSubject(ctx);

        var marked = ResultImportSeed.ExistingResult(id: 100, examRegistrationId: 1, theory: 45);
        marked.ObtainedMarksTheoryInternal = 18;
        ctx.ExamSubjectResults.Add(marked);
        ctx.ExamSubjectResults.Add(Registered(101, examRegistrationId: 1, SecondOfferingId));
        ctx.ExamSubjectResults.Add(Registered(102, examRegistrationId: 2, FirstOfferingId));
    }

    /// <summary>A subject result row as registering creates it: no marks yet.</summary>
    private static ExamSubjectResult Registered(int id, int examRegistrationId, int offeringId) =>
        MarksEntryTestSeed.PinnedResult(id, examRegistrationId, offeringId, ScheduleId, TestData.Partial, theory: true);

    [Fact]
    public async Task Excel_UsesTheImportLayout_AndLeavesMarksNotEnteredBlank()
    {
        using var db = ExamResultImportTests.CreateDb(SeedMarks);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());

        var file = await service.ExportExamMarksExcelAsync(ScheduleId, TestData.CollegeId);

        using var workbook = new XLWorkbook(new MemoryStream(file.Content));
        var ws = Assert.Single(workbook.Worksheets);
        Assert.Equal("Results", ws.Name);

        var headers = Enumerable.Range(1, ResultImportWideHeaders.Required.Length)
            .Select(column => ws.Cell(1, column).GetString())
            .ToArray();
        Assert.Equal(ResultImportWideHeaders.Required, headers);
        Assert.Equal(3, ws.LastRowUsed()!.RowNumber());

        // Student 1: SUB1 marked, SUB2 registered but not marked.
        Assert.Equal("R101", Cell(ws, 2, "Exam Roll No").GetString());
        Assert.Equal("REG1", Cell(ws, 2, "Registration No").GetString());
        Assert.Equal("Test Student", Cell(ws, 2, "Student Name").GetString());
        Assert.Equal(ExamResultImportTests.TestCollegeCode, Cell(ws, 2, "Code").GetString());
        Assert.Equal(ExamResultImportTests.TestGender, Cell(ws, 2, "Gender").GetString());
        Assert.Equal("Partial", Cell(ws, 2, "Type").GetString());
        Assert.Equal("SUB1", Cell(ws, 2, "SUB1").GetString());
        Assert.Equal(45d, Cell(ws, 2, "TH1").GetDouble());
        Assert.Equal(18d, Cell(ws, 2, "IR1").GetDouble());
        Assert.True(Cell(ws, 2, "PR1").IsEmpty());
        Assert.Equal(63d, Cell(ws, 2, "T1").GetDouble());
        Assert.Equal("S", Cell(ws, 2, "G1").GetString());
        Assert.Equal("SUB2", Cell(ws, 2, "SUB2").GetString());
        Assert.True(Cell(ws, 2, "TH2").IsEmpty());
        Assert.True(Cell(ws, 2, "IR2").IsEmpty());
        Assert.True(Cell(ws, 2, "T2").IsEmpty());
        Assert.Equal("", Cell(ws, 2, "G2").GetString());
        Assert.Equal(63d, Cell(ws, 2, "Total").GetDouble());

        // Student 2: SUB1 registered but not marked; no SUB2 at all.
        Assert.Equal("R102", Cell(ws, 3, "Exam Roll No").GetString());
        Assert.Equal(ExamResultImportTests.TestCollegeCode, Cell(ws, 3, "Code").GetString());
        Assert.Equal(ExamResultImportTests.TestGender, Cell(ws, 3, "Gender").GetString());
        Assert.Equal("SUB1", Cell(ws, 3, "SUB1").GetString());
        Assert.True(Cell(ws, 3, "TH1").IsEmpty());
        Assert.True(Cell(ws, 3, "T1").IsEmpty());
        Assert.Equal("", Cell(ws, 3, "SUB2").GetString());
        Assert.True(Cell(ws, 3, "Total").IsEmpty());

        Assert.StartsWith("Marks_", file.FileBaseName);
    }

    [Fact]
    public async Task Excel_ListsAStudentWithNoSubjectRows()
    {
        using var db = ExamResultImportTests.CreateDb(ctx => ctx.ExamSubjectResults.Add(
            ResultImportSeed.ExistingResult(id: 100, examRegistrationId: 1, theory: 45)));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());

        var file = await service.ExportExamMarksExcelAsync(ScheduleId, TestData.CollegeId);

        using var workbook = new XLWorkbook(new MemoryStream(file.Content));
        var ws = workbook.Worksheet(1);
        Assert.Equal(3, ws.LastRowUsed()!.RowNumber());
        Assert.Equal("R102", Cell(ws, 3, "Exam Roll No").GetString());
        Assert.Equal("", Cell(ws, 3, "SUB1").GetString());
    }

    [Fact]
    public async Task Excel_WithEveryMarkEntered_CanBeImportedAgain()
    {
        using var db = ExamResultImportTests.CreateDb(ctx => ctx.ExamSubjectResults.Add(
            ResultImportSeed.ExistingResult(id: 100, examRegistrationId: 1, theory: 42)));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());

        var file = await service.ExportExamMarksExcelAsync(ScheduleId, TestData.CollegeId);

        // Leave out the student without subjects: such a row has nothing to import.
        using var workbook = new XLWorkbook(new MemoryStream(file.Content));
        workbook.Worksheet(1).Row(3).Delete();
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;

        var validation = await ExamResultImportTests.ValidateAsync(
            service, stream, allowUpdate: true, scheduleId: null, offeringId: null);

        Assert.True(validation.Success, string.Join("; ", validation.Errors.Select(e => e.Message)));
        var row = Assert.Single(validation.Rows);
        Assert.Equal(42f, row.TheoryMarks);
        Assert.Equal(ScheduleId, row.ExamScheduleId);
        Assert.Equal(FirstOfferingId, row.SubjectOfferingId);
    }

    [Fact]
    public async Task Ledger_OrdersStudentsByRoll_AndCountsSubjectsWithoutMarks()
    {
        using var db = ExamResultImportTests.CreateDb(SeedMarks);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var audit = new TestAuditLogWriter();
        var service = ExamResultImportTests.CreateService(db, cache, audit);

        var ledger = await service.GetExamMarksLedgerForPdfAsync(ScheduleId, TestData.CollegeId);

        Assert.Equal(["SUB1", "SUB2"], ledger.Subjects.Select(s => s.SubjectCode));
        Assert.Equal(["R101", "R102"], ledger.Students.Select(s => s.ExamRollNo));
        Assert.Equal(3, ledger.SubjectEntries);
        Assert.Equal(2, ledger.SubjectsWithoutMarks);

        var first = ledger.Students[0];
        Assert.Equal(63f, first.For("SUB1")!.Total);
        Assert.Null(first.For("SUB2")!.Total);
        Assert.Null(first.Remark); // SUB2 has no result yet
        Assert.Null(ledger.Students[1].For("SUB2"));
        Assert.Null(ledger.Students[1].Total);

        var entry = Assert.Single(audit.Entries, e => e.ActivityType == ActivityTypes.ResultExported);
        Assert.Contains("\"format\":\"PDF\"", entry.DetailsJson);
        Assert.Equal(ScheduleId.ToString(), entry.EntityId);
    }

    [Fact]
    public async Task Ledger_Remark_IsFailWhenASubjectFailed_AndPassWhenAllPassed()
    {
        using var db = ExamResultImportTests.CreateDb(ctx =>
        {
            ResultImportSeed.AddSecondSubject(ctx);
            ctx.ExamSubjectResults.Add(ResultImportSeed.ExistingResult(id: 100, examRegistrationId: 1, theory: 45));
            var failed = ResultImportSeed.ExistingResult(id: 101, examRegistrationId: 1, theory: 10);
            failed.SubjectOfferingId = SecondOfferingId;
            failed.Remarks = "Fail";
            ctx.ExamSubjectResults.Add(failed);
            ctx.ExamSubjectResults.Add(ResultImportSeed.ExistingResult(id: 102, examRegistrationId: 2, theory: 50));
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());

        var ledger = await service.GetExamMarksLedgerForPdfAsync(ScheduleId, TestData.CollegeId);

        Assert.Equal("Fail", ledger.Students[0].Remark);
        Assert.Equal("Pass", ledger.Students[1].Remark);
    }

    [Fact]
    public async Task Ledger_KeepsMarks_WhenTheSubjectsCatalogueEntryBelongsToAnotherOffice()
    {
        // The EMIS import left Engineering marks on subjects whose catalogue entry is the
        // Controller Office's. The office filter hides that entry from the Engineering
        // office; the marks, and the subject's code and name, must still be exported.
        using var db = ExamResultImportTests.CreateDb(ctx =>
        {
            ctx.Tenants.Add(new Domain.Entities.Tenant
            {
                Id = 2,
                Name = "Other Office",
                OfficeCode = "OTH",
                ContactNumber = "000",
                Address = "Kathmandu",
                Email = "o@o.com",
                TenantType = Domain.Enums.TenantType.Standard,
                IsActive = true
            });
            ResultImportSeed.AddSecondSubject(ctx);
            ctx.SubjectCatalogs.Local.Single(c => c.Id == 2).TenantId = 2;

            ctx.ExamSubjectResults.Add(ResultImportSeed.ExistingResult(id: 100, examRegistrationId: 1, theory: 45));
            var otherOffice = ResultImportSeed.ExistingResult(id: 101, examRegistrationId: 1, theory: 33);
            otherOffice.SubjectOfferingId = SecondOfferingId;
            ctx.ExamSubjectResults.Add(otherOffice);
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());

        var ledger = await service.GetExamMarksLedgerForPdfAsync(ScheduleId, TestData.CollegeId);

        Assert.Equal(["SUB1", "SUB2"], ledger.Subjects.Select(s => s.SubjectCode));
        Assert.Equal(ResultImportSeed.SecondSubjectName, ledger.Subjects[1].SubjectName);
        Assert.Equal(33f, ledger.Students[0].For("SUB2")!.Theory);
        Assert.Equal(2, ledger.SubjectEntries);
    }

    [Fact]
    public async Task AFinishedExam_IsListedAndExported()
    {
        // An exam stops being active when its application window closes, before
        // marks are entered; the export must still find it.
        using var db = ExamResultImportTests.CreateDb(ctx =>
        {
            SeedMarks(ctx);
            ctx.ExamSchedules.Local.Single(es => es.Id == ScheduleId).IsActive = false;
        });
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());

        var exam = Assert.Single(await service.GetExamsForMarksExportAsync(TestData.CollegeId));
        Assert.Equal(ScheduleId, exam.Id);
        Assert.Equal(TestData.AcademicYearId, exam.AcademicYearId);
        Assert.Equal(TestData.LevelId, exam.LevelId);

        var ledger = await service.GetExamMarksLedgerForPdfAsync(ScheduleId, TestData.CollegeId);
        Assert.Equal(2, ledger.Students.Count);
    }

    [Fact]
    public async Task ExamList_IsEmpty_ForACollegeWithoutForms_AndForAnotherFaculty()
    {
        using var db = ExamResultImportTests.CreateDb(SeedMarks);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var office = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(),
            ResultImportSeed.FacultyAdmin(collegeIds: [TestData.CollegeId, TestData.CollegeId + 1]));
        var otherFaculty = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(),
            ResultImportSeed.FacultyAdmin(facultyId: 98));

        Assert.Empty(await office.GetExamsForMarksExportAsync(TestData.CollegeId + 1));
        Assert.Empty(await otherFaculty.GetExamsForMarksExportAsync(TestData.CollegeId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), ResultImportSeed.CollegeAdmin())
                .GetExamsForMarksExportAsync(TestData.CollegeId));
    }

    [Fact]
    public async Task SuperAdmin_CollegeList_ComesFromTheFacultysForms()
    {
        using var db = ExamResultImportTests.CreateDb(SeedMarks);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var superAdmin = new TestUserContext().WithUser(
            ResultImportSeed.AdminUserId, null, null, [], [Domain.Constants.Role.SuperAdmin]);
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter(), superAdmin);

        var college = Assert.Single(await service.GetCollegesForMarksExportAsync(ResultImportSeed.FacultyId));
        Assert.Equal(TestData.CollegeId, college.Id);
        Assert.Empty(await service.GetCollegesForMarksExportAsync(98));
        Assert.Empty(await service.GetCollegesForMarksExportAsync(null));
    }

    [Fact]
    public async Task FacultyAdmin_CollegeList_IsTheFacultysColleges()
    {
        using var db = ExamResultImportTests.CreateDb(SeedMarks);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());

        var college = Assert.Single(await service.GetCollegesForMarksExportAsync(98));
        Assert.Equal(TestData.CollegeId, college.Id);
    }

    [Fact]
    public async Task CollegeAdmin_IsRefused()
    {
        using var db = ExamResultImportTests.CreateDb(SeedMarks);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var audit = new TestAuditLogWriter();
        var service = ExamResultImportTests.CreateService(db, cache, audit, ResultImportSeed.CollegeAdmin());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.ExportExamMarksExcelAsync(ScheduleId, TestData.CollegeId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.GetExamMarksLedgerForPdfAsync(ScheduleId, TestData.CollegeId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.GetExamMarksLedgerForCoreSystemAsync(ScheduleId, TestData.CollegeId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.GetCollegesForMarksExportAsync(ResultImportSeed.FacultyId));
        Assert.Empty(audit.Entries);
    }

    [Fact]
    public async Task FacultyAdmin_OfAnotherFaculty_FindsNoExam()
    {
        using var db = ExamResultImportTests.CreateDb(SeedMarks);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(
            db, cache, new TestAuditLogWriter(), ResultImportSeed.FacultyAdmin(facultyId: 98));

        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => service.ExportExamMarksExcelAsync(ScheduleId, TestData.CollegeId));
    }

    [Fact]
    public async Task FacultyAdmin_CannotExportACollegeOutsideTheFaculty()
    {
        using var db = ExamResultImportTests.CreateDb(SeedMarks);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(
            db, cache, new TestAuditLogWriter(), ResultImportSeed.FacultyAdmin(collegeIds: [TestData.CollegeId + 1]));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.ExportExamMarksExcelAsync(ScheduleId, TestData.CollegeId));
    }

    [Fact]
    public async Task Template_LeavesTheSubjectTotalBlank_WhenNoMarkIsEntered()
    {
        using var db = ExamResultImportTests.CreateDb();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());

        var bytes = await service.DownloadTemplateAsync(ScheduleId, FirstOfferingId, TestData.CollegeId);

        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var ws = workbook.Worksheet(1);
        Assert.Equal("SUB1", Cell(ws, 2, "SUB1").GetString());
        Assert.True(Cell(ws, 2, "T1").IsEmpty());
    }

    [Fact]
    public async Task Pdf_IsBuilt_FromTheLedger()
    {
        using var db = ExamResultImportTests.CreateDb(SeedMarks);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = ExamResultImportTests.CreateService(db, cache, new TestAuditLogWriter());
        var ledger = await service.GetExamMarksLedgerForPdfAsync(ScheduleId, TestData.CollegeId);

        var pdf = ExamMarksLedgerPdfExporter.Build(ledger);

        Assert.True(pdf.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void Pdf_IsBuilt_ForAnExamWithManySubjects_AndForOneWithNone()
    {
        var subjects = Enumerable.Range(1, 20)
            .Select(n => new ExamMarksLedgerSubjectDto
            {
                SubjectCode = $"S{n:00}",
                SubjectName = $"Subject number {n} with a rather long name for the header",
                HasTheory = true,
                HasInternal = true,
                HasPractical = n % 2 == 0,
                TheoryFullMark = 60,
                InternalFullMark = 40,
                PracticalFullMark = 25
            })
            .ToList();

        var student = new ExamMarksLedgerStudentDto
        {
            ExamRegistrationId = 1,
            RegistrationNo = "REG-1",
            FullName = "A Student With A Long Name",
            ExamRollNo = "1001",
            Subjects = subjects
                .Select((s, i) => new ExamMarksLedgerMarksDto
                {
                    SubjectCode = s.SubjectCode,
                    Theory = i % 3 == 0 ? null : 40.5f,
                    Internal = 30,
                    Grade = i % 3 == 0 ? null : "B+"
                })
                .ToList()
        };

        var ledger = new ExamMarksLedgerDto
        {
            ExamScheduleName = "BSc 1st Semester Regular 2081",
            CollegeName = "Test College",
            Subjects = subjects,
            Students = Enumerable.Range(0, 60).Select(_ => student).ToList()
        };

        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(ExamMarksLedgerPdfExporter.Build(ledger), 0, 4));

        var empty = new ExamMarksLedgerDto { ExamScheduleName = "Empty", CollegeName = "Test College" };
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(ExamMarksLedgerPdfExporter.Build(empty), 0, 4));
    }

    [Fact]
    public void Pdf_SplitsSubjectsThatDoNotFitAcrossOnePage()
    {
        var subjects = Enumerable.Range(1, 5)
            .Select(n => new ExamMarksLedgerSubjectDto { SubjectCode = $"S{n}", HasTheory = true })
            .ToList();

        // Each theory-only subject is TH + T + G = 19 + 19 + 16 = 54 points wide.
        var panels = ExamMarksLedgerPdfExporter.SplitIntoPanels(subjects, room: 130);

        Assert.Equal([2, 2, 1], panels.Select(p => p.Count));
        Assert.Equal(subjects, panels.SelectMany(p => p));
        Assert.Single(ExamMarksLedgerPdfExporter.SplitIntoPanels([], room: 130));
    }

    [Fact]
    public async Task CoreSystemFile_ListsFormsAndSubjectMarks_InTheEmisLayout()
    {
        using var db = ExamResultImportTests.CreateDb(SeedMarks);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var audit = new TestAuditLogWriter();
        var service = ExamResultImportTests.CreateService(db, cache, audit);

        var ledger = await service.GetExamMarksLedgerForCoreSystemAsync(ScheduleId, TestData.CollegeId);
        using var workbook = new XLWorkbook(new MemoryStream(CoreSystemMarksExporter.Build(ledger)));

        Assert.Equal(
            [CoreSystemMarksExporter.FormsSheetName, CoreSystemMarksExporter.MarksSheetName, CoreSystemMarksExporter.NotesSheetName],
            workbook.Worksheets.Select(ws => ws.Name));

        // One row per exam form, keyed by codes the core system shares.
        var forms = workbook.Worksheet(CoreSystemMarksExporter.FormsSheetName);
        Assert.Equal(CoreSystemMarksExporter.FormColumns, Headers(forms));
        Assert.Equal(3, forms.LastRowUsed()!.RowNumber());
        Assert.Equal("1", Cell(forms, 2, "SourceFormId").GetString());
        Assert.Equal("REG1", Cell(forms, 2, "RegistrationNo").GetString());
        Assert.Equal("Test Student", Cell(forms, 2, "StudentName").GetString());
        Assert.Equal("BCA", Cell(forms, 2, "ProgramCode").GetString());
        Assert.Equal(ExamResultImportTests.TestCollegeCode, Cell(forms, 2, "CollegeCode").GetString());
        Assert.Equal("2081", Cell(forms, 2, "AcademicYear").GetString());
        Assert.Equal("I", Cell(forms, 2, "Year").GetString());
        Assert.Equal("I", Cell(forms, 2, "Part").GetString());
        Assert.Equal("2", Cell(forms, 2, "ExamTypeID").GetString());
        Assert.Equal("Partial", Cell(forms, 2, "ExamType").GetString());
        Assert.Equal("R101", Cell(forms, 2, "ExamRollNo").GetString());
        Assert.Equal("1", Cell(forms, 2, "IsBack").GetString());       // a partial exam is a back paper
        Assert.Equal("0", Cell(forms, 2, "IsResultConfirm").GetString());
        Assert.Equal("", Cell(forms, 2, "ResultStatus").GetString());  // nothing published
        Assert.Equal("2", Cell(forms, 2, "SubjectCount").GetString());
        Assert.Equal("R102", Cell(forms, 3, "ExamRollNo").GetString());
        Assert.Equal("1", Cell(forms, 3, "SubjectCount").GetString());

        // One row per form and subject; a mark not entered is a blank cell, never 0.
        var marks = workbook.Worksheet(CoreSystemMarksExporter.MarksSheetName);
        Assert.Equal(CoreSystemMarksExporter.MarksColumns, Headers(marks));
        Assert.Equal(4, marks.LastRowUsed()!.RowNumber());
        Assert.Equal("1", Cell(marks, 2, "SourceFormId").GetString());
        Assert.Equal("REG1", Cell(marks, 2, "RegistrationNo").GetString());
        Assert.Equal("R101", Cell(marks, 2, "ExamRollNo").GetString());
        Assert.Equal("SUB1", Cell(marks, 2, "SubjectCode").GetString());
        Assert.Equal("Subject 1", Cell(marks, 2, "SubjectName").GetString());
        Assert.Equal("45", Cell(marks, 2, "ObtainedMarks").GetString());
        Assert.Equal("18", Cell(marks, 2, "InternalMarks").GetString());
        Assert.True(Cell(marks, 2, "PracticalMarks").IsEmpty());
        Assert.Equal(XLDataType.Text, Cell(marks, 2, "ObtainedMarks").DataType);
        Assert.Equal("S", Cell(marks, 2, "GradeLetter").GetString());
        Assert.Equal("SUB2", Cell(marks, 3, "SubjectCode").GetString());
        Assert.True(Cell(marks, 3, "ObtainedMarks").IsEmpty());
        Assert.Equal("R102", Cell(marks, 4, "ExamRollNo").GetString());
        Assert.Equal("SUB1", Cell(marks, 4, "SubjectCode").GetString());

        var entry = Assert.Single(audit.Entries, e => e.ActivityType == ActivityTypes.ResultExported);
        Assert.Contains("\"format\":\"Core system\"", entry.DetailsJson);
        Assert.StartsWith("CoreSystemMarks_", CoreSystemMarksExporter.FileBaseName(ledger));
        Assert.DoesNotContain("Marks_Marks_", CoreSystemMarksExporter.FileBaseName(ledger));
    }

    [Fact]
    public void CoreSystemFile_WritesTokensResultsAndDates_AsTheEmisWritesThem()
    {
        var published = new ExamMarksLedgerStudentDto
        {
            ExamRegistrationId = 501,
            RegistrationNo = "EG-2023-1-99-0001",
            FullName = "Made Here",
            ExamRollNo = "8240101",
            HasPublishedResult = true,
            PublishedSgpa = "3.2",
            StudentResult = "Fail",
            IsResultConfirmed = true,
            ResultConfirmedDate = new DateTime(2026, 12, 1, 4, 30, 0, DateTimeKind.Utc),
            Subjects =
            [
                new ExamMarksLedgerMarksDto
                {
                    SubjectCode = "CE 451", TheoryStatus = Domain.Enums.MarkStatus.Absent,
                    Internal = 17.5f, Grade = "Abs", GradePoint = 0m
                },
                new ExamMarksLedgerMarksDto
                {
                    SubjectCode = "CE 452", Theory = 52, Practical = 7, PracticalStatus = Domain.Enums.MarkStatus.Normal,
                    Grade = "B+", GradePoint = 3.3m
                }
            ]
        };

        // Carried over from the EMIS and not published here: its own year, part, result and time stand.
        var carried = new ExamMarksLedgerStudentDto
        {
            ExamRegistrationId = 502,
            RegistrationNo = "EG-2019-1-99-0002",
            FullName = "Carried Over",
            ExamRollNo = "8240102",
            IsLegacyForm = true,
            LegacyYear = "III",
            LegacyPart = "II",
            LegacyResultStatus = "Pass",
            Sgpa = 3.456m,
            StudentResult = "Fail",
            IsBack = true,
            ResultConfirmedDate = new DateTime(2025, 9, 3, 8, 45, 43),
            Subjects =
            [
                // The EMIS grades by the mark: its own point stands over the letter's.
                new ExamMarksLedgerMarksDto
                {
                    SubjectCode = "CE 451", Theory = 9, Internal = 12,
                    Grade = "C-", GradePoint = 1.7m, LegacyGradePoint = 2.36m
                }
            ]
        };

        var ledger = new ExamMarksLedgerDto
        {
            ExamScheduleId = 13029,
            ExamScheduleName = "UG BE(Civil) 8th Sem Regular exam 2026",
            ExamTypeId = 1,
            ExamTypeName = "Regular",
            AcademicYearName = "2023",
            ProgramCode = "L092",
            SemesterNumber = 8,
            CollegeCode = "SCH099",
            Subjects =
            [
                new ExamMarksLedgerSubjectDto { SubjectCode = "CE 451", SubjectName = "Estimating" },
                new ExamMarksLedgerSubjectDto { SubjectCode = "CE 452", SubjectName = "Hydropower" }
            ],
            Students = [published, carried]
        };

        using var workbook = new XLWorkbook(new MemoryStream(CoreSystemMarksExporter.Build(ledger)));
        var forms = workbook.Worksheet(CoreSystemMarksExporter.FormsSheetName);
        var marks = workbook.Worksheet(CoreSystemMarksExporter.MarksSheetName);

        Assert.Equal("IV", Cell(forms, 2, "Year").GetString());
        Assert.Equal("II", Cell(forms, 2, "Part").GetString());
        Assert.Equal("0", Cell(forms, 2, "IsBack").GetString());
        Assert.Equal("3.20", Cell(forms, 2, "SGPA").GetString());
        Assert.Equal("Fail", Cell(forms, 2, "ResultStatus").GetString());
        Assert.Equal("1", Cell(forms, 2, "IsResultConfirm").GetString());
        Assert.Equal("12/01/2026 10:15:00 AM", Cell(forms, 2, "ResultConfirmDate").GetString()); // 04:30 UTC

        Assert.Equal("III", Cell(forms, 3, "Year").GetString());
        Assert.Equal("II", Cell(forms, 3, "Part").GetString());
        Assert.Equal("1", Cell(forms, 3, "IsBack").GetString());
        Assert.Equal("3.46", Cell(forms, 3, "SGPA").GetString());
        Assert.Equal("Pass", Cell(forms, 3, "ResultStatus").GetString());
        Assert.Equal("09/03/2025 8:45:43 AM", Cell(forms, 3, "ResultConfirmDate").GetString());
        Assert.Equal("1", Cell(forms, 3, "SubjectCount").GetString());

        Assert.Equal(4, marks.LastRowUsed()!.RowNumber());
        Assert.Equal("Abs", Cell(marks, 2, "ObtainedMarks").GetString());
        Assert.Equal("17.5", Cell(marks, 2, "InternalMarks").GetString());
        Assert.Equal("Abs", Cell(marks, 2, "GradeLetter").GetString());
        Assert.Equal("0.00", Cell(marks, 2, "GradePoint").GetString());
        Assert.Equal("Estimating", Cell(marks, 2, "SubjectName").GetString());
        Assert.Equal("52", Cell(marks, 3, "ObtainedMarks").GetString());
        Assert.Equal("07", Cell(marks, 3, "PracticalMarks").GetString()); // a whole mark under 10 is two digits
        Assert.Equal("3.30", Cell(marks, 3, "GradePoint").GetString());
        Assert.Equal("IV", Cell(marks, 3, "Year").GetString());
        Assert.Equal("L092", Cell(marks, 3, "ProgramCode").GetString());

        Assert.Equal("8240102", Cell(marks, 4, "ExamRollNo").GetString());
        Assert.Equal("III", Cell(marks, 4, "Year").GetString());
        Assert.Equal("09", Cell(marks, 4, "ObtainedMarks").GetString());
        Assert.Equal("12", Cell(marks, 4, "InternalMarks").GetString());
        Assert.Equal("2.36", Cell(marks, 4, "GradePoint").GetString());
    }

    [Theory]
    [InlineData(1, "I", "I")]
    [InlineData(2, "I", "II")]
    [InlineData(3, "II", "I")]
    [InlineData(8, "IV", "II")]
    [InlineData(9, "V", "I")]
    [InlineData(null, "", "")]
    [InlineData(0, "", "")]
    public void CoreSystemFile_YearAndPart_ComeFromTheSemesterNumber(int? semester, string year, string part)
    {
        Assert.Equal((year, part), CoreSystemMarksExporter.YearPart(semester));
    }

    [Fact]
    public void CoreSystemFile_IsBuilt_ForAnExamWithoutStudents()
    {
        var empty = new ExamMarksLedgerDto { ExamScheduleName = "Empty", CollegeName = "Test College" };

        using var workbook = new XLWorkbook(new MemoryStream(CoreSystemMarksExporter.Build(empty)));

        Assert.Equal(1, workbook.Worksheet(CoreSystemMarksExporter.FormsSheetName).LastRowUsed()!.RowNumber());
        Assert.Equal(1, workbook.Worksheet(CoreSystemMarksExporter.MarksSheetName).LastRowUsed()!.RowNumber());
    }

    private static string[] Headers(IXLWorksheet ws) =>
        Enumerable.Range(1, ws.LastColumnUsed()!.ColumnNumber())
            .Select(column => ws.Cell(1, column).GetString())
            .ToArray();

    [Theory]
    [InlineData("M.Ed. Sem 4 Regular 2025 (SCH016)", "SCH016", 16, "Marks_M.Ed. Sem 4 Regular 2025 (SCH016)")]
    [InlineData("BCA Sem 1 Regular 2081", "CLG", 1, "Marks_BCA Sem 1 Regular 2081_CLG")]
    [InlineData("BCA Sem 1 Regular 2081", null, 7, "Marks_BCA Sem 1 Regular 2081_College7")]
    public void FileName_NamesTheCollegeOnce(string exam, string? collegeCode, int collegeId, string expected)
    {
        var ledger = new ExamMarksLedgerDto { ExamScheduleName = exam, CollegeCode = collegeCode, CollegeId = collegeId };

        Assert.Equal(expected, ledger.FileBaseName);
    }

    private static IXLCell Cell(IXLWorksheet ws, int row, string header)
    {
        for (var column = 1; column <= ws.LastColumnUsed()!.ColumnNumber(); column++)
        {
            if (ws.Cell(1, column).GetString() == header)
                return ws.Cell(row, column);
        }

        throw new InvalidOperationException($"Column '{header}' not found.");
    }
}
