using FWU.Exam.Management.Application.DTOs;

namespace FWU.Exam.Management.Application.Interfaces;

public interface IExamResultImportService
{
    Task<ResultImportPageViewModel> GetPageAsync();
    Task<List<SelectOption>> GetFacultiesAsync();
    Task<List<SelectOption>> GetCollegesAsync(int? facultyId);
    Task<List<SelectOption>> GetAcademicYearsAsync(int collegeId);
    Task<List<SelectOption>> GetLevelsAsync(int collegeId, int academicYearId);
    Task<List<SelectOption>> GetExamSchedulesAsync(int collegeId, int academicYearId, int levelId);
    Task<ScheduleDetailDto> GetScheduleDetailAsync(int examScheduleId, int collegeId);
    Task<List<SubjectOptionDto>> GetSubjectsByScheduleAsync(int examScheduleId, int collegeId);

    Task<ResultImportValidationResultDto> ValidateAsync(
        Stream excelStream,
        string fileName,
        long fileLength,
        int? examScheduleId,
        int? subjectOfferingId,
        int? collegeId,
        bool allowUpdate,
        CancellationToken cancellationToken = default,
        Func<ResultImportProgressDto, Task>? onProgress = null,
        bool createMissingForms = false);

    Task<ResultImportCommitResultDto> CommitAsync(
        string token,
        bool allowUpdate,
        CancellationToken cancellationToken = default);

    Task<byte[]> DownloadTemplateAsync(
        int? examScheduleId,
        int? subjectOfferingId,
        int? collegeId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Exports results for a selected schedule/subject, or — when a validation
    /// token is supplied — exactly the students/subjects from that uploaded
    /// workbook.
    /// </summary>
    Task<byte[]> ExportResultsAsync(
        int? examScheduleId,
        int? subjectOfferingId,
        int? collegeId,
        string? token,
        CancellationToken cancellationToken = default);

    Task<byte[]> DownloadErrorReportAsync(
        string token,
        CancellationToken cancellationToken = default);

}
