using System.Data.Common;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

public class AdmitCardServiceTests
{
    private const int ScheduleId = 21;

    private static TestUserContext CollegeAdmin() =>
        new TestUserContext().WithUser("admin-1", null, TestData.CollegeId, [], [Role.CollegeAdmin]);

    /// <summary>
    /// Cleared exam forms, one per student. Student 1's account has the registration number
    /// as its user name, student 2's as its email (a legacy row), and the others have none.
    /// Only student 1 has registered subjects; the rest fall back to the curriculum.
    /// </summary>
    private static Action<AppDbContext> Seed(int students, bool withCards) => ctx =>
    {
        TestData.SeedBase(ctx);
        ctx.Faculties.Add(new Faculty { Id = 1, Name = "Management", OfficeCode = "L001", ShortName = "MG", TenantId = TestData.TenantId });
        ctx.CollegeFaculties.Add(new CollegeFaculty { TenantId = TestData.TenantId, CollegeId = TestData.CollegeId, FacultyId = 1 });
        ctx.ExamSchedules.Add(TestData.Schedule(ScheduleId, 1, TestData.Regular,
            DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(1)), DateTime.UtcNow.AddMonths(2)));

        for (var id = 1; id <= students; id++)
        {
            ctx.StudentRegistrations.Add(TestData.StudentRegistration(id, $"stu{id}@test.com"));
            ctx.ApplicationVouchers.Add(TestData.Voucher(id, id, ScheduleId));

            var form = TestData.ExamRegistration(id, ScheduleId, id);
            form.Status = RegistrationStatus.CollegeVerified;
            form.SymbolNumber = $"SYM{id}";
            ctx.ExamRegistrations.Add(form);

            if (withCards)
            {
                ctx.AdmitCards.Add(new AdmitCard
                {
                    Id = id,
                    TenantId = TestData.TenantId,
                    ExamRegistrationId = id,
                    ExamScheduleId = ScheduleId,
                    StudentRegistrationId = id,
                    AdmitCardNumber = $"AC-{id}",
                    GeneratedDate = DateTime.UtcNow,
                    IsActive = true
                });
            }
        }

        var byUserName = TestData.User("stu-1", "personal@test.com");
        byUserName.UserName = "REG1";
        byUserName.NormalizedUserName = "REG1";
        byUserName.ProfilePath = "/photo1.jpg";
        byUserName.SignaturePath = "/signature1.jpg";
        ctx.Users.Add(byUserName);

        if (students >= 2)
        {
            var byEmail = TestData.User("stu-2", "REG2");
            byEmail.UserName = "legacy";
            byEmail.NormalizedUserName = "LEGACY";
            byEmail.ProfilePath = "/photo2.jpg";
            ctx.Users.Add(byEmail);
        }

        var result = TestData.Result(1, 1, 101, TestData.Regular, null, ScheduleId);
        result.IsTheoryRegistered = false;
        result.IsPracticalRegistered = true;
        ctx.ExamSubjectResults.Add(result);
    };

    [Fact]
    public async Task GetAdmitCardsForDownloadAsync_FillsEachCardWithItsOwnStudentsData()
    {
        using var db = new TestDb(TestTenantContext.Standard(TestData.TenantId), Seed(3, withCards: true));
        db.Context.ChangeTracker.Clear();

        var cards = await new AdmitCardService(db.Context, CollegeAdmin()).GetAdmitCardsForDownloadAsync(ScheduleId);

        Assert.Equal([1, 2, 3], cards.Select(c => c.Id));
        Assert.Equal(["REG1", "REG2", "REG3"], cards.Select(c => c.RegistrationNumber));
        Assert.Equal(["/photo1.jpg", "/photo2.jpg", null], cards.Select(c => c.PhotoPath));
        Assert.Equal(["/signature1.jpg", null, null], cards.Select(c => c.SignaturePath));

        var registered = Assert.Single(cards[0].Subjects!);
        Assert.False(registered.Theory);
        Assert.True(registered.Practical);

        var curriculumCount = await db.Context.SubjectOfferings
            .CountAsync(so => so.ProgramId == TestData.ProgramId && so.SemesterId == 1);
        Assert.True(curriculumCount > 0);
        Assert.Equal(curriculumCount, cards[1].Subjects!.Count);
        Assert.Equal(curriculumCount, cards[2].Subjects!.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadingCards_RunsTheSameNumberOfQueries_HoweverManyCards(bool forPrint)
    {
        async Task<int> CountQueriesAsync(int students)
        {
            var counter = new QueryCounter();
            using var db = new TestDb(TestTenantContext.Standard(TestData.TenantId), Seed(students, withCards: true), counter);
            db.Context.ChangeTracker.Clear();
            counter.Count = 0;

            var service = new AdmitCardService(db.Context, CollegeAdmin());
            var cards = forPrint
                ? await service.GetAdmitCardsForPrintAsync(ScheduleId)
                : await service.GetAdmitCardsForDownloadAsync(ScheduleId);

            Assert.Equal(students, cards.Count);
            return counter.Count;
        }

        Assert.Equal(await CountQueriesAsync(3), await CountQueriesAsync(30));
    }

    [Fact]
    public async Task GenerateBulkAdmitCardsAsync_FindsPhotosByUserNameOrLegacyEmail_InAFixedNumberOfQueries()
    {
        var counter = new QueryCounter();
        using var db = new TestDb(TestTenantContext.Standard(TestData.TenantId), Seed(20, withCards: false), counter);
        db.Context.ChangeTracker.Clear();
        counter.Count = 0;

        var cards = await new AdmitCardService(db.Context, CollegeAdmin()).GenerateBulkAdmitCardsAsync(ScheduleId);

        Assert.Equal(20, cards.Count);
        Assert.Equal("/photo1.jpg", cards.Single(c => c.ExamRegistrationId == 1).PhotoPath);
        Assert.Equal("/photo2.jpg", cards.Single(c => c.ExamRegistrationId == 2).PhotoPath);
        Assert.Null(cards.Single(c => c.ExamRegistrationId == 3).PhotoPath);
        Assert.InRange(counter.UserQueries, 1, 2);
    }

    private sealed class QueryCounter : DbCommandInterceptor
    {
        public int Count { get; set; }
        public int UserQueries { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Count++;
            if (command.CommandText.Contains("FROM \"Users\"", StringComparison.Ordinal))
                UserQueries++;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
