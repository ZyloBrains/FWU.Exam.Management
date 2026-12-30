using FWU.Exam.Management.Application.DTOs;

namespace FWU.Exam.Management.Application.Interfaces;

public interface ICollegeAdminMarksService
{
    Task<InternalMarksPageViewModel> GetInternalMarksPageAsync();
    Task<List<SelectOption>> GetFacultiesAsync();
    Task<List<SelectOption>> GetCollegesAsync(int? facultyId);
    Task<List<SelectOption>> GetAcademicYearsAsync(int collegeId);
    Task<List<SelectOption>> GetLevelsAsync(int collegeId, int academicYearId);
    Task<List<SelectOption>> GetExamSchedulesAsync(int collegeId, int academicYearId, int levelId);
    Task<ScheduleDetailDto> GetScheduleDetailAsync(int examScheduleId, int collegeId);
    Task<List<SubjectOptionDto>> GetSubjectsByScheduleAsync(int examScheduleId, int collegeId);
    Task<SubjectDetailDto> GetSubjectDetailAsync(int subjectOfferingId, int collegeId);
    Task<StudentInternalMarksViewModel> GetStudentsForInternalMarksAsync(int examScheduleId, int subjectOfferingId, int collegeId);
    Task<BulkSaveResult> SaveInternalMarksAsync(InternalMarksSaveDto dto);

    /// <summary>
    /// The saved marks of every student and subject of one exam, as data for the core
    /// system's internal marks file: one ledger per college, in college code order. A null
    /// <paramref name="collegeId"/> means every college the caller may see that has forms
    /// for the exam; a college admin always gets only their own. Recorded in the audit log.
    /// </summary>
    Task<List<ExamMarksLedgerDto>> GetInternalMarksForCoreSystemAsync(int examScheduleId, int? collegeId, CancellationToken cancellationToken = default);
    Task<CollegeAdminDashboardDto> GetCollegeAdminDashboardAsync(string collegeAdminUserId);
    Task<MarksEntryViewModel> GetMarksEntryViewAsync(int subjectOfferingId, int examScheduleId, string collegeAdminUserId);
    Task<BulkSaveResult> SaveMarksBulkAsync(BulkMarksSaveDto dto, string collegeAdminUserId);
    Task<BulkSaveResult> SaveCollegeMarksBulkAsync(BulkMarksSaveDto dto, int collegeId, string collegeAdminUserId);
    Task<ExcelImportResultDto> ImportMarksFromExcelAsync(Stream excelStream, int subjectOfferingId, int examScheduleId, string collegeAdminUserId);
    Task<byte[]> ExportMarksTemplateAsync(int subjectOfferingId, int examScheduleId);
    Task<byte[]> ExportMarksAsync(int subjectOfferingId, int examScheduleId);
}

public class BulkSaveResult
{
    public bool Success { get; set; }
    public int SavedCount { get; set; }
    public List<string> Errors { get; set; } = [];
}
