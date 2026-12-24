using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// FWUEMIS import, Phase 5 steps 4 and 5: the computed result of every legacy form is set
/// against the FWUEMIS result carried onto the form, and the schedule and college pairs with
/// no published record can be published through the ordinary publish path.
/// </summary>
public class LegacyResultComparisonTests
{
    private const int ScheduleId = MarksEntryTestSeed.ScheduleId;
    private const int OtherScheduleId = 31;
    private const int NonLegacyFormId = 9;

    /// <summary>
    /// Three cleared legacy forms of the partial exam, each with one result of theory 60 and
    /// internal 15 on a 3-credit subject; the seeded scheme grades everything "S" (3.5), so the
    /// computed GPA is 3.50 and the result Pass. Form 1 carries matching FWUEMIS values, form 2
    /// different ones, form 3 none. A fourth form on another schedule is not from FWUEMIS.
    /// </summary>
    private static TestDb Seed(Action<AppDbContext>? extra = null) =>
        new(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx, OtherScheduleId);
            ctx.SubjectCatalogs.Local.Single(sc => sc.Id == 1).CreditHours = 3;

            for (var id = 1; id <= 3; id++)
            {
                ctx.StudentRegistrations.Add(TestData.StudentRegistration(id, $"stu{id}@test.com"));
                ctx.ApplicationVouchers.Add(TestData.Voucher(id, id, ScheduleId));

                var form = TestData.ExamRegistration(id, ScheduleId, id);
                form.Status = RegistrationStatus.CollegeVerified;
                form.SymbolNumber = $"SYM{id}";
                form.StudentRegistrationId = id;
                form.LegacyExamRegistrationId = 1000 + id;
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
                    GradeLetter = "S",
                    IsActive = true,
                    IsSubmitted = true
                });
            }

            var agreeing = ctx.ExamRegistrations.Local.Single(f => f.Id == 1);
            agreeing.LegacyResultStatus = "Pass ";
            agreeing.Sgpa = "3.50";

            var differing = ctx.ExamRegistrations.Local.Single(f => f.Id == 2);
            differing.LegacyResultStatus = "Fail";
            differing.Sgpa = "2.80";

            // Form 3 keeps no FWUEMIS values.

            ctx.StudentRegistrations.Add(TestData.StudentRegistration(NonLegacyFormId, "stu9@test.com"));
            ctx.ApplicationVouchers.Add(TestData.Voucher(NonLegacyFormId, NonLegacyFormId, OtherScheduleId));
            var own = TestData.ExamRegistration(NonLegacyFormId, OtherScheduleId, NonLegacyFormId);
            own.Status = RegistrationStatus.CollegeVerified;
            own.SymbolNumber = "SYM9";
            own.StudentRegistrationId = NonLegacyFormId;
            ctx.ExamRegistrations.Add(own);

            extra?.Invoke(ctx);
        });

    private static LegacyResultComparisonService Service(TestDb db) =>
        new(db.Context, new PublishResultsService(db.Context, new GradeCalculationService(db.Context), new TestTenantSettingsService()));

    [Fact]
    public async Task Targets_ListOnlyThePairsThatHoldLegacyForms()
    {
        using var db = Seed();

        var targets = await Service(db).GetTargetsAsync();

        var target = Assert.Single(targets);
        Assert.Equal(ScheduleId, target.ExamScheduleId);
        Assert.Equal(TestData.CollegeId, target.CollegeId);
        Assert.Equal(3, target.LegacyForms);
    }

    [Fact]
    public async Task Compare_CountsAgreeingDifferingAndValuelessForms_AndListsOnlyTheDifference()
    {
        using var db = Seed();

        var (summary, differences) = await Service(db).CompareAsync(ScheduleId, TestData.CollegeId);

        Assert.Null(summary.Error);
        Assert.Equal(3, summary.FormsCompared);
        Assert.Equal(0, summary.NotInPreview);
        Assert.Equal(1, summary.SgpaEqual);
        Assert.Equal(1, summary.SgpaDiffers);
        Assert.Equal(1, summary.ResultEqual);
        Assert.Equal(1, summary.ResultDiffers);
        Assert.Equal(1, summary.WithoutLegacyValues);
        Assert.False(summary.HasPublishedRecords);

        var difference = Assert.Single(differences);
        Assert.Equal(2, difference.ExamRegistrationId);
        Assert.Equal(1002, difference.LegacyExamRegistrationId);
        Assert.Equal("SYM2", difference.SymbolNumber);
        Assert.Equal("2.80", difference.LegacySgpa);
        Assert.Equal(3.50m, difference.ComputedGpa);
        Assert.Equal("Fail", difference.LegacyResultStatus);
        Assert.Equal("Pass", difference.ComputedResult);
        Assert.Equal("SGPA 2.80 vs 3.50; status Fail vs Pass", difference.Reason);
    }

    [Fact]
    public async Task Compare_LeavesOutAFormThatPublishingWouldSkip()
    {
        using var db = Seed(ctx => ctx.ExamRegistrations.Local.Single(f => f.Id == 1).Status = RegistrationStatus.Pending);

        var (summary, _) = await Service(db).CompareAsync(ScheduleId, TestData.CollegeId);

        Assert.Equal(2, summary.FormsCompared);
        Assert.Equal(1, summary.NotInPreview);
        Assert.Equal(0, summary.SgpaEqual);
    }

    [Fact]
    public async Task Compare_DoesNotCompareAFormWithoutMarks()
    {
        using var db = Seed(ctx => ctx.ExamSubjectResults.Local.Single(r => r.Id == 2).IsActive = false);

        var (summary, differences) = await Service(db).CompareAsync(ScheduleId, TestData.CollegeId);

        Assert.Equal(2, summary.FormsCompared);
        Assert.Equal(1, summary.WithoutMarks);
        Assert.Equal(0, summary.ResultDiffers);
        Assert.Empty(differences);
    }

    [Fact]
    public async Task PublishMissing_PublishesWhenNoRecordExists()
    {
        using var db = Seed();

        var outcome = await Service(db).PublishMissingAsync(ScheduleId, TestData.CollegeId, "tester");

        Assert.True(outcome.Attempted);
        Assert.True(outcome.Published, outcome.Message);
        Assert.Equal(3, outcome.RecordsCreated);
        Assert.Equal(3, await db.Context.ResultRecords.CountAsync(r => r.ExamScheduleId == ScheduleId));
    }

    [Fact]
    public async Task PublishMissing_DoesNothingWhenARecordExists()
    {
        using var db = Seed();
        var service = Service(db);
        await service.PublishMissingAsync(ScheduleId, TestData.CollegeId, "tester");
        var before = await db.Context.ResultRecords.AsNoTracking().Select(r => r.Id).OrderBy(id => id).ToListAsync();

        var outcome = await service.PublishMissingAsync(ScheduleId, TestData.CollegeId, "tester");

        Assert.False(outcome.Attempted);
        Assert.False(outcome.Published);
        Assert.Equal(before, await db.Context.ResultRecords.AsNoTracking().Select(r => r.Id).OrderBy(id => id).ToListAsync());
    }

    [Fact]
    public async Task RunAll_ComparesEveryTarget_AndPublishesWhenAsked()
    {
        using var db = Seed();
        var messages = new List<string>();

        var run = await Service(db).RunAllAsync(publishMissing: true, "tester", messages.Add);

        Assert.Equal(1, run.Targets);
        Assert.Equal(3, run.FormsCompared);
        Assert.Equal(1, run.SgpaDiffers);
        Assert.Equal(1, run.ResultDiffers);
        Assert.Single(run.Differences);
        Assert.Equal(1, run.Published);
        Assert.Equal(3, run.RecordsCreated);
        Assert.Equal(0, run.Errors);
        Assert.NotEmpty(messages);
        var summary = Assert.Single(run.Summaries);
        Assert.True(summary.PublishAttempted);
        Assert.True(summary.Published);
    }

    [Fact]
    public async Task RunAll_WithoutPublishing_WritesNoRecord()
    {
        using var db = Seed();

        var run = await Service(db).RunAllAsync(publishMissing: false, "tester");

        Assert.Equal(0, run.Published);
        Assert.False(run.Summaries.Single().PublishAttempted);
        Assert.Equal(0, await db.Context.ResultRecords.CountAsync());
    }
}
