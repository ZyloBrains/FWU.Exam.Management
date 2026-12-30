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

    /// <summary>
    /// Colleges for the exam marks export: for a super admin, those with students
    /// in the chosen faculty's exams; for a faculty admin, the faculty's colleges.
    /// </summary>
    Task<List<SelectOption>> GetCollegesForMarksExportAsync(
        int? facultyId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The exams a college has students in, active or finished, for the exam
    /// marks export (exam offices only; a faculty admin only the faculty's own).
    /// </summary>
    Task<List<ExamMarksExportExamOptionDto>> GetExamsForMarksExportAsync(
        int collegeId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Every student's marks for one exam at one college, in the result import
    /// layout (one row per student, SUB1..SUB12 blocks). A mark that has not been
    /// entered is a blank cell.
    /// </summary>
    Task<ExamMarksExportFile> ExportExamMarksExcelAsync(
        int examScheduleId,
        int collegeId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The same marks as <see cref="ExportExamMarksExcelAsync"/>, as data for the
    /// PDF ledger. Recorded in the audit log as a PDF export.
    /// </summary>
    Task<ExamMarksLedgerDto> GetExamMarksLedgerForPdfAsync(
        int examScheduleId,
        int collegeId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The same marks as <see cref="ExportExamMarksExcelAsync"/>, as data for the
    /// core system file (the EMIS table layout). Recorded in the audit log as a
    /// core system export.
    /// </summary>
    Task<ExamMarksLedgerDto> GetExamMarksLedgerForCoreSystemAsync(
        int examScheduleId,
        int collegeId,
        CancellationToken cancellationToken = default);
}
