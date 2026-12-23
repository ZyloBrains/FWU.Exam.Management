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
/// again) or as the data for a PDF ledger. A mark that has not been entered is
/// left blank. Exam offices only, like the import.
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

        // Read past the college filter: access to this college was checked above,
        // and its code fills the Code column even where the faculty link is missing.
        var college = await context.Colleges
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.Id == effectiveCollege)
            .Select(c => new { c.Name, c.Code })
            .FirstOrDefaultAsync(cancellationToken);

        // The same forms the import and its export use: active, not withheld or rejected.
        var registrationQuery = ApplyFacultyScope(context.ExamRegistrations
            .AsNoTracking()
            .Where(er => er.ExamScheduleId == schedule.Id
                      && er.CollegeId == effectiveCollege
                      && er.IsActive
                      && er.Status != RegistrationStatus.Withheld
                      && er.Status != RegistrationStatus.Rejected));

        var registrations = await registrationQuery
            .Include(er => er.SemesterEnrollment).ThenInclude(se => se!.StudentAdmission)
                .ThenInclude(sa => sa!.StudentRegistration)
            .Include(er => er.ApplicationVoucher).ThenInclude(av => av!.StudentRegistration)
            .Include(er => er.StudentRegistration)
            .ToListAsync(cancellationToken);

        // A form's subjects are its result rows on this exam: registering creates
        // one per subject with no marks, and marks entry fills them in.
        var registrationIds = registrationQuery.Select(er => er.Id);
        var results = await context.ExamSubjectResults
            .AsNoTracking()
            .Include(esr => esr.SubjectOffering).ThenInclude(so => so!.SubjectCatalog)
            .Where(esr => esr.ExamScheduleId == schedule.Id
                       && esr.IsActive
                       && registrationIds.Contains(esr.ExamRegistrationId))
            .ToListAsync(cancellationToken);

        var subjects = BuildLedgerSubjects(results);
        var subjectOrder = subjects
            .Select((subject, index) => (subject.SubjectCode, index))
            .ToDictionary(entry => entry.SubjectCode, entry => entry.index, StringComparer.OrdinalIgnoreCase);

        var resultsByRegistration = results
            .GroupBy(esr => esr.ExamRegistrationId)
            .ToDictionary(group => group.Key, group => group.ToList());

        var genderNames = await LoadGenderNamesAsync(cancellationToken);

        var students = registrations
            .Select(registration => BuildLedgerStudent(
                registration,
                resultsByRegistration.GetValueOrDefault(registration.Id) ?? [],
                subjectOrder,
                genderNames))
            .OrderBy(student => string.IsNullOrEmpty(student.ExamRollNo))
            .ThenBy(student => student.ExamRollNo?.Length ?? 0)
            .ThenBy(student => student.ExamRollNo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(student => student.FullName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(student => student.ExamRegistrationId)
            .ToList();

        return new ExamMarksLedgerDto
        {
            ExamScheduleId = schedule.Id,
            ExamScheduleName = schedule.ExamScheduleName,
            ExamTypeId = schedule.ExamTypeId,
            ExamTypeName = schedule.ExamType?.Name ?? ExamTypeName(schedule.ExamTypeId),
            AcademicYearName = schedule.SemesterInstance?.AcademicYear?.AcademicYearName ?? "",
            LevelName = schedule.Program?.Level?.LevelName ?? "",
            ProgramName = schedule.Program?.ProgramName ?? "",
            SemesterName = schedule.SemesterInstance?.Semester?.Name ?? "",
            CollegeId = effectiveCollege,
            CollegeName = college?.Name ?? $"College {effectiveCollege.ToString(CultureInfo.InvariantCulture)}",
            CollegeCode = college?.Code,
            GeneratedAtUtc = DateTime.UtcNow,
            Subjects = subjects,
            Students = students
        };
    }

    /// <summary>
    /// The exam's subject columns, one per subject code, in the subjects' display
    /// order. A component shows when the subject has it or a mark is stored for it,
    /// so no stored mark is left without a column.
    /// </summary>
    private static List<ExamMarksLedgerSubjectDto> BuildLedgerSubjects(List<ExamSubjectResult> results) =>
        results
            .GroupBy(LedgerSubjectCode, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var offering = group
                    .Select(esr => esr.SubjectOffering)
                    .OfType<Domain.Entities.Subjects.SubjectOffering>()
                    .OrderBy(so => so.DisplayOrder)
                    .ThenBy(so => so.Id)
                    .FirstOrDefault();

                return new
                {
                    DisplayOrder = offering?.DisplayOrder ?? int.MaxValue,
                    Subject = new ExamMarksLedgerSubjectDto
                    {
                        SubjectCode = group.Key,
                        SubjectName = offering?.SubjectCatalog?.SubjectName ?? "",
                        HasTheory = group.Any(esr => esr.SubjectOffering?.HasTheory == true || esr.ObtainedMarksTheory.HasValue || esr.TheoryMarkStatus != MarkStatus.Normal),
                        HasInternal = group.Any(esr => esr.SubjectOffering?.HasInternal == true || esr.ObtainedMarksTheoryInternal.HasValue || esr.InternalMarkStatus != MarkStatus.Normal),
                        HasPractical = group.Any(esr => esr.SubjectOffering?.HasPractical == true || esr.ObtainedMarksPractical.HasValue || esr.PracticalMarkStatus != MarkStatus.Normal),
                        TheoryFullMark = offering?.TheoryFullMarks,
                        InternalFullMark = offering?.InternalTheoryFullMarks,
                        PracticalFullMark = offering?.PracticalFullMarks
                    }
                };
            })
            .OrderBy(entry => entry.DisplayOrder)
            .ThenBy(entry => entry.Subject.SubjectCode, StringComparer.OrdinalIgnoreCase)
            .Select(entry => entry.Subject)
            .ToList();

    private static ExamMarksLedgerStudentDto BuildLedgerStudent(
        ExamRegistration registration,
        List<ExamSubjectResult> results,
        IReadOnlyDictionary<string, int> subjectOrder,
        IReadOnlyDictionary<int, string> genderNames)
    {
        var admission = registration.SemesterEnrollment?.StudentAdmission;
        var ownStudent = registration.StudentRegistration ?? registration.ApplicationVoucher?.StudentRegistration;

        // The registration number the results are stored under: the form's own
        // student first, as Publish Results and the marksheets take it.
        var registrationNo = NullIfBlank(registration.StudentRegistration?.RegistrationNumber)
                             ?? NullIfBlank(registration.ApplicationVoucher?.StudentRegistration?.RegistrationNumber)
                             ?? NullIfBlank(admission?.StudentRegistration?.RegistrationNumber)
                             ?? "";

        var fullName = admission != null
            ? admission.FirstName.GetFullName(admission.MiddleName, admission.LastName)
            : NullIfBlank(registration.ApplicationVoucher?.StudentName)
              ?? (ownStudent != null ? ownStudent.FirstName.GetFullName(ownStudent.MiddleName, ownStudent.LastName) : "");

        // The gender of the same student the registration number is taken from,
        // then the admission's own when the student record has none.
        var gender = GenderNameOf(registration.StudentRegistration?.GenderId, genderNames)
                     ?? GenderNameOf(registration.ApplicationVoucher?.StudentRegistration?.GenderId, genderNames)
                     ?? GenderNameOf(admission?.StudentRegistration?.GenderId, genderNames)
                     ?? GenderNameOf(admission?.GenderId, genderNames);

        // One entry per subject code: marks stored on two rows of one subject
        // (for example theory and practical apart) are put together.
        var subjects = results
            .OrderBy(esr => esr.Id)
            .GroupBy(LedgerSubjectCode, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ExamMarksLedgerMarksDto
            {
                SubjectCode = group.Key,
                Theory = group.Select(esr => esr.ObtainedMarksTheory).FirstOrDefault(m => m.HasValue),
                Internal = group.Select(esr => esr.ObtainedMarksTheoryInternal).FirstOrDefault(m => m.HasValue),
                Practical = group.Select(esr => esr.ObtainedMarksPractical).FirstOrDefault(m => m.HasValue),
                TheoryStatus = group.Select(esr => esr.TheoryMarkStatus).FirstOrDefault(s => s != MarkStatus.Normal),
                InternalStatus = group.Select(esr => esr.InternalMarkStatus).FirstOrDefault(s => s != MarkStatus.Normal),
                PracticalStatus = group.Select(esr => esr.PracticalMarkStatus).FirstOrDefault(s => s != MarkStatus.Normal),
                Grade = group.Select(esr => NullIfBlank(esr.GradeLetter)).FirstOrDefault(g => g != null),
                Remark = group.Select(esr => NullIfBlank(esr.Remarks)).FirstOrDefault(r => r != null)
            })
            .OrderBy(marks => subjectOrder.GetValueOrDefault(marks.SubjectCode, int.MaxValue))
            .ThenBy(marks => marks.SubjectCode, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ExamMarksLedgerStudentDto
        {
            ExamRegistrationId = registration.Id,
            RegistrationNo = registrationNo,
            FullName = fullName,
            ExamRollNo = NullIfBlank(registration.ExamRollNumber) ?? NullIfBlank(registration.SymbolNumber),
            Sgpa = ParseDecimal(registration.Sgpa),
            Gender = gender,
            Remark = LedgerRemark(subjects),
            Subjects = subjects
        };
    }

    /// <summary>Fail when a subject failed, Pass when every subject passed, otherwise blank.</summary>
    private static string? LedgerRemark(List<ExamMarksLedgerMarksDto> subjects)
    {
        if (subjects.Count == 0) return null;

        if (subjects.Any(s => string.Equals(s.Remark, "Fail", StringComparison.OrdinalIgnoreCase)))
            return "Fail";

        return subjects.All(s => string.Equals(s.Remark, "Pass", StringComparison.OrdinalIgnoreCase))
            ? "Pass"
            : null;
    }

    /// <summary>
    /// The subject code a result is shown under. A result whose subject cannot be
    /// read (for example one outside the office's subject list) keeps a placeholder,
    /// so its marks are not dropped from the export.
    /// </summary>
    private static string LedgerSubjectCode(ExamSubjectResult result) =>
        NullIfBlank(result.SubjectOffering?.SubjectCatalog?.SubjectCode)
        ?? $"#{result.SubjectOfferingId.ToString(CultureInfo.InvariantCulture)}";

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
