using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data.Models;
using FWU.Exam.Management.Web.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace FWU.Exam.Management.Web.Controllers;

[Authorize]
public class DashboardController(IDashboardService dashboardService, IStudentDashboardService studentDashboardService, UserManager<AppUser> userManager, AppDbContext context, IMemoryCache cache) : Controller
{
    private static readonly TimeSpan StatsCacheDuration = TimeSpan.FromMinutes(2);

    public async Task<IActionResult> Index()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var roles = await userManager.GetRolesAsync(user);
        var primaryRole = roles.FirstOrDefault() ?? Role.Student;

        DashboardStats stats;
        string? scopeWarning = null;
        if (primaryRole == Role.CollegeAdmin && user.CollegeId.HasValue)
        {
            stats = await CachedStatsAsync(user.Id, () => dashboardService.GetCollegeDashboardStatsAsync(user.CollegeId.Value));
        }
        else if (primaryRole == Role.CollegeAdmin)
        {
            scopeWarning = "Your account is not linked to a college. Ask a faculty admin to assign your college, then reload this page.";
            stats = new DashboardStats();
        }
        else if (primaryRole == Role.FacultyAdmin && !user.FacultyId.HasValue)
        {
            scopeWarning = "Your account is not linked to a faculty. Ask a super admin to assign your faculty, then reload this page.";
            stats = new DashboardStats();
        }
        else if (primaryRole is Role.SuperAdmin or Role.FacultyAdmin)
        {
            stats = await CachedStatsAsync(user.Id, dashboardService.GetDashboardStatsAsync);
        }
        else
        {
            // The student dashboard shows none of these counts.
            stats = new DashboardStats();
        }
        ViewData["ScopeWarning"] = scopeWarning;

        var vm = new DashboardViewModel
        {
            CurrentRole = primaryRole,
            UserName = user.UserName ?? user.Email ?? "User",
            TotalFaculties = stats.TotalFaculties,
            TotalUsers = stats.TotalUsers,
            TotalRoles = stats.TotalRoles,
            TotalColleges = stats.TotalColleges,
            TotalPrograms = stats.TotalPrograms,
            TotalStudents = stats.TotalStudents,
            TotalExamSchedules = stats.TotalExamSchedules,
            TotalExamRegistrations = stats.TotalExamRegistrations,
            TotalSubjects = stats.TotalSubjects,
            TotalAcademicYears = stats.TotalAcademicYears,
            TotalBanks = stats.TotalBanks,
            TotalBoards = stats.TotalBoards,
            TotalBatches = stats.TotalBatches,
            ActiveColleges = stats.ActiveColleges,
            ActivePrograms = stats.ActivePrograms,
            ActiveStudents = stats.ActiveStudents,
            ActiveExamSchedules = stats.ActiveExamSchedules
        };

        if (primaryRole == Role.Student)
        {
            await PopulateStudentData(vm, user);
        }
        else if (primaryRole == Role.CollegeAdmin && user.CollegeId.HasValue)
        {
            vm.ExamSchedules = await context.ExamSchedules
                .Include(es => es.Program).ThenInclude(p => p!.CollegePrograms)
                .Include(es => es.SemesterInstance)
                .Where(es => es.IsActive && es.Program != null && es.Program.CollegePrograms!.Any(cp => cp.CollegeId == user.CollegeId.Value))
                .OrderByDescending(es => es.StartDate)
                .Take(10)
                .ToListAsync();
        }

        return primaryRole switch
        {
            Role.SuperAdmin => View("SuperAdmin", vm),
            Role.FacultyAdmin => View("FacultyAdmin", vm),
            Role.CollegeAdmin => View("CollegeAdmin", vm),
            Role.Student => View("Student", vm),
            _ => View("Student", vm)
        };
    }

    // The counts depend on the user's scope and on the tenant in the URL, so both are in the key.
    private async Task<DashboardStats> CachedStatsAsync(string userId, Func<Task<DashboardStats>> load)
    {
        var key = $"dashboard_stats:{HttpContext.Items["TenantCode"]}:{userId}";
        if (cache.TryGetValue(key, out DashboardStats? cached) && cached != null)
            return cached;

        var stats = await load();
        cache.Set(key, stats, StatsCacheDuration);
        return stats;
    }

    private async Task PopulateStudentData(DashboardViewModel vm, AppUser user)
    {
        var registration = await studentDashboardService.GetStudentRegistrationByUserIdAsync(user.Id);
        if (registration == null) return;

        vm.StudentName = registration.FirstName.GetFullName(registration.MiddleName, registration.LastName);
        vm.RegistrationNumber = registration.RegistrationNumber;
        vm.CollegeName = registration.College?.Name;
        vm.AcademicYearName = registration.AcademicYear?.AcademicYearName;
        vm.LevelName = registration.Level?.LevelName;

        var admission = await studentDashboardService.GetStudentAdmissionByUserIdAsync(user.Id);
        int programId;
        if (admission != null)
        {
            programId = admission.ProgramsId;
        }
        else if (registration.ProgramId.HasValue)
        {
            programId = registration.ProgramId.Value;
        }
        else
        {
            return;
        }

        var program = await context.Programs.FindAsync(programId);
        vm.StudentProgramName = program?.ProgramName;
        vm.StudentProgramCode = program?.ProgramCode;

        var examSchedules = await studentDashboardService.GetExamSchedulesForStudentAsync(registration, user.Id);
        vm.ExamSchedules = examSchedules;

        var allSubjectOfferings = await studentDashboardService.GetSubjectOfferingsForStudentAsync(user.Id, programId);

        vm.SubjectOfferings = allSubjectOfferings;
    }
}
