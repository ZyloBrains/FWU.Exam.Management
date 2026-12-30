using System.Globalization;
using ClosedXML.Excel;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Extensions;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// Exam marks export: every student's marks for one exam at one college, as an
/// Excel file in the result import layout (so it can be filled in and imported
/// again), as the data for a PDF ledger, or as the data for the core system file
/// (the EMIS table layout, written by CoreSystemMarksExporter). A mark that has
/// not been entered is left blank. Exam offices only, like the import.
/// </summary>
public partial class ExamResultImportService
{
    public async Task<ExamMarksExportFile> ExportExamMarksExcelAsync(
        int examScheduleId,
        int collegeId,
        CancellationToken cancellationToken = default)
    {
        var ledger = await LoadExamMarksLedgerAsync(examScheduleId, collegeId, cancellationToken);
        var bytes = BuildExamMarksWorkbook(ledger);
        await LogExamMarksExportAsync(ledger, "Excel");
        return new ExamMarksExportFile(bytes, ledger.FileBaseName);
    }

    public async Task<ExamMarksLedgerDto> GetExamMarksLedgerForPdfAsync(
        int examScheduleId,
        int collegeId,
        CancellationToken cancellationToken = default)
    {
        var ledger = await LoadExamMarksLedgerAsync(examScheduleId, collegeId, cancellationToken);
        await LogExamMarksExportAsync(ledger, "PDF");
        return ledger;
    }

    public async Task<ExamMarksLedgerDto> GetExamMarksLedgerForCoreSystemAsync(
        int examScheduleId,
        int collegeId,
        CancellationToken cancellationToken = default)
    {
        var ledger = await LoadExamMarksLedgerAsync(examScheduleId, collegeId, cancellationToken);
        await LogExamMarksExportAsync(ledger, "Core system");
        return ledger;
    }

    public async Task<List<SelectOption>> GetCollegesForMarksExportAsync(
        int? facultyId,
        CancellationToken cancellationToken = default)
    {
        EnsureCanImportResults();

        // A faculty admin keeps the faculty's own colleges, as on the rest of the page.
        if (!userContext.IsSuperAdmin)
            return await GetCollegesAsync(null);

        if (facultyId is not > 0)
            return [];

        // The colleges that have students in the faculty's exams. The faculty's
        // college links are not used: they can be missing while the forms exist.
        var collegeIds = context.ExamRegistrations
            .Where(er => er.IsActive
                      && er.ExamSchedule != null
                      && er.ExamSchedule.Program != null
                      && er.ExamSchedule.Program.FacultyId == facultyId.Value)
            .Select(er => er.CollegeId);

        return await context.Colleges
            .AsNoTracking()
            .Where(c => collegeIds.Contains(c.Id))
            .OrderBy(c => c.Name)
            .Select(c => new SelectOption { Id = c.Id, Name = c.Name })
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ExamMarksExportExamOptionDto>> GetExamsForMarksExportAsync(
        int collegeId,
        CancellationToken cancellationToken = default)
    {
        var effectiveCollege = GetEffectiveCollegeId(collegeId);

        var exams = await MarksExportScheduleQuery(effectiveCollege)
            .Select(es => new
            {
                es.Id,
                es.ExamScheduleName,
                AcademicYearId = es.SemesterInstance != null ? es.SemesterInstance.AcademicYearId : 0,
                AcademicYearName = es.SemesterInstance != null && es.SemesterInstance.AcademicYear != null
                    ? es.SemesterInstance.AcademicYear.AcademicYearName
                    : null,
                LevelId = es.Program != null ? es.Program.LevelId : 0,
                LevelName = es.Program != null && es.Program.Level != null ? es.Program.Level.LevelName : null,
                LevelOrder = es.Program != null && es.Program.Level != null ? es.Program.Level.LevelDisplayOrder : null
            })
            .ToListAsync(cancellationToken);

        return exams
            .OrderByDescending(e => e.AcademicYearId)
            .ThenBy(e => e.LevelOrder ?? int.MaxValue)
            .ThenBy(e => e.LevelName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.ExamScheduleName, StringComparer.OrdinalIgnoreCase)
            .Select(e => new ExamMarksExportExamOptionDto
            {
                Id = e.Id,
                Name = e.ExamScheduleName,
                AcademicYearId = e.AcademicYearId,
                AcademicYearName = e.AcademicYearName ?? "(no academic year)",
                LevelId = e.LevelId,
                LevelName = e.LevelName ?? "(no level)"
            })
            .ToList();
    }

    /// <summary>
    /// Exams the export may read for a college: those the college has active forms
    /// for, within the caller's scope, whether or not the exam is still active. An
    /// exam stops being active when its application window closes, before marks
    /// are entered, so the import's active-only exam lists would hide nearly all.
    /// </summary>
    private IQueryable<ExamSchedule> MarksExportScheduleQuery(int collegeId)
    {
        var scheduleIds = ApplyFacultyScope(context.ExamRegistrations
                .Where(er => er.CollegeId == collegeId && er.IsActive))
            .Select(er => er.ExamScheduleId);

        return ApplyFacultyScope(context.ExamSchedules
            .AsNoTracking()
            .Where(es => scheduleIds.Contains(es.Id)));
    }

    private async Task<ExamMarksLedgerDto> LoadExamMarksLedgerAsync(
        int examScheduleId,
        int collegeId,
        CancellationToken cancellationToken)
    {
        // Exam offices only; a faculty admin only for the faculty's colleges and programs.
        var effectiveCollege = GetEffectiveCollegeId(collegeId);

        var schedule = await MarksExportScheduleQuery(effectiveCollege)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(es => es.Program).ThenInclude(p => p!.Level)
            .Include(es => es.ExamType)
            .FirstOrDefaultAsync(es => es.Id == examScheduleId, cancellationToken)
            ?? throw new KeyNotFoundException("Exam schedule not found.");

        // The same forms the import and its export use: active, not withheld or rejected.
        var registrationQuery = ApplyFacultyScope(context.ExamRegistrations
            .Where(er => er.ExamScheduleId == schedule.Id
                      && er.CollegeId == effectiveCollege
                      && er.IsActive
                      && er.Status != RegistrationStatus.Withheld
                      && er.Status != RegistrationStatus.Rejected));

        // The exam's grading scheme gives each grade its grade point and grade value
        // for the ledger columns (P6); the import layout export does not use them.
        var scheme = gradeCalculationService.ResolveSchemeForProgram(
            schedule.ProgramId, schedule.SemesterInstance?.AcademicYearId);

        return await ExamMarksLedgerBuilder.LoadAsync(
            context, schedule, effectiveCollege, registrationQuery, scheme,
            gradeCalculationService.GetGradePointValue, cancellationToken);
    }

    private static byte[] BuildExamMarksWorkbook(ExamMarksLedgerDto ledger)
    {
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add(TemplateSheetName);

        WriteWideHeaderRow(ws);
        var lastRow = WriteWideStudents(ws, ledger.Students.Select(student => new WideStudent(
            ledger.CollegeCode,
            student.RegistrationNo,
            student.FullName,
            ledger.ExamTypeId,
            student.ExamRollNo,
            student.Sgpa,
            student.Remark,
            student.Gender,
            student.Subjects
                .Select(marks => new WideSubject(
                    marks.SubjectCode, marks.Practical, marks.Internal, marks.Theory, marks.Grade,
                    marks.PracticalStatus, marks.InternalStatus, marks.TheoryStatus))
                .ToList())));
        StyleWideDataRange(ws, lastRow);

        return SaveWorkbook(workbook);
    }

    private Task LogExamMarksExportAsync(ExamMarksLedgerDto ledger, string format) =>
        auditLogWriter.LogAsync(
            ActivityTypes.ResultExported,
            $"Exported the marks of exam {ledger.ExamScheduleName} for {ledger.CollegeName} ({format}).",
            new
            {
                examScheduleId = ledger.ExamScheduleId,
                collegeId = ledger.CollegeId,
                format,
                students = ledger.Students.Count,
                subjectEntries = ledger.SubjectEntries,
                subjectsWithoutMarks = ledger.SubjectsWithoutMarks
            },
            entityName: nameof(ExamSchedule),
            entityId: ledger.ExamScheduleId.ToString(CultureInfo.InvariantCulture),
            actorUserId: userContext.UserId);
}
