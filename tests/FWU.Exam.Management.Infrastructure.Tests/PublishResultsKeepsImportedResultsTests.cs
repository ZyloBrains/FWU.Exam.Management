using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Product review R10: publishing deletes every result of the schedule and college before
/// it writes new ones, so it must not run where results came from outside this system,
/// such as results imported from the old system. Those carry a master id other than 0, or
/// none; every result this system publishes carries 0.
/// </summary>
public class PublishResultsKeepsImportedResultsTests
{
    private const int OtherCollegeId = 2;

    /// <summary>
    /// One college-verified form with marks (symbol SYM1) in the schedule and college, a
    /// second college, and the given results already stored.
    /// </summary>
    private static TestDb Seed(params ResultRecord[] existing) =>
        new(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);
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

            ctx.StudentRegistrations.Add(TestData.StudentRegistration(1, "stu1@test.com"));
            ctx.ApplicationVouchers.Add(TestData.Voucher(1, 1, MarksEntryTestSeed.ScheduleId));
            var form = TestData.ExamRegistration(1, MarksEntryTestSeed.ScheduleId, 1);
            form.Status = RegistrationStatus.CollegeVerified;
            form.SymbolNumber = "SYM1";
            form.StudentRegistrationId = 1;
            ctx.ExamRegistrations.Add(form);
            ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(1, 1,
                MarksEntryTestSeed.CurrentOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial));

            ctx.ResultRecords.AddRange(existing);
        });

    private static ResultRecord Stored(string symbolNumber, int? masterId, int collegeId = TestData.CollegeId) => new()
    {
        TenantId = TestData.TenantId,
        AcademicYearId = TestData.AcademicYearId,
        ProgramsId = TestData.ProgramId,
        ExamTypeId = TestData.Partial,
        CollegeId = collegeId,
        Year = "1",
        Part = "1",
        RegistrationNumber = "REG9",
        SymbolNumber = symbolNumber,
        DateOfBirthBs = "2050-01-01",
        ExamScheduleId = MarksEntryTestSeed.ScheduleId,
        ResultRecordMasterId = masterId,
        Result = "Pass"
    };

    private static PublishResultsService Publisher(TestDb db) =>
        new(db.Context, new GradeCalculationService(db.Context), new TestTenantSettingsService());

    private static Task<List<string>> StoredSymbolNumbers(TestDb db) =>
        db.Context.ResultRecords
            .Where(r => r.ExamScheduleId == MarksEntryTestSeed.ScheduleId)
            .OrderBy(r => r.SymbolNumber)
            .Select(r => r.SymbolNumber)
            .ToListAsync();

    [Theory]
    [InlineData(7)]
    [InlineData(null)]
    public async Task Publish_IsRefused_AndChangesNothing_WhenAResultFromElsewhereIsStored(int? masterId)
    {
        using var db = Seed(Stored("OLD1", masterId));

        var outcome = await Publisher(db).PublishResultsAsync(MarksEntryTestSeed.ScheduleId, TestData.CollegeId, "tester");

        Assert.False(outcome.Success);
        Assert.Contains("not published in this system", outcome.Message);
        Assert.Equal(["OLD1"], await StoredSymbolNumbers(db));
    }

    [Fact]
    public async Task Publish_StillReplacesResultsThisSystemPublished()
    {
        using var db = Seed(Stored("OLD1", masterId: 0));

        var outcome = await Publisher(db).PublishResultsAsync(MarksEntryTestSeed.ScheduleId, TestData.CollegeId, "tester");

        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal(["SYM1"], await StoredSymbolNumbers(db));
    }

    [Fact]
    public async Task ResultsFromElsewhere_InAnotherCollege_DoNotBlockPublishing_AndAreKept()
    {
        using var db = Seed(Stored("OTHER1", masterId: 7, collegeId: OtherCollegeId));

        var outcome = await Publisher(db).PublishResultsAsync(MarksEntryTestSeed.ScheduleId, TestData.CollegeId, "tester");

        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal(["OTHER1", "SYM1"], await StoredSymbolNumbers(db));
    }

    [Fact]
    public async Task Preview_CountsThisCollegesResultsThatThisSystemDidNotPublish()
    {
        using var db = Seed(
            Stored("OLD1", masterId: 7),
            Stored("OLD2", masterId: null),
            Stored("MINE", masterId: 0),
            Stored("OTHER1", masterId: 7, collegeId: OtherCollegeId));

        var preview = await Publisher(db).GetPreviewAsync(MarksEntryTestSeed.ScheduleId, TestData.CollegeId);

        Assert.NotNull(preview);
        Assert.Equal(2, preview.NotPublishedHereCount);
    }
}
