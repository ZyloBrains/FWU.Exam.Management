using System.Collections.Generic;
using System.Threading.Tasks;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Entities.Exams;

namespace FWU.Exam.Management.Application.Interfaces;

public interface IExamRegistrationService
{
    Task<(List<ExamRegistration> Items, int TotalCount)> GetExamRegistrationsAsync(int page, int pageSize, string? search, string sort, string sortDir, int? examScheduleId = null, int? collegeId = null);
    Task<List<ExamRegistration>> GetFilteredItemsAsync(string? search, int? collegeId = null, int? examScheduleId = null);
    Task<ExamRegistration?> GetExamRegistrationByIdAsync(int id);
    /// <summary>False when the college is outside the caller's scope. <paramref name="canSetStatus"/> is true only for the exam office.</summary>
    /// <summary>Creates the form, or says why not: the college is out of scope, or the student already has an active form for that exam.</summary>
    Task<(bool Success, string? Error)> CreateExamRegistrationAsync(ExamRegistration examRegistration, bool canSetStatus);
    /// <summary>False when the registration (or its new college) is outside the caller's scope.</summary>
    Task<bool> UpdateExamRegistrationAsync(ExamRegistration examRegistration, bool canSetStatus);
    Task DeleteExamRegistrationAsync(int id);
    Task<bool> ExamRegistrationExistsAsync(int id);
    Task<bool> VerifyExamRegistrationAsync(int id);
    Task<(bool Success, string Message)> RejectExamRegistrationAsync(int id, string? reason);
    Task<ExamRegistrationSelectListsDto> GetSelectListDataAsync(ExamRegistration? examRegistration = null);
    Task<ExamFormsAdminResult> GetStudentExamFormsAsync(int? academicYearId, int? levelId, int? examScheduleId, string? search, int page, int pageSize);
    Task<ExamFormAdminDto?> GetStudentExamFormDetailAsync(int id);
    Task<ExamFormEditableSubjectsDto?> GetEditableSubjectsAsync(int examRegistrationId);
    Task<(bool Success, string Message)> UpdateRegistrationSubjectsAsync(int examRegistrationId, List<int> subjectOfferingIds, Dictionary<int, FWU.Exam.Management.Application.Helpers.ReExamLegs>? subjectLegs = null);
    Task<List<SelectOption>> GetFilterCollegesAsync();
    Task<List<SelectOption>> GetFilterAcademicYearsAsync();
    Task<List<SelectOption>> GetFilterLevelsAsync(int academicYearId);
    Task<List<SelectOption>> GetFilterExamSchedulesAsync(int academicYearId, int levelId);
}
