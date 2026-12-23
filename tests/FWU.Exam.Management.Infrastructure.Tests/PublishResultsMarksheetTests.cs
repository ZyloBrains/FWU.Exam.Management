using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using FWU.Exam.Management.Web.Areas.Exams.Controllers;
using FWU.Exam.Management.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// The marksheets an exam office checks before it publishes: each student's subject
/// marks, the grade stored with each result (the one the student's marksheet shows),
/// the grade publishing calculates, and whether the student's result is published.
/// </summary>
public class PublishResultsMarksheetTests
{
    private const int ScheduleId = MarksEntryTestSeed.ScheduleId;
    private const int OtherScheduleId = 31;

    /// <summary>
    /// Two college-verified forms (REG1/SYM1 and REG2/SYM2) of the partial exam, each with
    /// one result: theory 60, internal 15, the given stored grade. The subject has 3 credit
    /// hours and the scheme has one grade, S (3.5, pass), for every percentage.
    /// </summary>
    private static TestDb Seed(string storedGrade = "S", Action<AppDbContext>? extra = null) =>
        new(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);
            ctx.SubjectCatalogs.Local.Single(sc => sc.Id == 1).CreditHours = 3;

            for (var id = 1; id <= 2; id++)
            {
                ctx.StudentRegistrations.Add(TestData.StudentRegistration(id, $"stu{id}@test.com"));
                ctx.ApplicationVouchers.Add(TestData.Voucher(id, id, ScheduleId));

                var form = TestData.ExamRegistration(id, ScheduleId, id);
                form.Status = RegistrationStatus.CollegeVerified;
                form.SymbolNumber = $"SYM{id}";
                form.StudentRegistrationId = id;
                ctx.ExamRegistrations.Add(form);

                ctx.ExamSubjectResults.Add(new ExamSubjectResult
                {
                    Id = id,
                    TenantId = TestData.TenantId,
                    ExamRegistrationId = id,
                    SubjectOfferingId = MarksEntryTestSeed.CurrentOfferingId,
                    ExamScheduleId = ScheduleId,
                    ExamTypeId = TestData.Partial,
                    ObtainedMarksTheory = 60,
                    ObtainedMarksTheoryInternal = 15,
                    GradeLetter = storedGrade,
                    IsActive = true,
                    IsSubmitted = true
                });
            }

            extra?.Invoke(ctx);
        });

    private static ResultRecord Published(string registrationNumber, int scheduleId = ScheduleId) => new()
    {
        TenantId = TestData.TenantId,
        AcademicYearId = TestData.AcademicYearId,
        ProgramsId = TestData.ProgramId,
        ExamTypeId = TestData.Partial,
        CollegeId = TestData.CollegeId,
        Year = "1",
        Part = "1",
        RegistrationNumber = registrationNumber,
        SymbolNumber = "OLD",
        DateOfBirthBs = "2050-01-01",
        ExamScheduleId = scheduleId,
        ResultRecordMasterId = 7,
        Gpa = "2.80",
        Result = "Fail"
    };

    private static PublishResultsService Publisher(TestDb db) =>
        new(db.Context, new GradeCalculationService(db.Context), new TestTenantSettingsService());

    private static async Task<PublishResultsStudentDto> FirstStudent(TestDb db)
    {
        var preview = await Publisher(db).GetPreviewAsync(ScheduleId, TestData.CollegeId);
        Assert.NotNull(preview);
        return preview.Students.Single(s => s.RegistrationNumber == "REG1");
    }

    [Fact]
    public async Task Preview_GivesEachSubjectItsMarks_AndTheGradeTheStudentWillSee()
    {
        using var db = Seed(storedGrade: " s ");

        var preview = await Publisher(db).GetPreviewAsync(ScheduleId, TestData.CollegeId);

        Assert.NotNull(preview);
        Assert.Equal("Partial", preview.ExamTypeName);
        Assert.Equal("Bachelor", preview.LevelName);
        Assert.False(string.IsNullOrEmpty(preview.SemesterName));

        var student = preview.Students.Single(s => s.RegistrationNumber == "REG1");
        var subject = Assert.Single(student.Subjects);
        Assert.Equal(1, subject.ExamSubjectResultId);
        Assert.Equal(60f, subject.TheoryMarks);
        Assert.Equal(15f, subject.InternalMarks);
        Assert.Null(subject.PracticalMarks);
        Assert.Equal(75f, subject.TotalMarks);
        Assert.Equal(3, subject.CreditHours);
        Assert.Equal("S", subject.StoredGradeLetter);
        Assert.Equal(3.5m, subject.StoredGradePoint);
        Assert.True(subject.StoredGradeIsPass);
        Assert.False(subject.StoredGradeDiffers);
        Assert.Equal(0, student.GradesDifferingFromCalculation);

        Assert.Equal(3.5m, student.GPA);
        Assert.Equal("Pass", student.Result);
        Assert.False(student.IsPublished);
    }

    [Fact]
    public async Task Preview_ReportsAStoredGradeThatDiffersFromTheGradePublishingCalculates()
    {
        // "A" is not a grade of the scheme; publishing grades the marks S.
        using var db = Seed(storedGrade: "A");

        var student = await FirstStudent(db);

        var subject = Assert.Single(student.Subjects);
        Assert.Equal("A", subject.StoredGradeLetter);
        Assert.Null(subject.StoredGradePoint);
        Assert.Null(subject.StoredGradeIsPass);
        Assert.Equal("S", subject.GradeLetter);
        Assert.True(subject.StoredGradeDiffers);
        Assert.Equal(1, student.GradesDifferingFromCalculation);
    }

    [Fact]
    public async Task Preview_ShowsThePublishedGpaAndResult_OfTheStudentsPublishedResult()
    {
        using var db = Seed(extra: ctx => ctx.ResultRecords.Add(Published("REG1")));

        var preview = await Publisher(db).GetPreviewAsync(ScheduleId, TestData.CollegeId);

        Assert.NotNull(preview);
        var first = preview.Students.Single(s => s.RegistrationNumber == "REG1");
        Assert.True(first.IsPublished);
        Assert.Equal("2.80", first.PublishedGpa);
        Assert.Equal("Fail", first.PublishedResult);
        // What publishing would write now is still worked out from the marks.
        Assert.Equal(3.5m, first.GPA);
        Assert.Equal("Pass", first.Result);

        Assert.False(preview.Students.Single(s => s.RegistrationNumber == "REG2").IsPublished);
    }

    [Theory]
    [InlineData("REG9", ScheduleId)]   // another student's result
    [InlineData("REG1", OtherScheduleId)]   // the student's result of another exam
    public async Task Preview_DoesNotCountAnotherResultAsPublished(string registrationNumber, int scheduleId)
    {
        using var db = Seed(extra: ctx =>
        {
            ctx.ExamSchedules.Add(TestData.Schedule(OtherScheduleId, 1, TestData.Regular,
                DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-1)), null));
            ctx.ResultRecords.Add(Published(registrationNumber, scheduleId));
        });

        var student = await FirstStudent(db);

        Assert.False(student.IsPublished);
        Assert.Null(student.PublishedGpa);
    }

    [Fact]
    public async Task AfterPublishing_EveryStudentIsShownAsPublished()
    {
        using var db = Seed();

        var outcome = await Publisher(db).PublishResultsAsync(ScheduleId, TestData.CollegeId, "tester");
        Assert.True(outcome.Success, outcome.Message);

        var preview = await Publisher(db).GetPreviewAsync(ScheduleId, TestData.CollegeId);

        Assert.NotNull(preview);
        Assert.All(preview.Students, s =>
        {
            Assert.True(s.IsPublished);
            Assert.Equal("Pass", s.PublishedResult);
            Assert.False(string.IsNullOrEmpty(s.PublishedGpa));
        });
    }

    // ------------------------------------------------------------------
    // The Marksheets page
    // ------------------------------------------------------------------

    private static PublishResultsController Controller(TestDb db, TestUserContext user) =>
        new(Publisher(db), user, new TestPermissionService(), new TestAuditLogWriter(), db.Context);

    private static TestUserContext SuperAdmin() =>
        new TestUserContext().WithUser("admin", null, null, [], [Role.SuperAdmin]);

    [Fact]
    public async Task MarksheetsPage_ShowsEveryStudent_OrOnlyTheOneAskedFor()
    {
        using var db = Seed();
        var controller = Controller(db, SuperAdmin());

        var all = Assert.IsType<ViewResult>(await controller.Marksheets(ScheduleId, TestData.CollegeId, null));
        Assert.Equal(2, Assert.IsType<PublishResultsPreviewDto>(all.Model).Students.Count);

        var one = Assert.IsType<ViewResult>(await controller.Marksheets(ScheduleId, TestData.CollegeId, 2));
        var student = Assert.Single(Assert.IsType<PublishResultsPreviewDto>(one.Model).Students);
        Assert.Equal(2, student.ExamRegistrationId);
    }

    [Fact]
    public async Task MarksheetsPage_ForAFormNotInTheExamAndCollege_IsNotFound()
    {
        using var db = Seed();

        var result = await Controller(db, SuperAdmin()).Marksheets(ScheduleId, TestData.CollegeId, 99);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task MarksheetsPage_OfAnotherCollege_IsForbiddenToACollegeAdmin()
    {
        using var db = Seed();
        var otherCollegeAdmin = new TestUserContext().WithUser("college-2-admin", null, 2, [], [Role.CollegeAdmin]);

        var result = await Controller(db, otherCollegeAdmin).Marksheets(ScheduleId, TestData.CollegeId, null);

        Assert.IsType<ForbidResult>(result);
    }

    // ------------------------------------------------------------------
    // Results → Marksheets in the side menu
    // ------------------------------------------------------------------

    private static MarksheetsController ResultsMarksheets(TestDb db, TestUserContext user) =>
        new(Publisher(db), user, db.Context);

    private static MarksheetListViewModel ModelOf(IActionResult result) =>
        Assert.IsType<MarksheetListViewModel>(Assert.IsType<ViewResult>(result).Model);

    [Fact]
    public async Task ResultsMarksheets_ListsColleges_ThenTheCollegesExams_ThenTheStudents()
    {
        using var db = Seed(extra: ctx =>
            // An exam this college has no forms for is not offered.
            ctx.ExamSchedules.Add(TestData.Schedule(OtherScheduleId, 1, TestData.Regular,
                DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-1)), null)));
        var controller = ResultsMarksheets(db, SuperAdmin());

        // The only college with exam forms is chosen straight away.
        var start = ModelOf(await controller.Index(null, null));
        Assert.Equal("1", Assert.Single(start.Colleges).Value);
        Assert.Equal(TestData.CollegeId, start.CollegeId);
        Assert.Null(start.Preview);

        var college = ModelOf(await controller.Index(TestData.CollegeId, null));
        var exam = Assert.Single(college.Exams);
        Assert.Equal(ScheduleId.ToString(), exam.Value);
        Assert.Null(college.Preview);

        var chosen = ModelOf(await controller.Index(TestData.CollegeId, ScheduleId));
        Assert.Equal(ScheduleId, chosen.ExamScheduleId);
        Assert.NotNull(chosen.Preview);
        Assert.Equal(2, chosen.Preview.Students.Count);
    }

    [Fact]
    public async Task ResultsMarksheets_ChoosesACollegeAdminsOwnCollege_AndRefusesAnother()
    {
        using var db = Seed();
        var collegeAdmin = new TestUserContext().WithUser("college-1-admin", null, TestData.CollegeId, [], [Role.CollegeAdmin]);
        var controller = ResultsMarksheets(db, collegeAdmin);

        var own = ModelOf(await controller.Index(null, null));
        Assert.Equal(TestData.CollegeId, own.CollegeId);
        Assert.Single(own.Exams);

        Assert.IsType<ForbidResult>(await controller.Index(2, null));
    }

    [Fact]
    public async Task ResultsMarksheets_IgnoresAnExamTheCollegeHasNoFormsFor()
    {
        using var db = Seed(extra: ctx =>
            ctx.ExamSchedules.Add(TestData.Schedule(OtherScheduleId, 1, TestData.Regular,
                DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(-1)), null)));

        var model = ModelOf(await ResultsMarksheets(db, SuperAdmin()).Index(TestData.CollegeId, OtherScheduleId));

        Assert.Null(model.ExamScheduleId);
        Assert.Null(model.Preview);
        Assert.Single(model.Exams);
    }
}
