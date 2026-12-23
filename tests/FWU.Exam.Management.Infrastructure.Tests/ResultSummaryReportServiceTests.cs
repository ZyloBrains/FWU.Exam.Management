using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// FWUEMIS parity P6: the result summary (VwResultSummary) counts, per exam schedule and
/// college, the cleared exam forms, the published results (appeared), passed, failed and
/// the forms still pending, within the signed-in user's scope.
/// </summary>
public class ResultSummaryReportServiceTests
{
    private const int PartialScheduleId = 21;
    private const int RegularScheduleId = 22;
    private const int OtherCollegeId = 2;

    private static TestUserContext SuperAdmin() =>
        new TestUserContext().WithUser("admin", null, null, [], [Role.SuperAdmin]);

    private static TestUserContext CollegeAdminOf(int collegeId) =>
        new TestUserContext().WithUser("clg-admin", null, collegeId, [], [Role.CollegeAdmin]);

    private static ResultSummaryReportService Service(TestDb db, TestUserContext? user = null) =>
        new(db.Context, user ?? SuperAdmin());

    private static ExamRegistration Form(int id, int scheduleId, RegistrationStatus status, int collegeId = TestData.CollegeId)
    {
        var form = TestData.ExamRegistration(id, scheduleId, voucherId: 0);
        form.ApplicationVoucherId = null;
        form.Status = status;
        form.CollegeId = collegeId;
        form.SymbolNumber = $"SYM{id}";
        return form;
    }

    private static ResultRecord Record(int scheduleId, string? result, int collegeId = TestData.CollegeId, int examTypeId = TestData.Partial) => new()
    {
        TenantId = TestData.TenantId,
        AcademicYearId = TestData.AcademicYearId,
        ProgramsId = TestData.ProgramId,
        ExamTypeId = examTypeId,
        CollegeId = collegeId,
        Year = "1",
        Part = "1",
        RegistrationNumber = "REG",
        SymbolNumber = Guid.NewGuid().ToString("N")[..8],
        DateOfBirthBs = "2050-01-01",
        ExamScheduleId = scheduleId,
        ResultRecordMasterId = 0,
        Result = result
    };

    /// <summary>
    /// Two schedules of the test program: a partial exam (21) with four forms, three cleared
    /// (one withheld), three published results (two passed, one failed, with odd casing),
    /// and a regular exam (22) with one cleared form and no result yet. A second college
    /// has a cleared form and a passed result on the partial exam.
    /// </summary>
    private static TestDb Seed() => new(TestTenantContext.Standard(), ctx =>
    {
        TestData.SeedBase(ctx);
        ctx.Colleges.Add(new College
        {
            Id = OtherCollegeId,
            Code = "CLG2",
            Name = "Other College",
            Email = "o@c.com",
            PrincipalName = "Principal",
            PrincipalContactNumber = "000",
            CollegeTypeId = 1,
            IsActive = true
        });

        ctx.ExamSchedules.Add(TestData.Schedule(PartialScheduleId, 1, TestData.Partial, DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-1)), null));
        ctx.ExamSchedules.Add(TestData.Schedule(RegularScheduleId, 2, TestData.Regular, DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-1)), null));

        ctx.ExamRegistrations.AddRange(
            Form(1, PartialScheduleId, RegistrationStatus.CollegeVerified),
            Form(2, PartialScheduleId, RegistrationStatus.Registered),
            Form(3, PartialScheduleId, RegistrationStatus.AdminVerified),
            Form(4, PartialScheduleId, RegistrationStatus.Withheld),
            Form(5, PartialScheduleId, RegistrationStatus.Rejected),
            Form(6, PartialScheduleId, RegistrationStatus.Pending),
            Form(7, RegularScheduleId, RegistrationStatus.CollegeVerified),
            Form(8, PartialScheduleId, RegistrationStatus.CollegeVerified, OtherCollegeId));

        ctx.ResultRecords.AddRange(
            Record(PartialScheduleId, "Pass"),
            Record(PartialScheduleId, " pass "),
            Record(PartialScheduleId, "Fail"),
            Record(PartialScheduleId, "Pass", OtherCollegeId));
    });

    [Fact]
    public async Task Build_CountsFormsAppearedPassedFailedAndPending_PerScheduleAndCollege()
    {
        using var db = Seed();

        var report = await Service(db).BuildAsync(new ResultSummaryFilterDto());

        Assert.Equal(3, report.Rows.Count);

        var partial = report.Rows.Single(r => r.ExamScheduleId == PartialScheduleId && r.CollegeId == TestData.CollegeId);
        Assert.Equal(3, partial.Forms);
        Assert.Equal(3, partial.Appeared);
        Assert.Equal(2, partial.Passed);
        Assert.Equal(1, partial.Failed);
        Assert.Equal(0, partial.Pending);
        Assert.Equal(66.67m, partial.PassPercent);
        Assert.Equal("Partial", partial.ExamTypeName);
        Assert.Equal("2081", partial.AcademicYearName);
        Assert.Equal("Bachelor", partial.LevelName);
        Assert.Equal("Bachelor in Computer Application", partial.ProgramName);
        Assert.Equal("CLG", partial.CollegeCode);
        Assert.Equal("Test College", partial.CollegeName);

        var regular = report.Rows.Single(r => r.ExamScheduleId == RegularScheduleId);
        Assert.Equal(1, regular.Forms);
        Assert.Equal(0, regular.Appeared);
        Assert.Equal(1, regular.Pending);
        Assert.Null(regular.PassPercent);

        var other = report.Rows.Single(r => r.CollegeId == OtherCollegeId);
        Assert.Equal(1, other.Forms);
        Assert.Equal(1, other.Passed);
        Assert.Equal("Other College", other.CollegeName);
    }

    [Fact]
    public async Task Build_DoesNotCountWithheldRejectedOrPendingForms()
    {
        using var db = Seed();

        var report = await Service(db).BuildAsync(new ResultSummaryFilterDto());

        // Six forms exist at the test college on the partial exam; only the three cleared ones count.
        var partial = report.Rows.Single(r => r.ExamScheduleId == PartialScheduleId && r.CollegeId == TestData.CollegeId);
        Assert.Equal(3, partial.Forms);
    }

    [Fact]
    public async Task Build_FiltersByExamType()
    {
        using var db = Seed();

        var report = await Service(db).BuildAsync(new ResultSummaryFilterDto { ExamTypeId = TestData.Regular });

        var row = Assert.Single(report.Rows);
        Assert.Equal(RegularScheduleId, row.ExamScheduleId);
    }

    [Fact]
    public async Task Build_FiltersByCollege()
    {
        using var db = Seed();

        var report = await Service(db).BuildAsync(new ResultSummaryFilterDto { CollegeId = OtherCollegeId });

        var row = Assert.Single(report.Rows);
        Assert.Equal(OtherCollegeId, row.CollegeId);
        Assert.Equal(1, row.Appeared);
    }

    [Fact]
    public async Task Build_FiltersBySemesterAndAcademicYear()
    {
        using var db = Seed();
        var service = Service(db);

        var semester2 = await service.BuildAsync(new ResultSummaryFilterDto { SemesterId = 2 });
        Assert.Equal(RegularScheduleId, Assert.Single(semester2.Rows).ExamScheduleId);

        var otherYear = await service.BuildAsync(new ResultSummaryFilterDto { AcademicYearId = 999 });
        Assert.Empty(otherYear.Rows);
    }

    [Fact]
    public async Task Build_TotalsAddUp()
    {
        using var db = Seed();

        var report = await Service(db).BuildAsync(new ResultSummaryFilterDto());

        Assert.Equal(5, report.TotalForms);
        Assert.Equal(4, report.TotalAppeared);
        Assert.Equal(3, report.TotalPassed);
        Assert.Equal(1, report.TotalFailed);
        Assert.Equal(1, report.TotalPending);
        Assert.Equal(75.00m, report.TotalPassPercent);
    }

    [Fact]
    public async Task CollegeAdminOfAnotherCollege_SeesNoRows()
    {
        using var db = Seed();

        // College 3 has no forms, no results and no program link: nothing is in scope.
        var report = await Service(db, CollegeAdminOf(3)).BuildAsync(new ResultSummaryFilterDto());

        Assert.Empty(report.Rows);
    }

    [Fact]
    public async Task CollegeAdmin_SeesOnlyTheirCollege()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            TestData.SeedBase(ctx);
            ctx.Colleges.Add(new College
            {
                Id = OtherCollegeId, Code = "CLG2", Name = "Other College", Email = "o@c.com",
                PrincipalName = "Principal", PrincipalContactNumber = "000", CollegeTypeId = 1, IsActive = true
            });
            // The schedule scope of a college admin needs the program offered at the college.
            ctx.CollegePrograms.Add(new CollegeProgram { TenantId = TestData.TenantId, CollegeId = OtherCollegeId, ProgramId = TestData.ProgramId, IsActive = true });
            ctx.ExamSchedules.Add(TestData.Schedule(PartialScheduleId, 1, TestData.Partial, DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-1)), null));
            ctx.ExamRegistrations.AddRange(
                Form(1, PartialScheduleId, RegistrationStatus.CollegeVerified),
                Form(8, PartialScheduleId, RegistrationStatus.CollegeVerified, OtherCollegeId));
            ctx.ResultRecords.AddRange(Record(PartialScheduleId, "Pass"), Record(PartialScheduleId, "Fail", OtherCollegeId));
        });

        var report = await Service(db, CollegeAdminOf(OtherCollegeId)).BuildAsync(new ResultSummaryFilterDto());

        var row = Assert.Single(report.Rows);
        Assert.Equal(OtherCollegeId, row.CollegeId);
        Assert.Equal(1, row.Forms);
        Assert.Equal(1, row.Failed);
    }
}
