using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Infrastructure.Services;
using FWU.Exam.Management.Web.Areas.Exams.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// The subject timetable on an exam schedule's Details page: the exam center and batch
/// dropdowns, and saving the subject exam dates (exam slots).
/// </summary>
/// <remarks>
/// Each test clears the change tracker before acting, because a web request starts
/// with an empty context. Without that, the schedule's semester seeded here is still
/// tracked and would hide a missing Include, which is how the save crash went unseen.
/// </remarks>
public class ExamScheduleSlotTests
{
    private const int ScheduleId = 11;
    private const int OfferingId = 101; // SeedBase: semester 1, program 1
    private const int CenterId = 1;
    private const int BatchId = 1;

    // Schedule 11 runs from SlotEnd - 15 days to SlotEnd (TestData.Schedule).
    private static readonly DateOnly SlotEnd = DateOnly.FromDateTime(DateTime.Today.AddDays(30));

    private static TestDb SlotDb(Action<AppDbContext>? extra = null)
    {
        var db = new TestDb(TestTenantContext.Standard(), ctx =>
        {
            TestData.SeedBase(ctx);
            ctx.ExamSchedules.Add(TestData.Schedule(ScheduleId, 1, TestData.Regular, SlotEnd, null));
            ctx.ExamCenters.Add(new ExamCenter
            {
                Id = CenterId,
                TenantId = TestData.TenantId,
                ExamScheduleId = ScheduleId,
                Code = "C1",
                IsActive = true
            });
            ctx.Batches.Add(new Batch
            {
                Id = BatchId,
                AcademicYearId = TestData.AcademicYearId,
                BatchName = "2081 Batch",
                IsActive = true
            });
            extra?.Invoke(ctx);
        });
        db.Context.ChangeTracker.Clear();
        return db;
    }

    private static ExamScheduleService CreateService(TestDb db, TestUserContext? user = null) =>
        new(db.Context, user ?? new TestUserContext(), TestTenantContext.Standard());

    private static string Day(int daysBeforeEnd) => SlotEnd.AddDays(-daysBeforeEnd).ToString("yyyy-MM-dd");

    [Fact]
    public async Task SaveExamSlotsAsync_AddsSlot_WhenScheduleIsNotYetLoaded()
    {
        using var db = SlotDb();

        var result = await CreateService(db).SaveExamSlotsAsync(
            ScheduleId, BatchId, [OfferingId], [CenterId], [Day(5)], ["09:00"], ["12:00"], ["Hall A"]);

        Assert.Empty(result.Errors);
        Assert.Equal(1, result.Added);
        Assert.Equal(0, result.Updated);

        var slot = Assert.Single(await db.Context.ExamSlots.AsNoTracking().ToListAsync());
        Assert.Equal(ScheduleId, slot.ExamScheduleId);
        Assert.Equal(OfferingId, slot.SubjectOfferingId);
        Assert.Equal(CenterId, slot.ExamCenterId);
        Assert.Equal(BatchId, slot.BatchId);
        Assert.Equal(Day(5), slot.ExamDate);
        Assert.Equal(new TimeOnly(9, 0), slot.StartTime);
        Assert.Equal(new TimeOnly(12, 0), slot.EndTime);
        Assert.Equal("Hall A", slot.Remarks);
        Assert.Equal(TestData.TenantId, slot.TenantId);
    }

    [Fact]
    public async Task SaveExamSlotsAsync_UpdatesExistingSlot_WhenScheduleIsNotYetLoaded()
    {
        using var db = SlotDb(ctx => ctx.ExamSlots.Add(new ExamSlot
        {
            Id = 1,
            TenantId = TestData.TenantId,
            ExamScheduleId = ScheduleId,
            SubjectOfferingId = OfferingId,
            ExamCenterId = CenterId,
            BatchId = BatchId,
            ExamDate = Day(10),
            StartTime = new TimeOnly(10, 0),
            EndTime = new TimeOnly(13, 0)
        }));

        // Center and batch left at "-- Select --" (0) keep what the slot already has.
        var result = await CreateService(db).SaveExamSlotsAsync(
            ScheduleId, 0, [OfferingId], [0], [Day(2)], null, null, null);

        Assert.Empty(result.Errors);
        Assert.Equal(0, result.Added);
        Assert.Equal(1, result.Updated);

        var slot = Assert.Single(await db.Context.ExamSlots.AsNoTracking().ToListAsync());
        Assert.Equal(Day(2), slot.ExamDate);
        Assert.Equal(CenterId, slot.ExamCenterId);
        Assert.Equal(BatchId, slot.BatchId);
        // No time posted: the schedule's own times apply.
        Assert.Equal(new TimeOnly(10, 0), slot.StartTime);
        Assert.Equal(new TimeOnly(13, 0), slot.EndTime);
    }

    [Fact]
    public async Task SaveExamSlotsAsync_RejectsDateAfterScheduleEnd_AndSavesNothing()
    {
        using var db = SlotDb();

        var result = await CreateService(db).SaveExamSlotsAsync(
            ScheduleId, BatchId, [OfferingId], [CenterId], [Day(-1)], null, null, null);

        Assert.Single(result.Errors);
        Assert.Contains("after the schedule end date", result.Errors[0]);
        Assert.False(await db.Context.ExamSlots.AnyAsync());
    }

    [Fact]
    public async Task SaveExamSlotsAsync_ReturnsError_WhenScheduleDoesNotExist()
    {
        using var db = SlotDb();

        var result = await CreateService(db).SaveExamSlotsAsync(
            999, BatchId, [OfferingId], [CenterId], [Day(5)], null, null, null);

        Assert.Equal("Exam schedule not found.", Assert.Single(result.Errors));
    }

    [Fact]
    public async Task Details_FillsExamCenterAndBatchDropdowns()
    {
        using var db = SlotDb();
        var user = new TestUserContext();
        user.SetUser("admin", null, null, [], [Role.SuperAdmin]);
        var controller = new ExamSchedulesController(CreateService(db, user), new TestAuditLogWriter());

        var result = await controller.Details(ScheduleId);

        Assert.IsType<ViewResult>(result);
        // Details.cshtml reads both as List<SelectListItem>; anything else shows an empty dropdown.
        var centers = Assert.IsType<List<SelectListItem>>(controller.ViewData["ExamCenters"]);
        Assert.Equal(CenterId.ToString(), Assert.Single(centers).Value);
        var batches = Assert.IsType<List<SelectListItem>>(controller.ViewData["Batches"]);
        Assert.Equal(BatchId.ToString(), Assert.Single(batches).Value);
    }
}
