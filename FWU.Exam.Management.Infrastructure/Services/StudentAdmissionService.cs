using System.Linq.Expressions;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Infrastructure.Data;
using FWU.Exam.Management.Infrastructure.Data.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

public class StudentAdmissionService(AppDbContext context, UserManager<AppUser> userManager, IUserContext userContext, ISemesterEnrollmentService semesterEnrollmentService) : IStudentAdmissionService
{
    public async Task<(List<StudentAdmission> Items, int TotalCount)> GetAdmissionsAsync(int page, int pageSize, string? search, string sort, string sortDir, int? collegeId = null, int? programId = null, DateTime? fromDate = null, DateTime? toDate = null, string? status = null)
    {
        var query = BuildQuery(search, collegeId, programId, fromDate, toDate, status);

        var totalCount = await query.CountAsync();

        query = sortDir.ToLower() == "desc"
            ? query.OrderByDescending(GetSortProperty(sort))
            : query.OrderBy(GetSortProperty(sort));

        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, totalCount);
    }

    public async Task<List<StudentAdmission>> GetFilteredItemsAsync(int page, int pageSize, string? search, string sort, string sortDir, int? collegeId = null, int? programId = null, DateTime? fromDate = null, DateTime? toDate = null, string? status = null)
    {
        var query = BuildQuery(search, collegeId, programId, fromDate, toDate, status);

        query = sortDir.ToLower() == "desc"
            ? query.OrderByDescending(GetSortProperty(sort))
            : query.OrderBy(GetSortProperty(sort));

        return await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();
    }

    // Every by-id read and write goes through the caller's scope: a college admin only
    // reaches their own college's admissions, a faculty admin only their faculty's programs.
    private IQueryable<StudentAdmission> ScopedAdmissions() =>
        context.StudentAdmissions.ApplyScope(userContext);

    private Task<bool> IsCollegeInScopeAsync(int collegeId) =>
        context.Colleges.AsNoTracking().ApplyScope(userContext).AnyAsync(c => c.Id == collegeId);

    public async Task<StudentAdmission?> GetAdmissionByIdAsync(int id)
    {
        return await ScopedAdmissions()
            .Include(sa => sa.College)
            .Include(sa => sa.Program)
            .Include(sa => sa.Batch)
            .Include(sa => sa.ProgramGroup)
            .AsNoTracking()
            .FirstOrDefaultAsync(sa => sa.Id == id);
    }

    public async Task<int?> CreateAdmissionAsync(StudentAdmission admission)
    {
        if (!await IsCollegeInScopeAsync(admission.CollegeId))
            return null;

        // The entity is bound straight from the form, so the key and tenant are never
        // taken from it: the database assigns the id and the interceptor the tenant.
        admission.Id = 0;
        admission.TenantId = 0;

        context.StudentAdmissions.Add(admission);
        await context.SaveChangesAsync();
        return admission.Id;
    }

    public async Task<bool> UpdateAdmissionAsync(StudentAdmission admission)
    {
        var existing = await ScopedAdmissions()
            .AsTracking()
            .FirstOrDefaultAsync(sa => sa.Id == admission.Id);
        if (existing == null) return false;

        if (admission.CollegeId != existing.CollegeId && !await IsCollegeInScopeAsync(admission.CollegeId))
            return false;

        existing.ProgramsId = admission.ProgramsId;
        existing.CollegeId = admission.CollegeId;
        existing.AcademicYearId = admission.AcademicYearId;
        existing.AdmissionDate = admission.AdmissionDate;
        existing.CheckedBy = admission.CheckedBy;
        existing.IsCompleted = admission.IsCompleted;
        existing.IsActive = admission.IsActive;
        existing.CollegeRollNumber = admission.CollegeRollNumber;
        existing.FirstName = admission.FirstName;
        existing.MiddleName = admission.MiddleName;
        existing.LastName = admission.LastName;
        existing.NepaliName = admission.NepaliName;
        existing.DateOfBirthBS = admission.DateOfBirthBS;
        existing.DateOfBirthAD = admission.DateOfBirthAD;
        existing.GenderId = admission.GenderId;
        existing.ContactNumber = admission.ContactNumber;
        existing.Phone = admission.Phone;
        existing.Email = admission.Email;
        existing.HasFeeExemption = admission.HasFeeExemption;

        // Which login an admission belongs to decides whose marks and payments the student
        // sees. Re-linking it is a SuperAdmin repair, not something an edit form can do.
        if (userContext.IsSuperAdmin)
            existing.AppUserId = string.IsNullOrWhiteSpace(admission.AppUserId) ? null : admission.AppUserId.Trim();

        await context.SaveChangesAsync();
        return true;
    }

    public async Task DeleteAdmissionAsync(int id)
    {
        var admission = await ScopedAdmissions().FirstOrDefaultAsync(sa => sa.Id == id);
        if (admission != null)
        {
            context.StudentAdmissions.Remove(admission);
            await context.SaveChangesAsync();
        }
    }

    public async Task<bool> AdmissionExistsAsync(int id)
    {
        return await ScopedAdmissions().AnyAsync(sa => sa.Id == id);
    }

    public async Task<bool> CompleteAdmissionAsync(int id, string userId)
    {
        var admission = await ScopedAdmissions()
            .FirstOrDefaultAsync(sa => sa.Id == id);
        if (admission == null)
            return false;

        admission.IsCompleted = true;
        admission.CheckedBy = int.TryParse(userId, out var parsed) ? parsed : null;

        await semesterEnrollmentService.EnrollInFirstSemesterAsync(admission.Id);

        await context.SaveChangesAsync();
        return true;
    }

    public async Task<List<Program>> GetCollegeProgramsAsync(int collegeId)
    {
        return await context.CollegePrograms
            .Where(cp => cp.CollegeId == collegeId && cp.IsActive)
            .Include(cp => cp.Program)
            .Select(cp => cp.Program!)
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<List<SelectOption>> GetCollegeSelectListAsync()
    {
        return await context.Colleges
            .AsNoTracking()
            .ApplyScope(userContext)
            .OrderBy(c => c.Name)
            .Select(c => new SelectOption { Id = c.Id, Name = c.Name })
            .ToListAsync();
    }

    public async Task<StudentAdmission?> GetAdmissionByUserIdAsync(string userId)
    {
        return await context.StudentAdmissions
            .Include(sa => sa.College)
            .Include(sa => sa.Program)
            .AsNoTracking()
            .FirstOrDefaultAsync(sa => sa.AppUserId == userId);
    }

    public async Task<List<StudentRegistration>> GetAvailableStudentRegistrationsAsync(int collegeId)
    {
        var admittedEmails = await context.StudentAdmissions
            .Where(sa => sa.IsActive)
            .Join(context.Users,
                sa => sa.AppUserId,
                u => u.Id,
                (sa, u) => u.Email)
            .Distinct()
            .ToListAsync();

        return await context.StudentRegistrations
            .AsNoTracking()
            .Include(sr => sr.Program)
            .Where(sr => sr.CollegeId == collegeId && sr.IsActive)
            .Where(sr => sr.StudentAdmissionId == null)
            .Where(sr => sr.Email != null && !admittedEmails.Contains(sr.Email))
            .OrderBy(sr => sr.RegistrationNumber)
            .ToListAsync();
    }

    public async Task<string?> ResolveStudentUserIdAsync(StudentRegistration registration)
    {
        // Student logins are named after the registration number. Accounts created before a
        // number was issued use the email as the login name. The email address alone is never
        // used to pick an account: any admin can type any address into a registration.
        AppUser? user = null;
        if (!string.IsNullOrWhiteSpace(registration.RegistrationNumber))
        {
            // Another registration, in any tenant, with the same number may own the account
            // of that name. Leave the admission unlinked rather than guess.
            if (await RegistrationNumberOwnership.IsHeldByAnotherRegistrationAsync(context, registration.RegistrationNumber, registration.Id))
                return null;

            user = await userManager.FindByNameAsync(registration.RegistrationNumber);
        }
        else if (!string.IsNullOrWhiteSpace(registration.Email))
        {
            user = await userManager.FindByNameAsync(registration.Email);
        }

        if (user == null)
            return null;

        var roles = await userManager.GetRolesAsync(user);
        return roles.Any(r => !string.Equals(r, Role.Student, StringComparison.OrdinalIgnoreCase))
            ? null
            : user.Id;
    }

    private IQueryable<StudentAdmission> BuildQuery(string? search, int? collegeId = null, int? programId = null, DateTime? fromDate = null, DateTime? toDate = null, string? status = null)
    {
        var query = ScopedAdmissions()
            .Include(sa => sa.College)
            .Include(sa => sa.Program)
            .AsNoTracking();

        if (collegeId.HasValue)
            query = query.Where(sa => sa.CollegeId == collegeId.Value);

        if (programId.HasValue)
            query = query.Where(sa => sa.ProgramsId == programId.Value);

        if (fromDate.HasValue)
            query = query.Where(sa => sa.AdmissionDate >= fromDate.Value);

        if (toDate.HasValue)
            query = query.Where(sa => sa.AdmissionDate <= toDate.Value.Date.AddDays(1).AddTicks(-1));

        if (!string.IsNullOrEmpty(status))
        {
            status = status.Trim();
            if (status.Equals("Completed", StringComparison.OrdinalIgnoreCase))
                query = query.Where(sa => sa.IsCompleted);
            else if (status.Equals("Pending", StringComparison.OrdinalIgnoreCase))
                query = query.Where(sa => !sa.IsCompleted);
            else if (status.Equals("Active", StringComparison.OrdinalIgnoreCase))
                query = query.Where(sa => sa.IsActive);
            else if (status.Equals("Inactive", StringComparison.OrdinalIgnoreCase))
                query = query.Where(sa => !sa.IsActive);
        }

        if (!string.IsNullOrEmpty(search))
        {
            query = query.Where(sa =>
                (sa.CollegeRollNumber ?? "").Contains(search) ||
                sa.College!.Name.Contains(search) ||
                sa.Program!.ProgramName.Contains(search) ||
                ((sa.FirstName + (sa.MiddleName != null ? " " + sa.MiddleName : "") + (sa.LastName != null ? " " + sa.LastName : "")).Contains(search)));
        }

        return query;
    }

    private static Expression<Func<StudentAdmission, object>> GetSortProperty(string sort)
    {
        return sort.ToLower() switch
        {
            "program" => sa => sa.Program != null ? sa.Program.ProgramName : "",
            "college" => sa => sa.College != null ? sa.College.Name : "",
            "collegerollnumber" => sa => sa.CollegeRollNumber ?? "",
            "admissiondate" => sa => sa.AdmissionDate,
            "iscompleted" => sa => sa.IsCompleted,
            "isactive" => sa => sa.IsActive,
            _ => sa => sa.AdmissionDate
        };
    }
}
