using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Students;

namespace FWU.Exam.Management.Application.Interfaces;

public interface IStudentAdmissionService
{
    Task<(List<StudentAdmission> Items, int TotalCount)> GetAdmissionsAsync(int page, int pageSize, string? search, string sort, string sortDir, int? collegeId = null, int? programId = null, DateTime? fromDate = null, DateTime? toDate = null, string? status = null);
    Task<List<StudentAdmission>> GetFilteredItemsAsync(int page, int pageSize, string? search, string sort, string sortDir, int? collegeId = null, int? programId = null, DateTime? fromDate = null, DateTime? toDate = null, string? status = null);
    Task<StudentAdmission?> GetAdmissionByIdAsync(int id);
    /// <summary>Null when the college is outside the caller's scope.</summary>
    Task<int?> CreateAdmissionAsync(StudentAdmission admission);
    /// <summary>False when the admission (or its new college) is outside the caller's scope.</summary>
    Task<bool> UpdateAdmissionAsync(StudentAdmission admission);
    Task DeleteAdmissionAsync(int id);
    Task<bool> AdmissionExistsAsync(int id);
    Task<bool> CompleteAdmissionAsync(int id, string userId);
    Task<List<Program>> GetCollegeProgramsAsync(int collegeId);
    Task<List<SelectOption>> GetCollegeSelectListAsync();
    Task<StudentAdmission?> GetAdmissionByUserIdAsync(string userId);
    Task<List<StudentRegistration>> GetAvailableStudentRegistrationsAsync(int collegeId);
    /// <summary>The student login that belongs to this registration, or null. Never an admin account.</summary>
    Task<string?> ResolveStudentUserIdAsync(StudentRegistration registration);
}
