using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Product review R9: a published result is stored under the registration number the
/// student is found by. The Marksheet and re-total requests look results up by the number
/// of the student's own registration, which an online form names directly and through its
/// voucher. Publishing used to take the number only through the form's semester enrolment,
/// which most online forms do not have, and stored the result without it.
/// </summary>
public class PublishResultsRegistrationNumberTests
{
    private const int FormId = 1;

    /// <summary>
    /// Two students: REG1 applied online and has no admission or enrolment, like most online
    /// applicants; REG2 has an admission and an active enrolment in the schedule's semester.
    /// One college-verified form with marks, whose voucher names REG1. <paramref name="link"/>
    /// changes how the form is linked.
    /// </summary>
    private static TestDb Seed(Action<ExamRegistration, ApplicationVoucher> link) =>
        new(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);

            ctx.StudentRegistrations.Add(TestData.StudentRegistration(1, "stu1@test.com"));

            var enrolled = TestData.StudentRegistration(2, "stu2@test.com");
            enrolled.StudentAdmissionId = 2;
            ctx.StudentRegistrations.Add(enrolled);
            ctx.Users.Add(TestData.User("stu-user-2", "stu2@test.com"));
            ctx.StudentAdmissions.Add(TestData.Admission(2, "stu-user-2"));
            ctx.Set<SemesterEnrollment>().Add(TestData.Enrollment(2, 2, 1));

            var voucher = TestData.Voucher(1, 1, MarksEntryTestSeed.ScheduleId);
            var form = TestData.ExamRegistration(FormId, MarksEntryTestSeed.ScheduleId, voucher.Id);
            form.Status = RegistrationStatus.CollegeVerified;
            form.SymbolNumber = "SYM1";
            link(form, voucher);

            ctx.ApplicationVouchers.Add(voucher);
            ctx.ExamRegistrations.Add(form);
            ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(1, FormId,
                MarksEntryTestSeed.CurrentOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial));
        });

    private static async Task<string?> PublishedRegistrationNumber(TestDb db)
    {
        var publisher = new PublishResultsService(db.Context, new GradeCalculationService(db.Context), new TestTenantSettingsService());
        var outcome = await publisher.PublishResultsAsync(MarksEntryTestSeed.ScheduleId, TestData.CollegeId, "tester");
        Assert.True(outcome.Success, outcome.Message);

        return await db.Context.ResultRecords
            .Where(r => r.ExamScheduleId == MarksEntryTestSeed.ScheduleId)
            .Select(r => r.RegistrationNumber)
            .SingleAsync();
    }

    [Fact]
    public async Task OnlineForm_WithoutAnEnrolment_IsStoredUnderItsOwnStudent()
    {
        using var db = Seed((form, _) => form.StudentRegistrationId = 1);

        Assert.Equal("REG1", await PublishedRegistrationNumber(db));
    }

    [Fact]
    public async Task Form_ThatNamesNoStudent_IsStoredUnderTheStudentItsVoucherNames()
    {
        using var db = Seed((form, _) => form.StudentRegistrationId = null);

        Assert.Equal("REG1", await PublishedRegistrationNumber(db));
    }

    [Fact]
    public async Task TheStudentTheFormNames_WinsOverItsEnrolment()
    {
        using var db = Seed((form, _) =>
        {
            form.StudentRegistrationId = 1;
            form.SemesterEnrollmentId = 2;
        });

        Assert.Equal("REG1", await PublishedRegistrationNumber(db));
    }

    [Fact]
    public async Task Form_ThatNamesNoStudentAtAll_FallsBackToItsEnrolment()
    {
        using var db = Seed((form, voucher) =>
        {
            voucher.StudentRegistrationId = null;
            form.SemesterEnrollmentId = 2;
        });

        Assert.Equal("REG2", await PublishedRegistrationNumber(db));
    }
}
