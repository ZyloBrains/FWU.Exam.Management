using System.Security.Claims;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Location;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Exceptions;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Domain.Validation;
using FWU.Exam.Management.Infrastructure.Data;
using FWU.Exam.Management.Infrastructure.Data.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FWU.Exam.Management.Infrastructure.Services;
public class StudentRegistrationService(AppDbContext context, UserManager<AppUser> userManager, ILogger<StudentRegistrationService> logger, IGumpNowEmailService gumpEmailService, ISmsService smsService, IUserContext userContext) : IStudentRegistrationService
{
    private const string MustChangePasswordClaimType = "must_change_password";

    public async Task<List<StudentRegistration>> GetAllStudentRegistrationsAsync(List<int>? collegeIds = null, string? academicYear = null, int? facultyId = null, int? collegeId = null, int? levelId = null, string? status = null)
    {
        var query = context.StudentRegistrations
            .Include(s => s.AcademicYear)
            .Include(s => s.Level)
            .Include(s => s.Faculty)
            .Include(s => s.Program)
            .Include(s => s.College)
            .Include(s => s.Gender)
            .Include(s => s.StudentCategory)
            .Include(s => s.PermanentAddress)
                .ThenInclude(a => a!.LocalLevel)
                .ThenInclude(ll => ll!.District)
                .ThenInclude(d => d!.Province)
            .Include(s => s.StudentGuardians)
            .Include(s => s.StudentQualifications)
                .ThenInclude(q => q.Board)
            .Include(s => s.StudentQualifications)
                .ThenInclude(q => q.PreviousLevel)
            .AsNoTracking();
        query = query.ApplyScope(userContext);

        if (userContext.IsSuperAdmin && collegeIds != null && collegeIds.Count > 0)
        {
            query = query.Where(s => collegeIds.Contains(s.CollegeId));
        }

        if (!string.IsNullOrWhiteSpace(academicYear))
            query = query.Where(s => s.AcademicYear != null && s.AcademicYear.AcademicYearName == academicYear);
        if (facultyId.HasValue)
            query = query.Where(s => s.FacultyId == facultyId.Value);
        if (collegeId.HasValue)
            query = query.Where(s => s.CollegeId == collegeId.Value);
        if (levelId.HasValue)
            query = query.Where(s => s.LevelId == levelId.Value);
        if (!string.IsNullOrWhiteSpace(status))
        {
            var isActive = status.ToLower() == "active";
            query = query.Where(s => s.IsActive == isActive);
        }

        return await query
            .OrderByDescending(s => s.Id)
            .ToListAsync();
    }

    public async Task<StudentRegistration?> GetStudentRegistrationByIdAsync(int id)
    {
        return await context.StudentRegistrations
            .Include(s => s.AcademicYear)
            .Include(s => s.Level)
            .Include(s => s.Faculty)
            .Include(s => s.Program)
            .Include(s => s.College)
            .Include(s => s.Gender)
            .Include(s => s.StudentCategory)
            .Include(s => s.Ethnicity)
            .Include(s => s.PermanentAddress)
                .ThenInclude(a => a!.LocalLevel)
                .ThenInclude(ll => ll!.District)
                .ThenInclude(d => d!.Province)
            .Include(s => s.CurrentAddress)
            .Include(s => s.StudentAdmission)
            .ApplyScope(userContext)
            .FirstOrDefaultAsync(m => m.Id == id);
    }

    public async Task<int> CreateStudentRegistrationAsync(StudentRegistration studentRegistration, string? permanentLocalLevelId, string? permanentWardNumber, string? permanentToleStreet, string? permanentHouseNumber)
    {
        // Only the Excel import supplies a number; the form leaves it to the generator.
        studentRegistration.RegistrationNumber = string.IsNullOrWhiteSpace(studentRegistration.RegistrationNumber)
            ? null
            : studentRegistration.RegistrationNumber.Trim();
        if (studentRegistration.RegistrationNumber != null && !RegistrationNumberRules.IsWellFormed(studentRegistration.RegistrationNumber))
            throw new StudentAccountConflictException(
                $"Registration number \"{studentRegistration.RegistrationNumber}\" is not valid. Use only letters, digits, '-', '.' and '_' (at most {RegistrationNumberRules.MaxLength} characters), or leave it blank so one is generated.",
                nameof(StudentRegistration.RegistrationNumber));

        // Registration numbers are unique across the whole system.
        if (await RegistrationNumberOwnership.IsHeldByAnotherRegistrationAsync(context, studentRegistration.RegistrationNumber, studentRegistration.Id))
            throw new StudentAccountConflictException(
                $"Registration number {studentRegistration.RegistrationNumber} is already used by another student's registration. Leave it blank so one is generated.",
                nameof(StudentRegistration.RegistrationNumber));

        using var transaction = await context.Database.BeginTransactionAsync();

        try
        {
            if (!string.IsNullOrEmpty(permanentLocalLevelId))
            {
                var permanentAddress = new Address
                {
                    LocalLevelId = int.Parse(permanentLocalLevelId),
                    WardNumber = string.IsNullOrEmpty(permanentWardNumber) ? null : int.Parse(permanentWardNumber),
                    ToleStreet = permanentToleStreet,
                    HouseNumber = permanentHouseNumber,
                    AddressType = AddressType.Permanent,
                    IsActive = true
                };
                context.Addresses.Add(permanentAddress);
                await context.SaveChangesAsync();
                studentRegistration.PermanentAddressId = permanentAddress.Id;
            }

            studentRegistration.IsActive = true;
            context.StudentRegistrations.Add(studentRegistration);
            await context.SaveChangesAsync();

            // Generate the registration number before creating the AppUser so the user's
            // UserName can be set to the registration number directly.
            // A brand-new registration has no legacy account to adopt, so the legacy
            // email link is switched off for both calls.
            var registrationNumber = await GenerateRegistrationNumberCoreAsync(studentRegistration.Id, allowLegacyEmailLink: false);

            await EnsureStudentAppUserAsync(studentRegistration, previousEmail: null, isNewRegistration: true);

            await transaction.CommitAsync();

            await SendStudentRegistrationNotificationsAsync(studentRegistration, registrationNumber);

            return studentRegistration.Id;
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task UpdateStudentRegistrationAsync(StudentRegistration studentRegistration, string? permanentLocalLevelId, string? permanentWardNumber, string? permanentToleStreet, string? permanentHouseNumber)
    {
        using var transaction = await context.Database.BeginTransactionAsync();

        try
        {
            // Scoped read: an admin can only update a registration they are allowed to see.
            var existingRegistration = await context.StudentRegistrations.AsNoTracking()
                .ApplyScope(userContext)
                .FirstOrDefaultAsync(r => r.Id == studentRegistration.Id)
                ?? throw new KeyNotFoundException($"Student registration {studentRegistration.Id} was not found.");

            studentRegistration.TenantId = existingRegistration.TenantId;
            studentRegistration.StudentAdmissionId = existingRegistration.StudentAdmissionId;

            if (!string.IsNullOrEmpty(permanentLocalLevelId))
            {
                var address = await context.Addresses.FindAsync(studentRegistration.PermanentAddressId);
                if (address == null)
                {
                    address = new Address
                    {
                        LocalLevelId = int.Parse(permanentLocalLevelId),
                        WardNumber = string.IsNullOrEmpty(permanentWardNumber) ? null : int.Parse(permanentWardNumber),
                        ToleStreet = permanentToleStreet,
                        HouseNumber = permanentHouseNumber,
                        AddressType = AddressType.Permanent,
                        IsActive = true
                    };
                    context.Addresses.Add(address);
                    await context.SaveChangesAsync();
                    studentRegistration.PermanentAddressId = address.Id;
                }
                else
                {
                    address.LocalLevelId = int.Parse(permanentLocalLevelId);
                    address.WardNumber = string.IsNullOrEmpty(permanentWardNumber) ? null : int.Parse(permanentWardNumber);
                    address.ToleStreet = permanentToleStreet;
                    address.HouseNumber = permanentHouseNumber;
                    context.Addresses.Update(address);
                }
            }

            if (!string.IsNullOrEmpty(existingRegistration.RegistrationNumber))
            {
                studentRegistration.RegistrationNumber = existingRegistration.RegistrationNumber;
                studentRegistration.IsRegistrationNumberGenerated = existingRegistration.IsRegistrationNumberGenerated;
                studentRegistration.StudentRegistrationIndex = existingRegistration.StudentRegistrationIndex;
            }

            context.StudentRegistrations.Update(studentRegistration);
            await context.SaveChangesAsync();

            await EnsureStudentAppUserAsync(studentRegistration, existingRegistration.Email, isNewRegistration: false);

            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task DeleteStudentRegistrationAsync(int id)
    {
        var studentRegistration = await context.StudentRegistrations
            .Include(sr => sr.StudentGuardians)
            .Include(sr => sr.StudentQualifications)
            .Include(sr => sr.ApplicationVouchers)
            .Include(sr => sr.PaymentRequestLogs)
            .Include(sr => sr.StudentAdmission)
            .ApplyScope(userContext)
            .FirstOrDefaultAsync(sr => sr.Id == id);
        if (studentRegistration != null)
        {
            if (studentRegistration.StudentGuardians?.Count > 0)
                context.StudentGuardians.RemoveRange(studentRegistration.StudentGuardians);
            if (studentRegistration.StudentQualifications?.Count > 0)
                context.StudentQualifications.RemoveRange(studentRegistration.StudentQualifications);
            if (studentRegistration.ApplicationVouchers?.Count > 0)
                context.ApplicationVouchers.RemoveRange(studentRegistration.ApplicationVouchers);
            if (studentRegistration.PaymentRequestLogs?.Count > 0)
                context.PaymentRequestLogs.RemoveRange(studentRegistration.PaymentRequestLogs);
            if (studentRegistration.StudentAdmission != null)
                context.StudentAdmissions.Remove(studentRegistration.StudentAdmission);

            context.StudentRegistrations.Remove(studentRegistration);
            await context.SaveChangesAsync();
        }
    }

    public async Task<string?> GenerateRegistrationNumberAsync(int studentRegistrationId)
    {
        var inScope = await context.StudentRegistrations.AsNoTracking()
            .ApplyScope(userContext)
            .AnyAsync(s => s.Id == studentRegistrationId);
        if (!inScope) return null;

        return await GenerateRegistrationNumberCoreAsync(studentRegistrationId, allowLegacyEmailLink: true);
    }

    private async Task<string?> GenerateRegistrationNumberCoreAsync(int studentRegistrationId, bool allowLegacyEmailLink)
    {
        var student = await context.StudentRegistrations
            .Include(s => s.AcademicYear)
            .Include(s => s.Level)
            .Include(s => s.Faculty)
            .Include(s => s.Program)
            .FirstOrDefaultAsync(s => s.Id == studentRegistrationId);

        if (student == null) return null;

        // Captured before a number is assigned: an account created while the registration
        // had no number was named after its email, and is renamed to the number below.
        var legacyEmail = allowLegacyEmailLink ? student.Email : null;

        if (student.IsRegistrationNumberGenerated == true)
        {
            await SyncStudentUserNameAsync(student, legacyEmail);
            return student.RegistrationNumber;
        }
        if (!string.IsNullOrEmpty(student.RegistrationNumber))
        {
            student.IsRegistrationNumberGenerated = true;
            await context.SaveChangesAsync();
            await SyncStudentUserNameAsync(student, legacyEmail);
            return student.RegistrationNumber;
        }

        var maxIndex = await context.StudentRegistrations
            .Where(s => s.AcademicYearId == student.AcademicYearId && s.StudentRegistrationIndex != null)
            .MaxAsync(s => (int?)s.StudentRegistrationIndex) ?? 0;

        // The index above counts this tenant's registrations only, and the parts of the
        // number are not unique to a tenant, so the first candidate can already be in use
        // elsewhere. A registration number is unique across the whole system and names the
        // student's login account: skip any candidate another registration carries or an
        // existing account (for example one left by a deleted registration) is named after.
        const int maxAttempts = 1000;
        var newIndex = maxIndex + 1;
        string candidate;
        for (var attempt = 0; ; attempt++, newIndex++)
        {
            if (attempt == maxAttempts)
                throw new InvalidOperationException($"Could not find a free registration number for student registration {student.Id}.");

            candidate = $"{student.Faculty?.ShortName ?? "00"}-{student.AcademicYear?.AcademicYearCode ?? "0"}-{student.LevelId}-{student.ProgramId}-{newIndex:D4}";
            if (!await RegistrationNumberOwnership.IsHeldByAnotherRegistrationAsync(context, candidate, student.Id)
                && await userManager.FindByNameAsync(candidate) == null)
                break;
        }

        student.StudentRegistrationIndex = newIndex;
        student.RegistrationNumber = candidate;

        student.IsRegistrationNumberGenerated = true;
        await context.SaveChangesAsync();

        await SyncStudentUserNameAsync(student, legacyEmail);

        return student.RegistrationNumber;
    }

    private async Task SyncStudentUserNameAsync(StudentRegistration student, string? legacyEmail)
    {
        if (string.IsNullOrWhiteSpace(student.RegistrationNumber))
            return;

        AppUser? user;
        try
        {
            user = await FindLinkedStudentUserAsync(student, legacyEmail);
        }
        catch (StudentAccountConflictException ex)
        {
            // Never rename an account that isn't a plain student account.
            logger.LogWarning("Skipped UserName sync for student {Id}: {Reason}", student.Id, ex.Message);
            return;
        }

        if (user == null || string.Equals(user.UserName, student.RegistrationNumber, StringComparison.OrdinalIgnoreCase))
            return;

        if (await NumberIsHeldByAnotherRegistrationAsync(student))
        {
            logger.LogWarning(
                "Skipped UserName sync for student {Id}: registration number {RegistrationNumber} is also carried by another registration.",
                student.Id, student.RegistrationNumber);
            return;
        }

        user.UserName = student.RegistrationNumber;
        var result = await userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => e.Description));
            logger.LogWarning("Failed to sync UserName to registration number for student {Id}: {Errors}", student.Id, errors);
        }
    }

    private Task<bool> NumberIsHeldByAnotherRegistrationAsync(StudentRegistration registration) =>
        RegistrationNumberOwnership.IsHeldByAnotherRegistrationAsync(context, registration.RegistrationNumber, registration.Id);

    private StudentAccountConflictException SharedNumberConflict(StudentRegistration registration)
    {
        logger.LogWarning(
            "Student registration {RegistrationId} carries registration number {RegistrationNumber}, which another registration also holds; refusing to bind an account.",
            registration.Id, registration.RegistrationNumber);
        return new StudentAccountConflictException(
            $"Registration number {registration.RegistrationNumber} already belongs to another student's registration, so this registration cannot be linked to a login account. "
            + "In an import, leave the registration number blank so one is generated. For a registration that already has this number, a system administrator must resolve the duplicate.");
    }

    /// <summary>
    /// Finds the login account that already belongs to an existing registration. An account
    /// is only ever matched through:
    /// <list type="number">
    /// <item>the AppUserId on the registration's admission, which administrators set;</item>
    /// <item>its UserName is the registration number, and no other registration in any
    /// tenant carries that number;</item>
    /// <item>(legacy) its UserName is the email this registration already had on file,
    /// from before registration numbers became the login id.</item>
    /// </list>
    /// The email typed on the form is never used to find an account: doing so let anyone
    /// who can save a registration take over whichever account owned that email. A number
    /// that another registration also carries is refused rather than matched, because the
    /// account of that name may be the other student's. A registration that has just been
    /// created never adopts an existing account at all; see
    /// <see cref="EnsureStudentAppUserAsync"/>.
    /// Throws <see cref="StudentAccountConflictException"/> for a shared number, and when
    /// the linked account holds any role other than Student.
    /// </summary>
    private async Task<AppUser?> FindLinkedStudentUserAsync(StudentRegistration registration, string? legacyEmail)
    {
        AppUser? user = null;

        if (registration.StudentAdmissionId != null)
        {
            var appUserId = await context.StudentAdmissions
                .AsNoTracking()
                .Where(sa => sa.Id == registration.StudentAdmissionId.Value && sa.AppUserId != null)
                .Select(sa => sa.AppUserId!)
                .FirstOrDefaultAsync();
            if (!string.IsNullOrWhiteSpace(appUserId))
                user = await userManager.FindByIdAsync(appUserId);
        }

        if (user == null && !string.IsNullOrWhiteSpace(registration.RegistrationNumber))
        {
            if (await NumberIsHeldByAnotherRegistrationAsync(registration))
                throw SharedNumberConflict(registration);

            user = await userManager.FindByNameAsync(registration.RegistrationNumber);
        }

        if (user == null && !string.IsNullOrWhiteSpace(legacyEmail))
            user = await userManager.FindByNameAsync(legacyEmail);

        if (user == null)
            return null;

        var roles = await userManager.GetRolesAsync(user);
        if (roles.Any(r => !string.Equals(r, Role.Student, StringComparison.OrdinalIgnoreCase)))
        {
            logger.LogWarning(
                "Student registration {RegistrationId} resolves to non-student account {UserId}; refusing to bind it.",
                registration.Id, user.Id);
            throw new StudentAccountConflictException(
                "The login account linked to this registration is not a student account. Use a different registration number or contact the system administrator.");
        }

        return user;
    }

    /// <summary>
    /// Rejects an email that some other login account already uses. Without this a
    /// registration could copy another account's email onto the student's account.
    /// </summary>
    private async Task EnsureEmailNotUsedByAnotherAccountAsync(string? email, string? linkedUserId)
    {
        if (string.IsNullOrWhiteSpace(email))
            return;

        var normalizedEmail = userManager.NormalizeEmail(email);
        var takenByAnother = await userManager.Users
            .AnyAsync(u => u.NormalizedEmail == normalizedEmail && u.Id != linkedUserId);

        if (takenByAnother)
            throw new StudentAccountConflictException(
                "This email address already belongs to another account. Enter a different email for the student.",
                nameof(StudentRegistration.Email));
    }

    public async Task<bool> StudentRegistrationExistsAsync(int id)
    {
        return await context.StudentRegistrations.AnyAsync(e => e.Id == id);
    }

    public async Task<(List<StudentRegistrationListDto> Data, int TotalCount)> GetPagedDataAsync(string searchTerm, int page, int pageSize, List<int>? collegeIds = null, string? academicYear = null, int? facultyId = null, int? collegeId = null, int? levelId = null, int? programId = null, string? status = null)
    {
        var query = context.StudentRegistrations
            .AsNoTracking();
        query = query.ApplyScope(userContext);

        if (userContext.IsSuperAdmin && collegeIds != null && collegeIds.Count > 0)
        {
            query = query.Where(s => collegeIds.Contains(s.CollegeId));
        }

        if (!string.IsNullOrWhiteSpace(searchTerm))
        {
            var lowerSearchTerm = searchTerm.ToLower();
            query = query.Where(s =>
                (s.RegistrationNumber != null && s.RegistrationNumber.ToLower().Contains(lowerSearchTerm)) ||
                ((s.FirstName + (s.MiddleName != null ? " " + s.MiddleName : "") + (s.LastName != null ? " " + s.LastName : "")).ToLower().Contains(lowerSearchTerm)) ||
                (s.Email != null && s.Email.ToLower().Contains(lowerSearchTerm)) ||
                (s.ContactNumber != null && s.ContactNumber.ToLower().Contains(lowerSearchTerm)));
        }

        if (!string.IsNullOrWhiteSpace(academicYear))
            query = query.Where(s => s.AcademicYear != null && s.AcademicYear.AcademicYearName == academicYear);
        if (facultyId.HasValue)
            query = query.Where(s => s.FacultyId == facultyId.Value);
        if (collegeId.HasValue)
            query = query.Where(s => s.CollegeId == collegeId.Value);
        if (levelId.HasValue)
            query = query.Where(s => s.LevelId == levelId.Value);
        if (programId.HasValue)
            query = query.Where(s => s.ProgramId == programId.Value);
        if (!string.IsNullOrWhiteSpace(status))
        {
            var isActive = status.ToLower() == "active";
            query = query.Where(s => s.IsActive == isActive);
        }

        var totalCount = await query.CountAsync();
        var skip = (page - 1) * pageSize;

        var data = await query
            .OrderByDescending(s => s.Id)
            .Skip(skip)
            .Take(pageSize)
            .Select(s => new StudentRegistrationListDto
            {
                Id = s.Id,
                RegistrationNumber = s.RegistrationNumber ?? "-",
                FullName = s.FirstName + (s.MiddleName != null ? " " + s.MiddleName : "") + (s.LastName != null ? " " + s.LastName : ""),
                AcademicYear = s.AcademicYear != null ? s.AcademicYear.AcademicYearName : "-",
                Level = s.Level != null ? s.Level.LevelName : "-",
                College = s.College != null ? s.College.Name : "-",
                Faculty = s.Faculty != null ? s.Faculty.Name : "-",
                Program = s.Program != null ? s.Program.ProgramName : "-",
                Category = s.StudentCategory != null ? s.StudentCategory.StudentCategoryName : "-",
                ContactNumber = s.ContactNumber ?? "-",
                Email = s.Email ?? "-",
                Status = s.IsActive ? "Active" : "Inactive"
            })
            .ToListAsync();

        return (data, totalCount);
    }

    public async Task UpdateStatusAsync(int id, bool isActive)
    {
        var registration = await context.StudentRegistrations
            .ApplyScope(userContext)
            .FirstOrDefaultAsync(r => r.Id == id);
        if (registration != null)
        {
            registration.IsActive = isActive;
            await context.SaveChangesAsync();

            // Toggle the student's own linked account only, never whichever account
            // happens to share the registration's email.
            AppUser? user;
            try
            {
                user = await FindLinkedStudentUserAsync(registration, registration.Email);
            }
            catch (StudentAccountConflictException)
            {
                user = null;
            }

            if (user != null && user.IsActive != isActive)
            {
                user.IsActive = isActive;
                await userManager.UpdateAsync(user);
            }
        }
    }

    public async Task<StudentRegistrationSelectListsDto> GetSelectListDataAsync(StudentRegistration? studentRegistration = null)
    {
        var academicYears = await context.AcademicYears.Where(ay => ay.AcademicYearName != null).AsNoTracking().ToListAsync();
        var levels = await context.Levels.Where(l => l.LevelName != null).AsNoTracking().ToListAsync();
        var colleges = await context.Colleges.Where(c => c.Name != null).AsNoTracking().ApplyScope(userContext).ToListAsync();
        var genders = await context.Genders.Where(g => g.GenderName != null).AsNoTracking().ToListAsync();
        var studentCategories = await context.StudentCategories.Where(sc => sc.StudentCategoryName != null).AsNoTracking().ToListAsync();
        var ethnicities = await context.Ethnicities.Where(e => e.EthnicityName != null).AsNoTracking().ToListAsync();
        var localLevels = await context.LocalLevels.Where(ll => ll.LocalLevelName != null).AsNoTracking().ToListAsync();
        var faculties = await context.Faculties.Where(f => f.Name != null).AsNoTracking().ToListAsync();
        var programs = await context.Programs.Where(p => p.ProgramName != null).AsNoTracking().ToListAsync();
        var boards = await context.Boards.Where(b => b.BoardName != null).AsNoTracking().ToListAsync();
        var previousLevels = await context.PreviousLevels.Where(pl => pl.PreviousLevelName != null).AsNoTracking().ToListAsync();

        return new StudentRegistrationSelectListsDto
        {
            AcademicYears = academicYears.Select(ay => new SelectOption { Id = ay.Id, Name = ay.AcademicYearName }).ToList(),
            Levels = levels.Select(l => new SelectOption { Id = l.Id, Name = l.LevelName }).ToList(),
            Colleges = colleges.Select(c => new SelectOption { Id = c.Id, Name = c.Name }).ToList(),
            Genders = genders.Select(g => new SelectOption { Id = g.Id, Name = g.GenderName }).ToList(),
            StudentCategories = studentCategories.Select(sc => new SelectOption { Id = sc.Id, Name = sc.StudentCategoryName }).ToList(),
            Ethnicities = ethnicities.Select(e => new SelectOption { Id = e.Id, Name = e.EthnicityName }).ToList(),
            LocalLevels = localLevels.Select(ll => new SelectOption { Id = ll.Id, Name = ll.LocalLevelName }).ToList(),
            Faculties = faculties.Select(f => new SelectOption { Id = f.Id, Name = f.Name }).ToList(),
            Programs = programs.Select(p => new SelectOption { Id = p.Id, Name = p.ProgramName }).ToList(),
            Boards = boards.Select(b => new SelectOption { Id = b.Id, Name = b.BoardName }).ToList(),
            PreviousLevels = previousLevels.Select(pl => new SelectOption { Id = pl.Id, Name = pl.PreviousLevelName }).ToList(),
        };
    }

    public async Task<List<SelectOption>> GetDistrictsByProvinceAsync(int provinceId)
    {
        return await context.Districts
            .Where(d => d.ProvinceId == provinceId && d.IsActive)
            .Select(d => new SelectOption { Id = d.Id, Name = d.DistrictName })
            .ToListAsync();
    }

    public async Task<List<SelectOption>> GetLocalLevelsByDistrictAsync(int districtId)
    {
        return await context.LocalLevels
            .Where(l => l.DistrictId == districtId && l.IsActive)
            .Select(l => new SelectOption { Id = l.Id, Name = l.LocalLevelName })
            .ToListAsync();
    }

    public async Task<List<SelectOption>> GetFacultiesByLevelAsync(int levelId)
    {
        return await context.Programs
            .Where(p => p.LevelId == levelId && p.FacultyId != null)
            .Include(p => p.Faculty)
            .Select(p => new SelectOption { Id = p.Faculty!.Id, Name = p.Faculty.Name! })
            .Distinct()
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<List<SelectOption>> GetCollegesByLevelAsync(int levelId)
    {
        return await context.CollegePrograms
            .Where(cp => cp.Program != null && cp.Program.LevelId == levelId && cp.College != null && cp.College.Name != null)
            .Select(cp => new SelectOption { Id = cp.College!.Id, Name = cp.College.Name! })
            .Distinct()
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<List<SelectOption>> GetProgramsByCollegeAsync(int collegeId, int? levelId = null)
    {
        var query = context.CollegePrograms
            .Where(cp => cp.CollegeId == collegeId && cp.Program != null && cp.Program.ProgramName != null)
            .Include(cp => cp.Program)
            .AsQueryable();

        if (levelId.HasValue)
            query = query.Where(cp => cp.Program!.LevelId == levelId.Value);

        return await query
            .Select(cp => new SelectOption { Id = cp.Program!.Id, Name = cp.Program.ProgramName })
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<List<Province>> GetProvincesAsync()
    {
        return await context.Provinces.AsNoTracking().ToListAsync();
    }

    public async Task SaveQualificationsAsync(int studentRegistrationId, List<StudentQualification> qualifications)
    {
        var existing = await context.StudentQualifications
            .Where(q => q.StudentRegistrationId == studentRegistrationId)
            .ToListAsync();

        context.StudentQualifications.RemoveRange(existing);

        foreach (var q in qualifications)
        {
            q.Id = 0;
            q.StudentRegistrationId = studentRegistrationId;
            context.StudentQualifications.Add(q);
        }

        await context.SaveChangesAsync();
    }

    public async Task<List<StudentQualification>> GetQualificationsByRegistrationAsync(int studentRegistrationId)
    {
        return await context.StudentQualifications
            .Include(q => q.Board)
            .Include(q => q.PreviousLevel)
            .Where(q => q.StudentRegistrationId == studentRegistrationId)
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task SaveGuardiansAsync(int studentRegistrationId, StudentGuardian? guardian)
    {
        var existing = await context.StudentGuardians
            .Where(g => g.StudentRegistrationId == studentRegistrationId)
            .ToListAsync();

        context.StudentGuardians.RemoveRange(existing);

        if (guardian != null)
        {
            guardian.Id = 0;
            guardian.StudentRegistrationId = studentRegistrationId;
            context.StudentGuardians.Add(guardian);
        }

        await context.SaveChangesAsync();
    }

    public async Task<StudentGuardian?> GetGuardianByRegistrationAsync(int studentRegistrationId)
    {
        return await context.StudentGuardians
            .Where(g => g.StudentRegistrationId == studentRegistrationId)
            .AsNoTracking()
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Creates the student's login account, or syncs the one already linked to this
    /// registration. <paramref name="previousEmail"/> is the email the registration had
    /// on file before this save. For a registration that has just been created
    /// (<paramref name="isNewRegistration"/>) no account is ever adopted: whatever account
    /// already carries its login name belongs to someone else.
    /// </summary>
    private async Task<bool> EnsureStudentAppUserAsync(StudentRegistration studentRegistration, string? previousEmail, bool isNewRegistration)
    {
        // The registration number is the primary login identifier for students.
        var loginId = studentRegistration.RegistrationNumber;
        if (string.IsNullOrWhiteSpace(loginId))
            loginId = studentRegistration.Email;

        if (string.IsNullOrWhiteSpace(loginId))
            return false;

        AppUser? user = null;
        if (isNewRegistration)
        {
            // A posted or imported registration number, or an email used as a login name,
            // must not reach an existing account: that is how another student's account
            // could be taken over. The number must also be this registration's alone, or
            // the new account would take the login name of the other student.
            if (await NumberIsHeldByAnotherRegistrationAsync(studentRegistration))
                throw SharedNumberConflict(studentRegistration);

            if (await userManager.FindByNameAsync(loginId) != null)
            {
                logger.LogWarning(
                    "New student registration {RegistrationId} has login name {LoginId}, which an existing account already uses; refusing to adopt it.",
                    studentRegistration.Id, loginId);
                throw new StudentAccountConflictException(
                    $"A login account named {loginId} already exists and is not linked to this registration. Check the registration number; in an import, leave it blank so one is generated.");
            }
        }
        else
        {
            user = await FindLinkedStudentUserAsync(studentRegistration, previousEmail);
        }

        // A new account must not be created with, and an existing one must not be
        // switched to, an email another account already owns. An unchanged email is
        // left alone so registrations with historical duplicates stay editable.
        var emailIsChanging = user == null
            || !string.Equals(user.Email, studentRegistration.Email, StringComparison.OrdinalIgnoreCase);
        if (emailIsChanging)
            await EnsureEmailNotUsedByAnotherAccountAsync(studentRegistration.Email, user?.Id);

        // No registration number yet, so the new account would be named after the
        // email. Nothing is linked to this registration, so an account already using
        // that name belongs to someone else.
        if (user == null
            && string.IsNullOrWhiteSpace(studentRegistration.RegistrationNumber)
            && await userManager.FindByNameAsync(loginId) != null)
        {
            throw new StudentAccountConflictException(
                "A login account with this identifier already exists and is not linked to this registration.");
        }

        if (user == null)
        {
            user = new AppUser
            {
                UserName = loginId,
                Email = studentRegistration.Email,
                FullName = studentRegistration.FirstName.GetFullName(studentRegistration.MiddleName, studentRegistration.LastName),
                IsActive = true,
                FacultyId = studentRegistration.FacultyId,
                CollegeId = studentRegistration.CollegeId
            };

            var password = studentRegistration.DateOfBirthBS;
            if (string.IsNullOrWhiteSpace(password))
                throw new InvalidOperationException($"DateOfBirthBS is required to create login for student {loginId}");

            var createResult = await userManager.CreateAsync(user);
            if (!createResult.Succeeded)
            {
                var errors = string.Join("; ", createResult.Errors.Select(e => e.Description));
                logger.LogError("Failed to create AppUser for student {LoginId}: {Errors}", loginId, errors);
                throw new InvalidOperationException($"Failed to create user account for {loginId}: {errors}");
            }

            SetPasswordHashDirectly(user, password);
            await userManager.UpdateAsync(user);

            if (!await userManager.IsInRoleAsync(user, Role.Student))
                await userManager.AddToRoleAsync(user, Role.Student);

            await userManager.AddClaimAsync(user, new Claim(MustChangePasswordClaimType, "true"));

            // Student emails are NOT auto-confirmed; the student verifies them from their profile.
            return true;
        }
        else
        {
            var needsUpdate = false;

            // Sync email only when the registration has one; a student-managed email (added or
            // changed in the profile) must never be overwritten with a null registration email.
            if (!string.IsNullOrWhiteSpace(studentRegistration.Email) &&
                !string.Equals(user.Email, studentRegistration.Email, StringComparison.OrdinalIgnoreCase))
            {
                user.Email = studentRegistration.Email;
                user.EmailConfirmed = false;
                needsUpdate = true;
            }

            // Username is the registration number for students, unless another registration
            // also carries that number: then the name may be the other student's.
            if (!string.IsNullOrWhiteSpace(studentRegistration.RegistrationNumber) &&
                !string.Equals(user.UserName, studentRegistration.RegistrationNumber, StringComparison.OrdinalIgnoreCase))
            {
                if (await NumberIsHeldByAnotherRegistrationAsync(studentRegistration))
                {
                    logger.LogWarning(
                        "Kept login name {UserName} for student registration {RegistrationId}: registration number {RegistrationNumber} is also carried by another registration.",
                        user.UserName, studentRegistration.Id, studentRegistration.RegistrationNumber);
                }
                else
                {
                    user.UserName = studentRegistration.RegistrationNumber;
                    needsUpdate = true;
                }
            }

            if (user.FullName != studentRegistration.FirstName.GetFullName(studentRegistration.MiddleName, studentRegistration.LastName))
            {
                user.FullName = studentRegistration.FirstName.GetFullName(studentRegistration.MiddleName, studentRegistration.LastName);
                needsUpdate = true;
            }

            if (user.IsActive != studentRegistration.IsActive)
            {
                user.IsActive = studentRegistration.IsActive;
                needsUpdate = true;
            }

            if (user.FacultyId != studentRegistration.FacultyId)
            {
                user.FacultyId = studentRegistration.FacultyId;
                needsUpdate = true;
            }

            if (user.CollegeId != studentRegistration.CollegeId)
            {
                user.CollegeId = studentRegistration.CollegeId;
                needsUpdate = true;
            }

            if (needsUpdate)
            {
                var updateResult = await userManager.UpdateAsync(user);
                if (!updateResult.Succeeded)
                {
                    var errors = string.Join("; ", updateResult.Errors.Select(e => e.Description));
                    logger.LogError("Failed to update existing student user {LoginId}: {Errors}", loginId, errors);
                    return false;
                }
            }

            var isStudent = await userManager.IsInRoleAsync(user, Role.Student);
            if (!isStudent)
            {
                var addToRoleResult = await userManager.AddToRoleAsync(user, Role.Student);
                if (!addToRoleResult.Succeeded)
                {
                    var errors = string.Join("; ", addToRoleResult.Errors.Select(e => e.Description));
                    logger.LogError("Failed to add existing user {LoginId} to Student role: {Errors}", loginId, errors);
                    return false;
                }
            }

            // The password of an existing account is never touched here. Saving a
            // registration used to reset it to the date of birth on the form, which let
            // anyone who could edit a registration take over the bound account.
            return false;
        }
    }

    private static void SetPasswordHashDirectly(AppUser user, string password)
    {
        var hasher = new PasswordHasher<AppUser>();
        user.PasswordHash = hasher.HashPassword(user, password);
    }

    public async Task<string?> SendRegistrationNotificationsAsync(int studentRegistrationId)
    {
        var studentRegistration = await context.StudentRegistrations.FirstOrDefaultAsync(s => s.Id == studentRegistrationId);
        if (studentRegistration == null)
            return null;

        var registrationNumber = await GenerateRegistrationNumberAsync(studentRegistrationId);
        var results = await SendStudentRegistrationNotificationsAsync(studentRegistration, registrationNumber);

        return results.Count > 0 ? string.Join(" ", results) : "Student has no email or phone number on file; nothing sent.";
    }

    private async Task<List<string>> SendStudentRegistrationNotificationsAsync(StudentRegistration studentRegistration, string? registrationNumber)
    {
        var results = new List<string>();
        var fullName = studentRegistration.FirstName.GetFullName(studentRegistration.MiddleName, studentRegistration.LastName);
        var program = await context.Programs.Where(p => p.Id == studentRegistration.ProgramId).Select(p => p.ProgramName).FirstOrDefaultAsync();
        var college = await context.Colleges.Where(c => c.Id == studentRegistration.CollegeId).Select(c => c.Name).FirstOrDefaultAsync();
        var password = studentRegistration.DateOfBirthBS;

        if (!string.IsNullOrWhiteSpace(studentRegistration.Email))
        {
            try
            {
                var loginUrl = EmailTemplateHelper.SiteUrl;
                if (string.IsNullOrWhiteSpace(loginUrl))
                {
                    loginUrl = "/Identity/Account/Login";
                }
                else if (!loginUrl.Contains("/Identity/Account/Login", StringComparison.OrdinalIgnoreCase))
                {
                    loginUrl = loginUrl.Trim().TrimEnd('/') + "/Identity/Account/Login";
                }

                var emailBody = EmailTemplateHelper.StudentRegistrationCredentials(fullName, registrationNumber ?? "", college ?? "", program ?? "", studentRegistration.Email, password, loginUrl);
                await gumpEmailService.SendHtmlEmailAsync(studentRegistration.Email, "Student Registration - Login Credentials", emailBody);
                results.Add($"Email sent to {studentRegistration.Email}.");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to send registration email to {Email}", studentRegistration.Email);
                results.Add($"Email to {studentRegistration.Email} failed.");
            }
        }

        var phone = studentRegistration.ContactNumber ?? studentRegistration.Phone;
        if (!string.IsNullOrWhiteSpace(phone))
        {
            try
            {
                var smsLoginHint = !string.IsNullOrWhiteSpace(studentRegistration.Email)
                    ? $" or email {studentRegistration.Email}"
                    : "";
                var smsMessage = $"Dear {fullName}, your registration is complete. Reg No: {registrationNumber}, Password: {password}. Login with your registration number{smsLoginHint}. Please change password on first login. - FWU";
                await smsService.SendSmsAsync(phone, smsMessage);
                results.Add($"SMS sent to {phone}.");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to send registration SMS to {Phone}", phone);
                results.Add($"SMS to {phone} failed.");
            }
        }

        return results;
    }

    public async Task<StudentRegistration?> SearchStudentsForTransferAsync(string searchTerm)
    {
        if (string.IsNullOrWhiteSpace(searchTerm))
            return null;

        var term = searchTerm.Trim().ToLower();
        return await context.StudentRegistrations
            .Include(s => s.AcademicYear)
            .Include(s => s.Level)
            .Include(s => s.Faculty)
            .Include(s => s.Program)
            .Include(s => s.College)
            .Include(s => s.StudentAdmission)
                .ThenInclude(sa => sa!.College)
            .Include(s => s.StudentAdmission)
                .ThenInclude(sa => sa!.Program)
            .AsNoTracking()
            .FirstOrDefaultAsync(s =>
                (s.RegistrationNumber != null && s.RegistrationNumber.ToLower().Contains(term)) ||
                (s.FirstName != null && s.FirstName.ToLower().Contains(term)) ||
                (s.LastName != null && s.LastName.ToLower().Contains(term)) ||
                ((s.FirstName + " " + s.LastName).ToLower().Contains(term)));
    }
}
