using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using FWU.Exam.Management.Web.Helpers;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>The internal marks of an exam in the core system's exam form columns.</summary>
public class CoreSystemInternalMarksExportTests
{
    private const int ScheduleId = 21;
    private const int OtherCollegeId = TestData.CollegeId + 1;

    private static CollegeAdminMarksService CreateService(TestDb db, TestUserContext user, TestAuditLogWriter audit) =>
        new(db.Context, user, new CollegeAdminSubjectAssignmentService(db.Context, user),
            new GradeCalculationService(db.Context), audit);

    private static void Seed(AppDbContext ctx)
    {
        TestData.SeedBase(ctx);
        ctx.CollegePrograms.Add(new CollegeProgram
        {
            Id = 1, TenantId = TestData.TenantId, CollegeId = TestData.CollegeId, ProgramId = TestData.ProgramId, IsActive = true
        });
        ctx.ExamSchedules.Add(TestData.Schedule(ScheduleId, 1, TestData.Regular,
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)), DateTime.UtcNow.AddDays(45)));
        ctx.ExamRegistrations.Add(Form(1, "8343196", RegistrationStatus.Registered));
        ctx.ExamRegistrations.Add(Form(2, "8343197", RegistrationStatus.Withheld));
        ctx.Colleges.Add(new College { Id = OtherCollegeId, Name = "Other College", Code = "ZZZ" });
        var elsewhere = Form(3, "8343198", RegistrationStatus.Registered);
        elsewhere.CollegeId = OtherCollegeId;
        ctx.ExamRegistrations.Add(elsewhere);
        ctx.ExamSubjectResults.Add(new ExamSubjectResult
        {
            Id = 1, TenantId = TestData.TenantId, ExamRegistrationId = 1, ExamTypeId = TestData.Regular,
            SubjectOfferingId = 101, ExamScheduleId = ScheduleId, ObtainedMarksTheoryInternal = 26f, IsActive = true
        });
    }

    private static ExamRegistration Form(int id, string symbol, RegistrationStatus status) => new()
    {
        Id = id, TenantId = TestData.TenantId, AcademicYearId = TestData.AcademicYearId, CollegeId = TestData.CollegeId,
        ProgramsId = TestData.ProgramId, ExamScheduleId = ScheduleId, RegistrationDate = DateTime.UtcNow,
        SymbolNumber = symbol, Status = status, IsActive = true
    };

    private static ExamMarksLedgerDto Ledger(params ExamMarksLedgerStudentDto[] students) => new()
    {
        ExamScheduleId = 7, ExamScheduleName = "UG 4th Sem 2026", ExamTypeId = 1, ExamTypeName = "Regular",
        AcademicYearName = "2024", ExamStartDate = new DateOnly(2026, 8, 1),
        ProgramCode = "L008", ProgramName = "B.Sc. CSIT", CollegeId = 16, CollegeCode = "SCH016", Students = [.. students]
    };

    private static ISheet Open(params ExamMarksLedgerDto[] ledgers)
    {
        // The driver the core system reads with looks for this sheet by name.
        var sheet = new HSSFWorkbook(new MemoryStream(CoreSystemInternalMarksExporter.Build(ledgers))).GetSheet("Sheet1");
        Assert.NotNull(sheet);
        return sheet;
    }

    /// <summary>The text of a cell, null when blank. Reading a number cell as text throws, so this also checks the cell is text.</summary>
    private static string? Cell(ISheet sheet, int row, string column)
    {
        var index = sheet.GetRow(0).Cells.Single(c => c.StringCellValue == column).ColumnIndex;
        return sheet.GetRow(row).GetCell(index)?.StringCellValue;
    }

    [Fact]
    public void Columns_AreTheCoreSystems_InItsOrder()
    {
        const string expected =
            "RegNo,SymbolNo,Name,CollegeCode,Gender,ExamType,ProgramCode,ProgramName,CenterCode," +
            "SUB1,IR1,SUB2,IR2,SUB3,IR3,SUB4,IR4,SUB5,IR5,SUB6,IR6,SUB7,IR7,SUB8,IR8,SUB9,IR9,SUB10,IR10,SUB11,IR11,SUB12,IR12," +
            "final1,final2,final3,final4,final5,final6,final7,final8,final9,final10,final11,final12," +
            "PR1,PR2,PR3,PR4,PR5,PR6,PR7,PR8,PR9,PR10,PR11,PR12,Batch";

        var sheet = Open(Ledger());

        Assert.Equal(expected, string.Join(",", sheet.GetRow(0).Cells.Select(c => c.StringCellValue)));
        Assert.Equal(0, sheet.LastRowNum);
    }

    [Fact]
    public void Row_HoldsTheStudentAndEachSubjectsInternalMark()
    {
        var sheet = Open(Ledger(new ExamMarksLedgerStudentDto
        {
            ExamRegistrationId = 501, RegistrationNo = "SC-2024-1-16-0001", FullName = "Test Student",
            ExamRollNo = "8343196", Gender = "Female", CenterCode = "SCH001", IntakeYearName = "2025",
            Subjects =
            [
                new ExamMarksLedgerMarksDto { SubjectCode = "CSIT.241", Internal = 19.5f, Theory = 40, Practical = 18 },
                new ExamMarksLedgerMarksDto { SubjectCode = "CSIT.242", InternalStatus = MarkStatus.NotQualified },
                new ExamMarksLedgerMarksDto { SubjectCode = "CSIT.243" },
                new ExamMarksLedgerMarksDto { SubjectCode = "CSIT.244", Internal = 0 },
                new ExamMarksLedgerMarksDto { SubjectCode = "CSIT.245", Internal = 7 }
            ]
        }));

        var expected = new Dictionary<string, string?>
        {
            ["RegNo"] = "SC-2024-1-16-0001", ["SymbolNo"] = "8343196", ["Name"] = "Test Student",
            ["CollegeCode"] = "SCH016", ["Gender"] = "Female", ["ExamType"] = "Regular",
            ["ProgramCode"] = "L008", ["ProgramName"] = "B.Sc. CSIT", ["CenterCode"] = "SCH001",
            ["Batch"] = "2026", // the exam's year outside Engineering
            ["SUB1"] = "CSIT.241", ["IR1"] = "19.5", ["IR2"] = "NQ",
            ["SUB3"] = "CSIT.243", ["IR3"] = null, // not entered is blank, never 0
            ["IR4"] = "00", ["IR5"] = "07",
            // Other marks are not internal marks.
            ["SUB6"] = null, ["final1"] = null, ["PR1"] = null
        };
        Assert.All(expected, e => Assert.Equal((e.Key, e.Value), (e.Key, Cell(sheet, 1, e.Key))));
    }

    [Fact]
    public void EngineeringSubject_WithAPractical_IsTwoSubjects_AndTheBatchIsTheIntake()
    {
        var ledger = Ledger(new ExamMarksLedgerStudentDto
        {
            RegistrationNo = "EG-1", IntakeYearName = "2025",
            Subjects =
            [
                new ExamMarksLedgerMarksDto { SubjectCode = "EX 242N", Internal = 18 },
                new ExamMarksLedgerMarksDto { SubjectCode = "CT 367" }
            ]
        });
        ledger.ProgramCode = "L117";
        ledger.Subjects =
        [
            new ExamMarksLedgerSubjectDto { SubjectCode = "EX 242N", HasTheory = true, HasInternal = true, HasPractical = true },
            new ExamMarksLedgerSubjectDto { SubjectCode = "CT 367", HasPractical = true }
        ];

        var sheet = Open(ledger);

        Assert.Equal(["EX242N", "18", "EX 242N", null, "CT 367", null],
            new[] { "SUB1", "IR1", "SUB2", "IR2", "SUB3", "IR3" }.Select(c => Cell(sheet, 1, c)));
        Assert.Equal("2025", Cell(sheet, 1, "Batch"));
        Assert.Equal("SCH016", Cell(sheet, 1, "CenterCode")); // no centre assigned: the college itself
    }

    [Theory]
    [InlineData("L092", "CE 368", true, true, "CE368|CE 368")]
    [InlineData("L117", "SH 366", true, false, "SH366")]
    [InlineData("L092", "CE367", false, true, "CE367")]
    [InlineData("L092", "SH1202", true, true, "SH1202")]     // new curriculum: one subject for both parts
    [InlineData("L117", "CT 4806", true, false, "CT 4806")]
    [InlineData("L117", "CE 482", true, false, "CE 482")]    // spaced in the core system although theory
    [InlineData("L092", "CE482", true, false, "CE482")]
    [InlineData("L003", "FMS 351N", true, true, "FMS 351N")] // not an Engineering program
    public void SubjectCodes_AreTheCoreSystems(string program, string code, bool main, bool practical, string expected) =>
        Assert.Equal(expected, string.Join("|", CoreSystemInternalMarksExporter.CoreSystemCodes(program, code, main, practical)));

    [Fact]
    public void MoreSubjectsThanTheLayoutHolds_IsRefused_NotCutOff()
    {
        var student = new ExamMarksLedgerStudentDto
        {
            RegistrationNo = "R-1", FullName = "Many Subjects",
            Subjects = [.. Enumerable.Range(1, 13).Select(n => new ExamMarksLedgerMarksDto { SubjectCode = $"S{n}" })]
        };

        var error = Assert.Throws<InvalidOperationException>(() => CoreSystemInternalMarksExporter.Build([Ledger(student)]));
        Assert.Contains("R-1", error.Message);
    }

    [Fact]
    public async Task Service_ReadsSavedInternalMarks_AndRecordsTheExport()
    {
        using var db = new TestDb(TestTenantContext.Standard(), Seed);
        var audit = new TestAuditLogWriter();

        var ledger = Assert.Single(await CreateService(db, MarksEntryTestSeed.CollegeAdmin(), audit)
            .GetInternalMarksForCoreSystemAsync(ScheduleId, TestData.CollegeId));

        var student = Assert.Single(ledger.Students); // the withheld form is left out
        Assert.Equal("8343196", student.ExamRollNo);
        Assert.Equal(26f, Assert.Single(student.Subjects).Internal);
        Assert.Single(audit.Entries, e => e.ActivityType == ActivityTypes.ResultExported);
        Assert.StartsWith("InternalMarks_", CoreSystemInternalMarksExporter.FileBaseName([ledger]));
    }

    [Fact]
    public async Task Service_KeepsACollegeAdminToTheirOwnCollege()
    {
        using var db = new TestDb(TestTenantContext.Standard(), Seed);
        var service = CreateService(db, MarksEntryTestSeed.CollegeAdmin(), new TestAuditLogWriter());

        // Another college's id in the request is ignored: the export is still their own college's.
        var other = await service.GetInternalMarksForCoreSystemAsync(ScheduleId, OtherCollegeId);
        Assert.Equal(TestData.CollegeId, Assert.Single(other).CollegeId);

        // So is asking for all colleges.
        var all = await service.GetInternalMarksForCoreSystemAsync(ScheduleId, null);
        Assert.Equal(TestData.CollegeId, Assert.Single(all).CollegeId);
    }

    [Fact]
    public async Task Service_RefusesAFacultyAdmin_ForACollegeOutsideTheFaculty()
    {
        using var db = new TestDb(TestTenantContext.Standard(), Seed);
        var user = new TestUserContext().WithUser("faculty-1", 1, null, [TestData.CollegeId + 1], [Role.FacultyAdmin]);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => CreateService(db, user, new TestAuditLogWriter())
            .GetInternalMarksForCoreSystemAsync(ScheduleId, TestData.CollegeId));
    }

    [Fact]
    public async Task Service_GivesAnExamOfficeEveryCollege_WithinItsScope()
    {
        const int facultyId = 1;
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            Seed(ctx);
            ctx.Faculties.Add(new Faculty { Id = facultyId, Name = "Science", OfficeCode = "SCI", TenantId = TestData.TenantId });
            ctx.Programs.Local.Single(p => p.Id == TestData.ProgramId).FacultyId = facultyId;
        });
        var super = new TestUserContext().WithUser("super-1", null, null, [], [Role.SuperAdmin]);
        var faculty = new TestUserContext().WithUser("faculty-1", facultyId, null, [TestData.CollegeId], [Role.FacultyAdmin]);
        var otherFaculty = new TestUserContext().WithUser("faculty-2", facultyId + 1, null, [TestData.CollegeId], [Role.FacultyAdmin]);

        var all = await CreateService(db, super, new TestAuditLogWriter()).GetInternalMarksForCoreSystemAsync(ScheduleId, null);
        Assert.Equal([TestData.CollegeId, OtherCollegeId], all.Select(l => l.CollegeId).Order());
        Assert.EndsWith("_AllColleges", CoreSystemInternalMarksExporter.FileBaseName(all));

        // A faculty admin gets the faculty's colleges, and only for the faculty's exams.
        var own = await CreateService(db, faculty, new TestAuditLogWriter()).GetInternalMarksForCoreSystemAsync(ScheduleId, null);
        Assert.Equal(TestData.CollegeId, Assert.Single(own).CollegeId);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => CreateService(db, otherFaculty, new TestAuditLogWriter())
            .GetInternalMarksForCoreSystemAsync(ScheduleId, null));
    }

    [Fact]
    public void SeveralColleges_AreOneSheet()
    {
        var first = Ledger(new ExamMarksLedgerStudentDto { RegistrationNo = "R-1" });
        var second = Ledger(new ExamMarksLedgerStudentDto { RegistrationNo = "R-2" });
        second.CollegeId = 1;
        second.CollegeCode = "SCH001";

        var sheet = Open(first, second);

        Assert.Equal("SCH016", Cell(sheet, 1, "CollegeCode"));
        Assert.Equal("R-2", Cell(sheet, 2, "RegNo"));
        Assert.Equal("SCH001", Cell(sheet, 2, "CollegeCode"));
        Assert.Equal(2, sheet.LastRowNum);
    }
}
