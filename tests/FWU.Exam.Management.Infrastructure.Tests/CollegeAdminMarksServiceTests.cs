using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Colleges;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

public class CollegeAdminMarksServiceTests
{
    private const string AdminUserId = "admin-1";

    private static TestUserContext CollegeAdmin() =>
        new TestUserContext().WithUser(AdminUserId, null, TestData.CollegeId, [], [Role.CollegeAdmin]);

    private static CollegeAdminMarksService CreateService(TestDb db)
    {
        var userContext = MarksEntryTestSeed.CollegeAdmin();
        return new CollegeAdminMarksService(
            db.Context,
            userContext,
            new CollegeAdminSubjectAssignmentService(db.Context, userContext),
            new GradeCalculationService(db.Context),
            new TestAuditLogWriter());
    }

    private static CollegeAdminMarksService Service(AppDbContext ctx)
    {
        var user = CollegeAdmin();
        return new CollegeAdminMarksService(
            ctx,
            user,
            new CollegeAdminSubjectAssignmentService(ctx, user),
            new GradeCalculationService(ctx),
            new TestAuditLogWriter());
    }

    private static void SeedInternalReview(AppDbContext ctx)
    {
        MarksEntryTestSeed.SeedPartialContext(ctx);
        MarksEntryTestSeed.AddOldTheoryOffering(ctx);
        MarksEntryTestSeed.AddPartialSchedule(ctx);
        MarksEntryTestSeed.AddReExamStudents(ctx);

        ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(1, 1,
            MarksEntryTestSeed.CurrentOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial,
            theory: true, practical: true));
        ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(2, 2,
            MarksEntryTestSeed.OldTheoryOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial,
            theory: true, practical: true));
    }

    private static void SeedMarksEntry(AppDbContext ctx)
    {
        TestData.SeedBase(ctx);

        ctx.CollegePrograms.Add(new CollegeProgram
        {
            Id = 1,
            TenantId = TestData.TenantId,
            CollegeId = TestData.CollegeId,
            ProgramId = TestData.ProgramId,
            IsActive = true
        });

        ctx.ExamSchedules.Add(TestData.Schedule(21, 1, TestData.Regular,
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)), DateTime.UtcNow.AddDays(45)));

        ctx.ExamRegistrations.Add(Registration(1));
        ctx.ExamRegistrations.Add(Registration(2));

        ctx.ExamSubjectResults.Add(new ExamSubjectResult
        {
            Id = 1,
            TenantId = TestData.TenantId,
            ExamRegistrationId = 1,
            ExamTypeId = TestData.Regular,
            SubjectOfferingId = 101,
            ExamScheduleId = 21,
            ObtainedMarksTheoryInternal = 26f,
            IsActive = true,
            IsSubmitted = false
        });
    }

    private static ExamRegistration Registration(int id) => new()
    {
        Id = id,
        TenantId = TestData.TenantId,
        AcademicYearId = TestData.AcademicYearId,
        CollegeId = TestData.CollegeId,
        ProgramsId = TestData.ProgramId,
        ExamScheduleId = 21,
        RegistrationDate = DateTime.UtcNow,
        Status = RegistrationStatus.Registered,
        IsActive = true,
        IsAppliedByStudent = true
    };

    [Fact]
    public async Task GetSubjects_OnPartialSchedule_OnlySurfacesInternalOfferings()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddOldTheoryOffering(ctx);
            MarksEntryTestSeed.AddOldPracticalOffering(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);
            MarksEntryTestSeed.AddReExamStudents(ctx);
            int[] offerings = [MarksEntryTestSeed.CurrentOfferingId, MarksEntryTestSeed.OldTheoryOfferingId, MarksEntryTestSeed.OldPracticalOfferingId];
            for (var i = 0; i < offerings.Length; i++)
                ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(i + 1, 1, offerings[i],
                    MarksEntryTestSeed.ScheduleId, TestData.Partial, theory: true, practical: true));
        });

        var subjects = await CreateService(db).GetSubjectsByScheduleAsync(
            MarksEntryTestSeed.ScheduleId, TestData.CollegeId);

        // Only the internal-capable current offering: old theory (401) and old
        // practical (402) offerings carry no internal marks and must not surface.
        Assert.Equal([MarksEntryTestSeed.CurrentOfferingId],
            subjects.Select(s => s.Id).ToArray());
    }

    [Theory]
    [InlineData("none")]
    [InlineData("rejected")]
    [InlineData("inactive form")]
    [InlineData("inactive row")]
    [InlineData("no paper")]
    [InlineData("other college")]
    public async Task GetSubjects_OnPartialSchedule_LeavesOutSubjectsWithoutStudents(string reason)
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            SeedInternalReview(ctx);
            var row = ctx.ExamSubjectResults.Local.Single(r => r.Id == 1);
            var form = ctx.ExamRegistrations.Local.Single(r => r.Id == 1);
            switch (reason)
            {
                case "none": ctx.ExamSubjectResults.Remove(row); break;
                case "rejected": form.Status = RegistrationStatus.Rejected; break;
                case "inactive form": form.IsActive = false; break;
                case "inactive row": row.IsActive = false; break;
                case "no paper": row.IsTheoryRegistered = row.IsPracticalRegistered = false; break;
                case "other college":
                    ctx.Colleges.Add(new College { Id = 77, Code = "OTH", Name = "Other College", Email = "o@c.com", PrincipalName = "P", PrincipalContactNumber = "000", CollegeTypeId = 1, IsActive = true });
                    form.CollegeId = 77;
                    break;
            }
        });

        Assert.Empty(await CreateService(db).GetSubjectsByScheduleAsync(MarksEntryTestSeed.ScheduleId, TestData.CollegeId));
    }

    /// <summary>
    /// Student 1's partial form (offering 101), and an earlier 2080 exam of the same subject under
    /// another curriculum's offering whose code is written with a space.
    /// </summary>
    private static void SeedEarlierExam(AppDbContext ctx, float earlierMark = 17f, float? earlierFull = null, int? student = 1)
    {
        SeedInternalReview(ctx);
        var now = ctx.SubjectOfferings.Local.Single(o => o.Id == MarksEntryTestSeed.CurrentOfferingId);
        now.InternalTheoryFullMarks = 20;
        var code = ctx.SubjectCatalogs.Local.Single(c => c.Id == now.SubjectCatalogId).SubjectCode;
        ctx.ExamRegistrations.Local.Single(r => r.Id == 1).StudentRegistrationId = 1;

        ctx.SubjectCatalogs.Add(new Domain.Entities.Subjects.SubjectCatalog
        {
            Id = 50, TenantId = TestData.TenantId, SubjectCode = code.Insert(1, " "), SubjectName = "Same subject",
            SubjectTypeId = 1, IsActive = true
        });
        ctx.SubjectOfferings.Add(new Domain.Entities.Subjects.SubjectOffering
        {
            Id = 500, TenantId = TestData.TenantId, SubjectCatalogId = 50, ProgramId = TestData.ProgramId, SemesterId = 1,
            IsActive = true, HasTheory = true, HasInternal = true, InternalTheoryFullMarks = earlierFull ?? 20,
            CurriculumVersionId = MarksEntryTestSeed.OldVersionId
        });
        ctx.SemesterInstances.Add(new SemesterInstance
        {
            Id = 90, TenantId = TestData.TenantId, SemesterId = 1, AcademicYearId = MarksEntryTestSeed.OldYearId,
            ProgramId = TestData.ProgramId, StartDate = DateTime.UtcNow.AddYears(-2), EndDate = DateTime.UtcNow.AddYears(-1)
        });
        // Old exams are closed: an inactive schedule must still be found.
        ctx.ExamSchedules.Add(TestData.Schedule(80, 90, TestData.Regular,
            DateOnly.FromDateTime(DateTime.UtcNow.AddYears(-1)), null, isActive: false));
        var form = TestData.ExamRegistration(60, 80, 1);
        form.ApplicationVoucherId = null;
        form.StudentRegistrationId = student;
        ctx.ExamRegistrations.Add(form);
        var row = MarksEntryTestSeed.PinnedResult(600, 60, 500, 80, TestData.Regular, theory: true);
        row.ObtainedMarksTheoryInternal = earlierMark;
        ctx.ExamSubjectResults.Add(row);
    }

    private static async Task<StudentInternalMarksRowDto> PartialRow(TestDb db) =>
        Assert.Single((await CreateService(db).GetStudentsForInternalMarksAsync(
            MarksEntryTestSeed.ScheduleId, MarksEntryTestSeed.CurrentOfferingId, TestData.CollegeId)).Students);

    [Fact]
    public async Task GetStudentsForInternalMarks_OnPartialSchedule_OffersTheEarlierMarkOfTheSameSubject()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx => SeedEarlierExam(ctx));

        var row = await PartialRow(db);

        Assert.Null(row.TheoryInternal);
        Assert.NotNull(row.PreviousInternal);
        Assert.Equal(17f, row.PreviousInternal.Mark);
        Assert.Equal(20f, row.PreviousInternal.FullMarks);
        Assert.True(row.PreviousInternal.CanFillIn);
        Assert.EndsWith(" 2080", row.PreviousInternal.ExamName);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(1, false)]
    public async Task GetStudentsForInternalMarks_GoesByTheExamDateNotTheAcademicYearLabel(int yearsFromNow, bool offered)
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            SeedEarlierExam(ctx);
            // The partial exam is labelled with an older academic year than the exam before it.
            ctx.AcademicYears.Local.Single(y => y.Id == TestData.AcademicYearId).AcademicYearName = "2070";
            ctx.ExamSchedules.Local.Single(s => s.Id == 80).StartDate =
                DateOnly.FromDateTime(DateTime.UtcNow.AddYears(yearsFromNow));
        });

        Assert.Equal(offered, (await PartialRow(db)).PreviousInternal != null);
    }

    [Fact]
    public async Task GetStudentsForInternalMarks_WhenFullMarksChanged_ShowsTheEarlierMarkButDoesNotFillItIn()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx => SeedEarlierExam(ctx, earlierMark: 18f, earlierFull: 30f));

        var row = await PartialRow(db);

        Assert.Equal(18f, row.PreviousInternal!.Mark);
        Assert.False(row.PreviousInternal.CanFillIn);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(null)]
    public async Task GetStudentsForInternalMarks_NeverOffersAMarkThatIsNotKnownToBeTheStudents(int? student)
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx => SeedEarlierExam(ctx, student: student));

        Assert.Null((await PartialRow(db)).PreviousInternal);
    }

    [Theory]
    [InlineData("mark")]
    [InlineData("status")]
    [InlineData("confirmed")]
    public async Task GetStudentsForInternalMarks_KeepsWhatThePartialFormAlreadyHas(string has)
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            SeedEarlierExam(ctx);
            var row = ctx.ExamSubjectResults.Local.Single(r => r.Id == 1);
            if (has == "mark") row.ObtainedMarksTheoryInternal = 12f;
            if (has == "status") row.InternalMarkStatus = MarkStatus.NotQualified;
            if (has == "confirmed") ctx.ExamRegistrations.Local.Single(r => r.Id == 1).IsResultConfirmed = true;
        });

        Assert.Null((await PartialRow(db)).PreviousInternal);
    }

    [Fact]
    public async Task SaveInternalMarks_OnPartialSchedule_StoresTheEditedMarkAndLeavesTheEarlierExamAlone()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx => SeedEarlierExam(ctx));

        var result = await CreateService(db).SaveInternalMarksAsync(PartialSave(new() { ExamRegistrationId = 1, TheoryInternal = 15f }));

        Assert.True(result.Success);
        db.Context.ChangeTracker.Clear();
        Assert.Equal(15f, (await db.Context.ExamSubjectResults.SingleAsync(r => r.Id == 1)).ObtainedMarksTheoryInternal);
        Assert.Equal(17f, (await db.Context.ExamSubjectResults.SingleAsync(r => r.Id == 600)).ObtainedMarksTheoryInternal);
        Assert.Null((await PartialRow(db)).PreviousInternal);
    }

    [Fact]
    public async Task SaveInternalMarks_KeepsTheChosenStatus()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx => SeedEarlierExam(ctx));

        await CreateService(db).SaveInternalMarksAsync(PartialSave(
            new() { ExamRegistrationId = 1, InternalStatus = MarkStatus.NotQualified }));

        db.Context.ChangeTracker.Clear();
        var row = await PartialRow(db);
        Assert.Equal(MarkStatus.NotQualified, row.InternalStatus);
        Assert.Null(row.PreviousInternal);
    }

    private static InternalMarksSaveDto PartialSave(StudentInternalMarksRowDto row) => new()
    {
        CollegeId = TestData.CollegeId,
        ExamScheduleId = MarksEntryTestSeed.ScheduleId,
        SubjectOfferingId = MarksEntryTestSeed.CurrentOfferingId,
        Students = { row }
    };

    [Fact]
    public async Task GetStudentsForInternalMarks_OnPartialSchedule_OnlyListsStudentsPinnedToThatOffering()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedInternalReview);

        var current = await CreateService(db).GetStudentsForInternalMarksAsync(
            MarksEntryTestSeed.ScheduleId, MarksEntryTestSeed.CurrentOfferingId, TestData.CollegeId);
        Assert.Equal([1], current.Students.Select(s => s.ExamRegistrationId).ToArray());
        var currentRow = Assert.Single(current.Students);
        Assert.Equal("REG1", currentRow.RegistrationNumber);
        Assert.Equal("2080", currentRow.AcademicYearName);

        var old = await CreateService(db).GetStudentsForInternalMarksAsync(
            MarksEntryTestSeed.ScheduleId, MarksEntryTestSeed.OldTheoryOfferingId, TestData.CollegeId);
        Assert.Equal([2], old.Students.Select(s => s.ExamRegistrationId).ToArray());
        var oldRow = Assert.Single(old.Students);
        Assert.Equal("REG2", oldRow.RegistrationNumber);
        Assert.Equal("2080", oldRow.AcademicYearName);
    }

    [Fact]
    public async Task SaveInternal_OnPartialSchedule_UpdatesPinnedRowInPlaceWithBatchScheme()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedInternalReview);

        var result = await CreateService(db).SaveCollegeMarksBulkAsync(
            new BulkMarksSaveDto
            {
                SubjectOfferingId = MarksEntryTestSeed.OldTheoryOfferingId,
                ExamScheduleId = MarksEntryTestSeed.ScheduleId,
                Students =
                [
                    new StudentMarksRowDto { ExamRegistrationId = 2, TheoryInternal = 10 }
                ]
            },
            TestData.CollegeId,
            MarksEntryTestSeed.AdminUserId);

        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal(1, result.SavedCount);

        var rows = await db.Context.ExamSubjectResults
            .Where(esr => esr.ExamRegistrationId == 2
                       && esr.ExamScheduleId == MarksEntryTestSeed.ScheduleId
                       && esr.IsActive)
            .ToListAsync();

        var row = Assert.Single(rows);
        Assert.Equal(MarksEntryTestSeed.OldTheoryOfferingId, row.SubjectOfferingId);
        Assert.Equal(10, row.ObtainedMarksTheoryInternal);
        Assert.Equal(MarksEntryTestSeed.BatchSchemeId, row.GradingSchemeId);
        Assert.Equal("B", row.GradeLetter);
    }

    [Fact]
    public async Task GetStudentsForInternalMarks_OnPartialSchedule_IncludesPendingRegistrationsWithPinnedRows()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddOldTheoryOffering(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);
            MarksEntryTestSeed.AddReExamStudents(ctx);

            // A re-exam form stays Pending until the college verifies it, but the
            // student already holds a pinned marks row and must appear in the list.
            var er4 = TestData.ExamRegistration(4, MarksEntryTestSeed.ScheduleId, 1);
            er4.SemesterEnrollmentId = 1;
            ctx.ExamRegistrations.Add(er4);

            ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(1, 1,
                MarksEntryTestSeed.CurrentOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial,
                theory: true, practical: true));
            ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(2, 2,
                MarksEntryTestSeed.OldTheoryOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial,
                theory: true, practical: true));
            ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(10, 4,
                MarksEntryTestSeed.OldTheoryOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial,
                theory: true, practical: true));
        });

        var old = await CreateService(db).GetStudentsForInternalMarksAsync(
            MarksEntryTestSeed.ScheduleId, MarksEntryTestSeed.OldTheoryOfferingId, TestData.CollegeId);

        Assert.Equal([2, 4], old.Students.Select(s => s.ExamRegistrationId).OrderBy(id => id).ToArray());
    }

    [Fact]
    public async Task GetMarksEntryView_WhenUserFullNameMissesMiddleName_UsesAdmissionFirstMiddleLast()
    {
        using var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            MarksEntryTestSeed.SeedPartialContext(ctx);
            MarksEntryTestSeed.AddOldTheoryOffering(ctx);
            MarksEntryTestSeed.AddPartialSchedule(ctx);

            const string userId = "stu-user-9";
            var sr = TestData.StudentRegistration(9, "stu9@test.com");
            sr.AcademicYearId = MarksEntryTestSeed.OldYearId;
            ctx.StudentRegistrations.Add(sr);

            // A legacy/stale user snapshot that omits the middle name.
            var user = TestData.User(userId, "stu9@test.com");
            user.FullName = "Ram Thapa";
            ctx.Users.Add(user);

            var admission = TestData.Admission(9, userId);
            admission.FirstName = "Ram";
            admission.MiddleName = "Bahadur";
            admission.LastName = "Thapa";
            ctx.StudentAdmissions.Add(admission);

            ctx.Set<SemesterEnrollment>().Add(TestData.Enrollment(9, 9, 1));
            ctx.ApplicationVouchers.Add(TestData.Voucher(9, 9, MarksEntryTestSeed.ScheduleId));

            var er = TestData.ExamRegistration(9, MarksEntryTestSeed.ScheduleId, 9);
            er.SemesterEnrollmentId = 9;
            er.Status = RegistrationStatus.Registered;
            er.ExamRollNumber = "R109";
            ctx.ExamRegistrations.Add(er);

            ctx.ExamSubjectResults.Add(MarksEntryTestSeed.PinnedResult(90, 9,
                MarksEntryTestSeed.OldTheoryOfferingId, MarksEntryTestSeed.ScheduleId, TestData.Partial,
                theory: true, practical: false));
        });

        var view = await CreateService(db).GetMarksEntryViewAsync(
            MarksEntryTestSeed.OldTheoryOfferingId, MarksEntryTestSeed.ScheduleId, MarksEntryTestSeed.AdminUserId);

        var row = Assert.Single(view.Students);
        Assert.Equal("Ram Bahadur Thapa", row.StudentName);
    }

    [Fact]
    public async Task SaveInternalMarks_PartialSubmit_KeepsPreviouslySavedMarks()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedMarksEntry);
        var service = Service(db.Context);

        var result = await service.SaveInternalMarksAsync(new InternalMarksSaveDto
        {
            CollegeId = TestData.CollegeId,
            ExamScheduleId = 21,
            SubjectOfferingId = 101,
            SubmitAll = true,
            Students =
            {
                new StudentInternalMarksRowDto { ExamRegistrationId = 1, TheoryInternal = null },
                new StudentInternalMarksRowDto { ExamRegistrationId = 2, TheoryInternal = 30f }
            }
        });

        Assert.True(result.Success);

        var first = await db.Context.ExamSubjectResults
            .SingleAsync(esr => esr.ExamRegistrationId == 1);
        var second = await db.Context.ExamSubjectResults
            .SingleAsync(esr => esr.ExamRegistrationId == 2);

        Assert.Equal(26f, first.ObtainedMarksTheoryInternal);
        Assert.Equal(30f, second.ObtainedMarksTheoryInternal);
        Assert.True(first.IsSubmitted);
        Assert.True(second.IsSubmitted);
    }

    [Fact]
    public async Task SaveInternalMarks_Edit_OverwritesExistingValue()
    {
        using var db = new TestDb(TestTenantContext.Standard(), SeedMarksEntry);
        var service = Service(db.Context);

        var result = await service.SaveInternalMarksAsync(new InternalMarksSaveDto
        {
            CollegeId = TestData.CollegeId,
            ExamScheduleId = 21,
            SubjectOfferingId = 101,
            SubmitAll = true,
            Students =
            {
                new StudentInternalMarksRowDto { ExamRegistrationId = 1, TheoryInternal = 28f }
            }
        });

        Assert.True(result.Success);

        var first = await db.Context.ExamSubjectResults
            .SingleAsync(esr => esr.ExamRegistrationId == 1);

        Assert.Equal(28f, first.ObtainedMarksTheoryInternal);
    }
}