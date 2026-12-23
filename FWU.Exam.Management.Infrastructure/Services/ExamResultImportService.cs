using System.Globalization;
using ClosedXML.Excel;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Entities.Subjects;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// Strict, all-or-nothing Excel import of subject results for a selected exam
/// schedule/subject. The workbook format is the exact
/// <see cref="ResultImportHeaders"/> contract; identity columns are validated
/// against the database but are never trusted for writes.
/// </summary>
public partial class ExamResultImportService(
    AppDbContext context,
    IUserContext userContext,
    IGradeCalculationService gradeCalculationService,
    IAuditLogWriter auditLogWriter,
    IMemoryCache cache) : IExamResultImportService
{
    private const long MaxFileSizeBytes = 20 * 1024 * 1024;
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(60);

    private const string TemplateSheetName = "Results";
    private const string ErrorReportSheetName = "Errors";

    private static readonly HashSet<string> AllowedResultStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Pass", "Fail", "Withheld", "Incomplete", "Pending", "Absent"
    };

    // ---------------------------------------------------------------------
    // Lookups / scope
    // ---------------------------------------------------------------------

    public async Task<ResultImportPageViewModel> GetPageAsync()
    {
        EnsureCanImportResults();

        var vm = new ResultImportPageViewModel
        {
            IsSuperAdmin = userContext.IsSuperAdmin,
            IsFacultyAdmin = userContext.IsFacultyAdmin,
            CanCreateExamForms = CanCreateExamForms
        };

        if (userContext.IsSuperAdmin)
            vm.Faculties = await GetFacultiesAsync();
        else
            vm.Colleges = await GetCollegesAsync(null);

        return vm;
    }

    public Task<List<SelectOption>> GetFacultiesAsync()
    {
        if (!userContext.IsSuperAdmin)
            return Task.FromResult(new List<SelectOption>());

        return context.Faculties
            .AsNoTracking()
            .OrderBy(f => f.Name)
            .Select(f => new SelectOption { Id = f.Id, Name = f.Name })
            .ToListAsync();
    }

    public async Task<List<SelectOption>> GetCollegesAsync(int? facultyId)
    {
        if (userContext.IsSuperAdmin)
        {
            if (!facultyId.HasValue) return [];
            return await context.Colleges
                .AsNoTracking()
                .Where(c => c.CollegeFaculties!.Any(cf => cf.FacultyId == facultyId.Value))
                .OrderBy(c => c.Name)
                .Select(c => new SelectOption { Id = c.Id, Name = c.Name })
                .ToListAsync();
        }

        if (IsFacultyAdminWithFaculty)
        {
            var collegeIds = userContext.FacultyCollegeIds;
            return await context.Colleges
                .AsNoTracking()
                .Where(c => collegeIds.Contains(c.Id))
                .OrderBy(c => c.Name)
                .Select(c => new SelectOption { Id = c.Id, Name = c.Name })
                .ToListAsync();
        }

        // College admins, students and everyone else: result import is not theirs.
        return [];
    }

    public async Task<List<SelectOption>> GetAcademicYearsAsync(int collegeId)
    {
        var effectiveCollege = GetEffectiveCollegeId(collegeId);

        var yearIds = await ScopedScheduleQuery(effectiveCollege)
            .Where(es => es.SemesterInstance != null)
            .Select(es => es.SemesterInstance!.AcademicYearId)
            .Distinct()
            .ToListAsync();

        return await context.AcademicYears
            .AsNoTracking()
            .Where(ay => yearIds.Contains(ay.Id))
            .OrderByDescending(ay => ay.IsRunning)
            .ThenByDescending(ay => ay.Id)
            .Select(ay => new SelectOption { Id = ay.Id, Name = ay.AcademicYearName })
            .ToListAsync();
    }

    public async Task<List<SelectOption>> GetLevelsAsync(int collegeId, int academicYearId)
    {
        var effectiveCollege = GetEffectiveCollegeId(collegeId);

        var levelIds = await ScopedScheduleQuery(effectiveCollege)
            .Where(es => es.SemesterInstance != null && es.SemesterInstance.AcademicYearId == academicYearId && es.Program != null)
            .Select(es => es.Program!.LevelId)
            .Distinct()
            .ToListAsync();

        return await context.Levels
            .AsNoTracking()
            .Where(l => levelIds.Contains(l.Id) && l.IsActive)
            .OrderBy(l => l.LevelDisplayOrder)
            .ThenBy(l => l.LevelName)
            .Select(l => new SelectOption { Id = l.Id, Name = l.LevelName })
            .ToListAsync();
    }

    public async Task<List<SelectOption>> GetExamSchedulesAsync(int collegeId, int academicYearId, int levelId)
    {
        var effectiveCollege = GetEffectiveCollegeId(collegeId);

        return await ScopedScheduleQuery(effectiveCollege)
            .Where(es => es.SemesterInstance != null && es.SemesterInstance.AcademicYearId == academicYearId
                && es.Program != null && es.Program.LevelId == levelId)
            .OrderBy(es => es.ExamScheduleName)
            .Select(es => new SelectOption { Id = es.Id, Name = es.ExamScheduleName })
            .ToListAsync();
    }

    public async Task<ScheduleDetailDto> GetScheduleDetailAsync(int examScheduleId, int collegeId)
    {
        var effectiveCollege = GetEffectiveCollegeId(collegeId);

        var schedule = await ScopedScheduleQuery(effectiveCollege)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(es => es.Program).ThenInclude(p => p!.Level)
            .Include(es => es.ExamType)
            .FirstOrDefaultAsync(es => es.Id == examScheduleId)
            ?? throw new KeyNotFoundException("Exam schedule not found.");

        return new ScheduleDetailDto
        {
            ExamScheduleId = schedule.Id,
            AcademicYearName = schedule.SemesterInstance?.AcademicYear?.AcademicYearName ?? "",
            LevelName = schedule.Program?.Level?.LevelName ?? "",
            ProgramName = schedule.Program?.ProgramName ?? "",
            SemesterName = schedule.SemesterInstance?.Semester?.Name ?? "",
            ExamTypeName = schedule.ExamType?.Name ?? ""
        };
    }

    public async Task<List<SubjectOptionDto>> GetSubjectsByScheduleAsync(int examScheduleId, int collegeId)
    {
        var effectiveCollege = GetEffectiveCollegeId(collegeId);

        var schedule = await ScopedScheduleQuery(effectiveCollege)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(es => es.ExamType)
            .FirstOrDefaultAsync(es => es.Id == examScheduleId)
            ?? throw new KeyNotFoundException("Exam schedule not found.");

        var curriculumVersionId = await CurriculumVersionResolver.ResolveAsync(
            context, schedule.ProgramId, schedule.SemesterInstance!.AcademicYearId);

        var offerings = await LoadOfferingsForScheduleAsync(schedule, CancellationToken.None);

        return offerings.Select(so => new SubjectOptionDto
        {
            Id = so.Id,
            Name = so.SubjectCatalog?.SubjectName ?? "Subject #" + so.Id,
            Code = so.SubjectCatalog?.SubjectCode ?? "",
            HasTheory = so.HasTheory,
            HasPractical = so.HasPractical,
            TheoryFullMarks = so.TheoryFullMarks ?? 0f,
            InternalTheoryFullMarks = so.InternalTheoryFullMarks,
            PracticalFullMarks = so.PracticalFullMarks,
            PracticalPassMarks = so.PracticalPassMarks,
            CurriculumVersionId = so.CurriculumVersionId,
            CurriculumVersionName = so.CurriculumVersion?.Name,
            IsStaleCohort = curriculumVersionId.HasValue
                            && so.CurriculumVersionId.HasValue
                            && so.CurriculumVersionId != curriculumVersionId.Value
        }).ToList();
    }

    // ---------------------------------------------------------------------
    // Validation
    // ---------------------------------------------------------------------

    public async Task<ResultImportValidationResultDto> ValidateAsync(
        Stream excelStream,
        string fileName,
        long fileLength,
        int? examScheduleId,
        int? subjectOfferingId,
        int? collegeId,
        bool allowUpdate,
        CancellationToken cancellationToken = default,
        Func<ResultImportProgressDto, Task>? onProgress = null,
        bool createMissingForms = false)
    {
        var hasSchedule = examScheduleId is > 0;
        var hasOffering = subjectOfferingId is > 0;
        if (hasSchedule != hasOffering)
            throw new ArgumentException("Select both an exam schedule and a subject offering, or neither.");

        EnsureCanImportResults();

        if (createMissingForms && !CanCreateExamForms)
            throw new UnauthorizedAccessException("Only a super admin or a faculty admin can create exam forms from a result import.");

        if (createMissingForms && hasSchedule)
            throw new ArgumentException("Exam forms are created only when no exam schedule is selected, so every row names its own exam.");

        await ReportProgressAsync(onProgress, ResultImportStages.Columns, 3,
            "Reading the workbook and checking the 28 columns.");

        var autoResolved = !hasSchedule;
        ExamSchedule? schedule = null;
        SubjectOffering? offering = null;
        int? effectiveCollege = null;

        if (!autoResolved)
        {
            effectiveCollege = GetEffectiveCollegeId(collegeId);
            (schedule, offering) = await LoadContextAsync(
                examScheduleId!.Value, subjectOfferingId!.Value, effectiveCollege.Value, cancellationToken);
        }

        var result = new ResultImportValidationResultDto
        {
            AutoResolved = autoResolved,
            ExamScheduleId = schedule?.Id ?? 0,
            SubjectOfferingId = offering?.Id ?? 0,
            CollegeId = effectiveCollege,
            AllowUpdate = allowUpdate,
            CreateMissingForms = createMissingForms,
            ContextSummary = autoResolved
                ? "Schedule and subject resolved from each workbook row"
                : ""
        };

        if (schedule != null && offering != null)
            FillContextSummary(result, schedule, offering);

        if (!string.Equals(Path.GetExtension(fileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
            AddError(result, null, null, "Only .xlsx workbooks are accepted.", ResultImportStages.Columns);

        if (fileLength <= 0)
            AddError(result, null, null, "The uploaded workbook is empty.", ResultImportStages.Columns);
        else if (fileLength > MaxFileSizeBytes)
            AddError(result, null, null, $"The workbook exceeds the maximum size of {MaxFileSizeBytes / (1024 * 1024)} MB.", ResultImportStages.Columns);

        if (result.Errors.Count == 0)
        {
            try
            {
                using var workbook = new XLWorkbook(excelStream);
                await ParseWorkbookAsync(workbook, result, onProgress);
            }
            catch (Exception ex) when (ex is not UnauthorizedAccessException)
            {
                AddError(result, null, null,
                    "The workbook could not be read. Make sure it is an unencrypted .xlsx file created from the template, then upload it again.",
                    ResultImportStages.Columns);
            }
        }

        if (!autoResolved && result.Rows.Any(row => row.IsWide))
            AddError(result, null, null,
                "Wide-format (per-student) workbooks cannot be validated against a single schedule/subject. Clear the schedule and subject selection to auto-resolve.",
                ResultImportStages.Columns);

        if (result.Errors.Count == 0 && result.Rows.Count > 0)
        {
            await ReportProgressAsync(onProgress, ResultImportStages.Data, 60,
                "Matching students, exam registrations, subjects and existing results.");

            if (autoResolved)
                await ValidateAutoContextAsync(result, allowUpdate, createMissingForms, cancellationToken);
            else
                await ValidateSingleContextAsync(
                    result, schedule!, offering!, effectiveCollege!.Value, allowUpdate, cancellationToken);

            if (result.Errors.Count == 0)
                await ReportProgressAsync(onProgress, ResultImportStages.Data, 95, "Preparing the validation report.");
        }

        FinalizeCounts(result);
        result.Success = result.Errors.Count == 0 && result.Rows.Count > 0;

        if (result.Errors.Count > 0)
        {
            var stoppedStage = result.Errors[0].Stage;
            await ReportProgressAsync(onProgress, stoppedStage, 100,
                "Validation stopped — fix the reported issues and upload the workbook again.");
        }
        else
        {
            await ReportProgressAsync(onProgress, ResultImportStages.Data, 100, "Validation complete.");
        }

        var payload = StoreToken(result, schedule, offering, effectiveCollege, allowUpdate, autoResolved, fileName, fileLength, createMissingForms);
        result.Token = payload.Token;
        result.ExpiresAtUtc = payload.ExpiresUtc;

        await auditLogWriter.LogAsync(
            result.Success ? ActivityTypes.ResultImportValidated : ActivityTypes.ResultImportFailed,
            result.Success
                ? $"Validated result import for {ScopeLabel(schedule, offering, autoResolved)}."
                : $"Result import validation failed for {ScopeLabel(schedule, offering, autoResolved)}.",
            new
            {
                examScheduleId = schedule?.Id,
                subjectOfferingId = offering?.Id,
                collegeId = effectiveCollege,
                autoResolved,
                totalRows = result.TotalRows,
                validRows = result.ValidRows,
                invalidRows = result.InvalidRows,
                alreadyImportedRows = result.AlreadyImportedRows,
                errorCount = result.Errors.Count,
                allowUpdate,
                createMissingForms,
                studentsMatched = result.StudentsMatched,
                formsToCreate = result.FormsToCreate,
                formsToLink = result.FormsToLink,
                formsWithoutStudent = result.FormsWithoutStudent
            },
            severity: result.Success ? AuditSeverity.Info : AuditSeverity.Warning,
            entityName: nameof(ExamSubjectResult),
            entityId: offering?.Id.ToString(CultureInfo.InvariantCulture) ?? "auto",
            actorUserId: userContext.UserId);

        return result;
    }

    private async Task ValidateSingleContextAsync(
        ResultImportValidationResultDto result,
        ExamSchedule schedule,
        SubjectOffering offering,
        int effectiveCollege,
        bool allowUpdate,
        CancellationToken cancellationToken)
    {
        var link = await LoadStudentLinkContextAsync(result.Rows, createMissingForms: false, cancellationToken);

        var registrations = await context.ExamRegistrations
            .AsNoTracking()
            .Include(er => er.SemesterEnrollment).ThenInclude(se => se!.StudentAdmission)
                .ThenInclude(sa => sa!.StudentRegistration)
            .Include(er => er.ApplicationVoucher).ThenInclude(av => av!.StudentRegistration)
            .Include(er => er.StudentRegistration)
            .Include(er => er.AcademicYear)
            .Where(er => er.ExamScheduleId == schedule.Id && er.IsActive)
            .ToListAsync(cancellationToken);

        var admissionMap = BuildAdmissionMap(registrations);
        var rollMap = BuildRollMap(registrations);
        var studentMap = BuildStudentMap(registrations);

        var existingResults = await context.ExamSubjectResults
            .AsNoTracking()
            .Where(esr => esr.ExamScheduleId == schedule.Id
                       && esr.SubjectOfferingId == offering.Id
                       && esr.IsActive)
            .ToListAsync(cancellationToken);

        var existingByRegistration = existingResults
            .GroupBy(esr => esr.ExamRegistrationId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var scheme = gradeCalculationService.ResolveSchemeForProgram(
            schedule.ProgramId, schedule.SemesterInstance?.AcademicYearId);

        var seenRegistrations = new HashSet<int>();
        var seenRegistrationNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in result.Rows)
        {
            var rowErrors = new List<ResultImportRowErrorDto>();

            var student = ResolveStudent(row, link);
            var candidates = CollectIdentityCandidates(row, admissionMap, rollMap, studentMap);
            candidates = PreferRollMatches(candidates, row.ExamRollNo);

            ExamRegistration? registration = null;
            ExamSubjectResult? storedResult = null;
            if (candidates.Count == 0)
            {
                AddRowError(rowErrors, row.ExcelRow, MissingIdentityColumn(row),
                    MissingIdentityMessage(row, "is not registered for the selected exam schedule."));
            }
            else if (candidates.Count > 1)
            {
                AddRowError(rowErrors, row.ExcelRow, AmbiguousIdentityColumn(row),
                    row.StudentAdmissionId > 0
                        ? "More than one exam registration on this schedule maps to this student admission."
                        : $"More than one exam registration on this schedule matches exam roll '{row.ExamRollNo}'.");
            }
            else
            {
                registration = candidates[0];
            }

            if (registration != null && !seenRegistrations.Add(registration.Id))
            {
                AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.StudentAdmissionID,
                    "Duplicate student row: this student already appears in the workbook.");
            }

            if (!string.IsNullOrWhiteSpace(row.RegistrationNo)
                && !seenRegistrationNumbers.Add(row.RegistrationNo))
            {
                AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.RegistrationNo,
                    "Duplicate registration number in the workbook.");
            }

            if (registration != null)
            {
                row.ExamRegistrationId = registration.Id;
                row.ExamScheduleId = schedule.Id;
                row.SubjectOfferingId = offering.Id;

                if (row.IsWide)
                    ApplyWideOfferingDefaults(row, offering, scheme);

                NoteStudentLink(row, registration, schedule, student, link, rowErrors);

                if (registration.CollegeId != effectiveCollege)
                {
                    AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.CollegeID,
                        "The student's exam registration does not belong to the selected college.");
                }

                // The schedule is authoritative for the program; legacy
                // registrations carry the program of the offering they were
                // migrated from, so registration.ProgramsId is not compared.
                var admission = registration.SemesterEnrollment?.StudentAdmission;
                var registrationNumber = admission?.StudentRegistration?.RegistrationNumber
                                         ?? registration.ApplicationVoucher?.StudentRegistration?.RegistrationNumber
                                         ?? "";

                if (!string.IsNullOrWhiteSpace(row.RegistrationNo)
                    && !string.IsNullOrWhiteSpace(registrationNumber)
                    && !string.Equals(registrationNumber, row.RegistrationNo, StringComparison.OrdinalIgnoreCase))
                {
                    AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.RegistrationNo,
                        $"Registration number does not match the database value '{registrationNumber}'.");
                }

                if (row.AcademicYearId.HasValue && row.AcademicYearId.Value != registration.AcademicYearId)
                {
                    AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.AcademicYearID,
                        "Academic year does not match the student's exam registration.");
                }

                if (row.ExamTypeId.HasValue && row.ExamTypeId.Value != schedule.ExamTypeId)
                {
                    AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.ExamTypeID,
                        "Exam type does not match the selected exam schedule.");
                }

                if (row.CollegeId.HasValue && row.CollegeId.Value != registration.CollegeId)
                {
                    AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.CollegeID,
                        "College does not match the student's exam registration.");
                }

                if (row.ProgramId.HasValue && row.ProgramId.Value != schedule.ProgramId)
                {
                    AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.ProgramID,
                        "Program does not match the selected exam schedule.");
                }

                var expectedLevelId = schedule.LevelId ?? schedule.Program?.LevelId;
                if (row.LevelId.HasValue && expectedLevelId.HasValue && row.LevelId.Value != expectedLevelId.Value)
                {
                    AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.LevelID,
                        "Level does not match the selected exam schedule.");
                }

                if (existingByRegistration.TryGetValue(registration.Id, out var existingList))
                {
                    if (existingList.Count > 1)
                    {
                        AddRowError(rowErrors, row.ExcelRow, null,
                            "More than one result row already exists for this student and subject. Resolve the duplicate data before importing.");
                    }
                    else
                    {
                        row.ExistingResult = true;
                        if (!allowUpdate)
                        {
                            // The stored result is compared with the row only for a form
                            // of the selected college, so a row cannot be used to test
                            // what another college's student scored.
                            if (registration.CollegeId == effectiveCollege)
                                storedResult = existingList[0];
                            else
                                AddRowError(rowErrors, row.ExcelRow, null, ExistingResultMessage);
                        }
                    }
                }
            }

            ValidateRowContent(rowErrors, row, schedule, offering, scheme, storedResult);
            if (registration != null)
                CheckResultLock(rowErrors, row, registration);

            foreach (var error in rowErrors)
                result.Errors.Add(error);
        }

        FillStudentLinkSummary(result, link);
    }

    /// <summary>
    /// A confirmed result (FWUEMIS IsResultConfirm) is locked: a row that would write a
    /// result for it is an error. A row that is already imported writes nothing and is
    /// let through, so a repeated workbook still links its students.
    /// </summary>
    private static void CheckResultLock(List<ResultImportRowErrorDto> rowErrors, ResultImportRowDto row, ExamRegistration registration)
    {
        if (registration.IsResultConfirmed && !row.AlreadyImported)
            AddRowError(rowErrors, row.ExcelRow, null, ResultConfirmationRules.LockedMessage);
    }

    /// <summary>
    /// Auto-resolution mode: no schedule/subject was selected, so each row is
    /// matched to its student's exam registration (exam type + academic year +
    /// optional program/college/level) and then to a subject offering by code.
    /// </summary>
    private async Task ValidateAutoContextAsync(
        ResultImportValidationResultDto result,
        bool allowUpdate,
        bool createMissingForms,
        CancellationToken cancellationToken)
    {
        // A second run over the same rows (the commit validates again) must not
        // see the form, exam or subject an earlier run resolved.
        foreach (var row in result.Rows)
        {
            row.ExamRegistrationId = 0;
            row.ExamScheduleId = 0;
            row.SubjectOfferingId = 0;
            row.ExistingResult = false;
            row.AlreadyImported = false;
        }

        var link = await LoadStudentLinkContextAsync(result.Rows, createMissingForms, cancellationToken);
        var studentIds = link.ByNumber.Values
            .Concat(link.ByAdmission.Values)
            .Select(student => student.Id)
            .Distinct()
            .ToList();

        var admissionIds = result.Rows
            .Where(r => r.StudentAdmissionId > 0)
            .Select(r => r.StudentAdmissionId)
            .Distinct()
            .ToList();
        var rollNumbers = result.Rows
            .Select(r => NormalizeRoll(r.ExamRollNo))
            .Where(roll => roll != null)
            .Select(roll => roll!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var registrations = await context.ExamRegistrations
            .AsNoTracking()
            .Include(er => er.SemesterEnrollment).ThenInclude(se => se!.StudentAdmission)
                .ThenInclude(sa => sa!.StudentRegistration)
            .Include(er => er.ApplicationVoucher).ThenInclude(av => av!.StudentRegistration)
            .Include(er => er.StudentRegistration)
            .Include(er => er.AcademicYear)
            .Include(er => er.ExamSchedule).ThenInclude(es => es!.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(er => er.ExamSchedule).ThenInclude(es => es!.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Include(er => er.ExamSchedule).ThenInclude(es => es!.Program).ThenInclude(p => p!.Level)
            .Include(er => er.ExamSchedule).ThenInclude(es => es!.ExamType)
            .Where(er => er.IsActive
                && er.ExamSchedule != null
                && ((er.SemesterEnrollment != null
                        && admissionIds.Contains(er.SemesterEnrollment.StudentAdmissionId))
                    || (er.ApplicationVoucher != null
                        && er.ApplicationVoucher.StudentRegistration != null
                        && er.ApplicationVoucher.StudentRegistration.StudentAdmissionId != null
                        && admissionIds.Contains(er.ApplicationVoucher.StudentRegistration.StudentAdmissionId.Value))))
            .ToListAsync(cancellationToken);

        // Forms that name their student directly: every form the student applied
        // for online, and every form an earlier import created.
        if (studentIds.Count > 0)
        {
            var studentRegistrations = await context.ExamRegistrations
                .AsNoTracking()
                .Include(er => er.SemesterEnrollment).ThenInclude(se => se!.StudentAdmission)
                    .ThenInclude(sa => sa!.StudentRegistration)
                .Include(er => er.ApplicationVoucher).ThenInclude(av => av!.StudentRegistration)
                .Include(er => er.StudentRegistration)
                .Include(er => er.AcademicYear)
                .Include(er => er.ExamSchedule).ThenInclude(es => es!.SemesterInstance).ThenInclude(si => si!.Semester)
                .Include(er => er.ExamSchedule).ThenInclude(es => es!.SemesterInstance).ThenInclude(si => si!.AcademicYear)
                .Include(er => er.ExamSchedule).ThenInclude(es => es!.Program).ThenInclude(p => p!.Level)
                .Include(er => er.ExamSchedule).ThenInclude(es => es!.ExamType)
                .Where(er => er.IsActive
                    && er.ExamSchedule != null
                    && er.StudentRegistrationId != null
                    && studentIds.Contains(er.StudentRegistrationId.Value))
                .ToListAsync(cancellationToken);

            var knownIds = registrations.Select(er => er.Id).ToHashSet();
            registrations.AddRange(studentRegistrations.Where(er => !knownIds.Contains(er.Id)));
        }

        // Registrations without a student link (legacy data) can only be found by roll.
        if (rollNumbers.Count > 0)
        {
            var rollRegistrations = await ApplyFacultyScope(context.ExamRegistrations
                    .AsNoTracking()
                    .Include(er => er.SemesterEnrollment).ThenInclude(se => se!.StudentAdmission)
                        .ThenInclude(sa => sa!.StudentRegistration)
                    .Include(er => er.ApplicationVoucher).ThenInclude(av => av!.StudentRegistration)
                    .Include(er => er.StudentRegistration)
                    .Include(er => er.AcademicYear)
                    .Include(er => er.ExamSchedule).ThenInclude(es => es!.SemesterInstance).ThenInclude(si => si!.Semester)
                    .Include(er => er.ExamSchedule).ThenInclude(es => es!.SemesterInstance).ThenInclude(si => si!.AcademicYear)
                    .Include(er => er.ExamSchedule).ThenInclude(es => es!.Program).ThenInclude(p => p!.Level)
                    .Include(er => er.ExamSchedule).ThenInclude(es => es!.ExamType))
                .Where(er => er.IsActive
                    && er.ExamSchedule != null
                    && ((er.ExamRollNumber != null && rollNumbers.Contains(er.ExamRollNumber))
                        || (er.SymbolNumber != null && rollNumbers.Contains(er.SymbolNumber))))
                .ToListAsync(cancellationToken);

            var knownIds = registrations.Select(er => er.Id).ToHashSet();
            registrations.AddRange(rollRegistrations.Where(er => !knownIds.Contains(er.Id)));
        }

        var admissionMap = BuildAdmissionMap(registrations);
        var rollMap = BuildRollMap(registrations);
        var studentMap = BuildStudentMap(registrations);
        var collegeCodes = result.Rows.Any(r => r.CollegeCode != null)
            ? await LoadCollegeCodesAsync(registrations.Select(er => er.CollegeId), cancellationToken)
            : [];

        var offeringCache = new Dictionary<int, List<SubjectOffering>>();
        var schemeCache = new Dictionary<(int ProgramId, int? AcademicYearId), GradingScheme?>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Pass 1: resolve each row to a registration, schedule, and offering.
        foreach (var row in result.Rows)
        {
            if (!row.IsWide && (row.ExamTypeId is null or < 1))
            {
                AddRowError(result.Errors, row.ExcelRow, ResultImportHeaders.ExamTypeID,
                    "Exam type is required when no exam schedule is selected.");
            }

            if (!row.IsWide && (row.AcademicYearId is null or < 1))
            {
                AddRowError(result.Errors, row.ExcelRow, ResultImportHeaders.AcademicYearID,
                    "Academic year is required when no exam schedule is selected.");
            }

            var student = ResolveStudent(row, link);
            var candidates = CollectCandidatesForRowExam(row, admissionMap, rollMap, studentMap);
            candidates = PreferRollMatches(candidates, row.ExamRollNo);

            // The Code column is the college code. It picks the form at that
            // college when the roll matches forms at several; a code that
            // matches none of them is ignored rather than failing the row.
            if (row.CollegeCode != null)
            {
                var atCollege = candidates
                    .Where(registration => collegeCodes.TryGetValue(registration.CollegeId, out var collegeCode)
                                        && string.Equals(collegeCode, row.CollegeCode, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (atCollege.Count > 0)
                    candidates = atCollege;
            }

            // Find the student's exam form for the exam the row names. When there
            // is none, the reason is kept: it is reported unless a form is created.
            ExamRegistration? registration = null;
            SubjectOffering? offering = null;
            string? missingColumn;
            string missingReason;
            var hasNoFormForExam = true;

            if (candidates.Count == 0)
            {
                missingColumn = MissingIdentityColumn(row);
                missingReason = MissingIdentityMessage(row, "was not found.");
            }
            else
            {
                var matches = candidates.Where(er => MatchesRow(er, row)).ToList();
                if (matches.Count == 0)
                {
                    missingColumn = MissingIdentityColumn(row);
                    missingReason = MissingIdentityMessage(row,
                        $"has no exam registration for exam type {row.ExamTypeId} in academic year {row.AcademicYearId} for the supplied program/college/level.");
                }
                else
                {
                    var resolution = await ResolveOfferingForRowAsync(matches, row, offeringCache, cancellationToken);
                    registration = resolution.Registration;
                    offering = resolution.Offering;
                    missingColumn = resolution.Column;
                    missingReason = resolution.Error ?? "";
                    hasNoFormForExam = resolution.SubjectNotOffered;
                }
            }

            if (registration == null && link.CreateMissingForms && hasNoFormForExam)
            {
                var studentForms = student != null && studentMap.TryGetValue(student.Id, out var ownForms)
                    ? ownForms
                    : [];

                var plan = await PlanNewFormAsync(
                    row, student, studentForms, link, offeringCache, result.Rows, cancellationToken);

                if (plan.Registration != null)
                {
                    registration = plan.Registration;
                    offering = plan.Offering;

                    if (registrations.All(known => known.Id != registration.Id))
                        registrations.Add(registration);
                }
                else if (plan.Error != null)
                {
                    missingColumn = plan.Column;
                    missingReason = plan.Error;
                }
            }

            if (registration == null || offering == null)
            {
                AddRowError(result.Errors, row.ExcelRow, missingColumn, missingReason);
                continue;
            }

            var schedule = registration.ExamSchedule!;

            if (row.IsWide)
                ApplyWideOfferingDefaults(row, offering, null);

            if (!CanAccessRegistration(registration))
            {
                AddRowError(result.Errors, row.ExcelRow, ResultImportHeaders.CollegeID,
                    "The student's exam registration is outside your faculty: its college or program belongs to another faculty.");
                continue;
            }

            var registrationNumber = registration.SemesterEnrollment?.StudentAdmission?.StudentRegistration?.RegistrationNumber
                                     ?? registration.ApplicationVoucher?.StudentRegistration?.RegistrationNumber
                                     ?? "";
            if (!string.IsNullOrWhiteSpace(row.RegistrationNo)
                && !string.IsNullOrWhiteSpace(registrationNumber)
                && !string.Equals(registrationNumber, row.RegistrationNo, StringComparison.OrdinalIgnoreCase))
            {
                AddRowError(result.Errors, row.ExcelRow, ResultImportHeaders.RegistrationNo,
                    $"Registration number does not match the database value '{registrationNumber}'.");
                continue;
            }

            row.ExamRegistrationId = registration.Id;
            row.ExamScheduleId = schedule.Id;
            row.SubjectOfferingId = offering.Id;

            NoteStudentLink(row, registration, schedule, student, link, result.Errors);

            var duplicateKey = $"{registration.Id}:{offering.Id}";
            if (!seenKeys.Add(duplicateKey))
            {
                AddRowError(result.Errors, row.ExcelRow, ResultImportHeaders.SubjectCode,
                    "Duplicate student/subject row: this student already appears for the same subject in the workbook.");
            }
        }

        // Pass 2: batch-load existing results for every resolved row.
        // A form this upload creates has a negative placeholder id until the commit.
        var resolvedRows = result.Rows
            .Where(r => r.ExamRegistrationId != 0 && r.SubjectOfferingId > 0 && r.ExamScheduleId > 0)
            .ToList();
        var resolvedRegistrations = resolvedRows.Select(r => r.ExamRegistrationId).Distinct().ToList();
        var resolvedOfferings = resolvedRows.Select(r => r.SubjectOfferingId).Distinct().ToList();

        var existingResults = resolvedRegistrations.Count == 0
            ? []
            : await context.ExamSubjectResults
                .AsNoTracking()
                .Where(esr => resolvedRegistrations.Contains(esr.ExamRegistrationId)
                           && resolvedOfferings.Contains(esr.SubjectOfferingId)
                           && esr.IsActive)
                .ToListAsync(cancellationToken);

        var existingByKey = existingResults
            .GroupBy(esr => (esr.ExamRegistrationId, ScheduleId: esr.ExamScheduleId ?? 0, esr.SubjectOfferingId))
            .ToDictionary(g => g.Key, g => g.ToList());

        var registrationLookup = registrations.ToDictionary(er => er.Id);

        // Pass 3: content validation against each row's resolved offering.
        foreach (var row in resolvedRows)
        {
            var rowErrors = new List<ResultImportRowErrorDto>();
            var registration = registrationLookup.GetValueOrDefault(row.ExamRegistrationId);
            var schedule = registration?.ExamSchedule;
            if (registration == null || schedule == null)
            {
                AddRowError(rowErrors, row.ExcelRow, null,
                    "The row could not be resolved to an exam registration and schedule.");
                result.Errors.AddRange(rowErrors);
                continue;
            }

            if (!schemeCache.TryGetValue((schedule.ProgramId, schedule.SemesterInstance?.AcademicYearId), out var scheme))
            {
                scheme = gradeCalculationService.ResolveSchemeForProgram(
                    schedule.ProgramId, schedule.SemesterInstance?.AcademicYearId);
                schemeCache[(schedule.ProgramId, schedule.SemesterInstance?.AcademicYearId)] = scheme;
            }

            var offering = offeringCache[schedule.Id].First(o => o.Id == row.SubjectOfferingId);

            if (row.IsWide)
                ApplyWideOfferingDefaults(row, offering, scheme);

            ExamSubjectResult? storedResult = null;
            if (existingByKey.TryGetValue((registration.Id, schedule.Id, offering.Id), out var existingList))
            {
                if (existingList.Count > 1)
                {
                    AddRowError(rowErrors, row.ExcelRow, null,
                        "More than one result row already exists for this student and subject. Resolve the duplicate data before importing.");
                }
                else
                {
                    row.ExistingResult = true;
                    if (!allowUpdate)
                        storedResult = existingList[0];
                }
            }

            ValidateRowContent(rowErrors, row, schedule, offering, scheme, storedResult);
            CheckResultLock(rowErrors, row, registration);

            result.Errors.AddRange(rowErrors);
        }

        FillStudentLinkSummary(result, link);
    }

    private static bool MatchesRow(ExamRegistration registration, ResultImportRowDto row)
    {
        var schedule = registration.ExamSchedule;
        if (schedule == null) return false;

        if (row.ExamTypeId.HasValue && schedule.ExamTypeId != row.ExamTypeId.Value)
            return false;

        if (row.AcademicYearId.HasValue
            && registration.AcademicYearId != row.AcademicYearId.Value
            && (schedule.SemesterInstance?.AcademicYearId ?? 0) != row.AcademicYearId.Value)
            return false;

        // Legacy registrations store the program of the offering they were
        // migrated from (for example 8/9) or no program at all, while the
        // schedule carries the program the result belongs to. Accept either so
        // exported legacy rows round-trip.
        if (row.ProgramId.HasValue
            && schedule.ProgramId != row.ProgramId.Value
            && registration.ProgramsId.GetValueOrDefault(schedule.ProgramId) != row.ProgramId.Value)
            return false;

        if (row.CollegeId.HasValue && registration.CollegeId != row.CollegeId.Value)
            return false;

        var levelId = schedule.LevelId ?? schedule.Program?.LevelId;
        if (row.LevelId.HasValue && levelId.HasValue && levelId.Value != row.LevelId.Value)
            return false;

        return true;
    }

    /// <summary>
    /// Maps a student admission id to every active registration
    /// </summary>
    private static Dictionary<int, List<ExamRegistration>> BuildAdmissionMap(
        IEnumerable<ExamRegistration> registrations)
    {
        var map = new Dictionary<int, List<ExamRegistration>>();
        foreach (var registration in registrations)
        {
            var admissionId = ResolveAdmissionId(registration);
            if (!admissionId.HasValue) continue;

            if (!map.TryGetValue(admissionId.Value, out var list))
                map[admissionId.Value] = list = [];

            if (list.All(existing => existing.Id != registration.Id))
                list.Add(registration);
        }

        return map;
    }

    /// <summary>
    /// Maps an exam roll (and legacy symbol number) to the registrations that
    /// carry it. Legacy registrations have no student link and can only be
    /// resolved this way.
    /// </summary>
    private static Dictionary<string, List<ExamRegistration>> BuildRollMap(
        IEnumerable<ExamRegistration> registrations)
    {
        var map = new Dictionary<string, List<ExamRegistration>>(StringComparer.OrdinalIgnoreCase);
        foreach (var registration in registrations)
        {
            foreach (var roll in RollKeys(registration))
            {
                if (!map.TryGetValue(roll, out var list))
                    map[roll] = list = [];

                if (list.All(existing => existing.Id != registration.Id))
                    list.Add(registration);
            }
        }

        return map;
    }

    private static IEnumerable<string> RollKeys(ExamRegistration registration)
    {
        var roll = NormalizeRoll(registration.ExamRollNumber);
        if (roll != null) yield return roll;

        var symbol = NormalizeRoll(registration.SymbolNumber);
        if (symbol != null && !string.Equals(symbol, roll, StringComparison.OrdinalIgnoreCase))
            yield return symbol;
    }

    private static string? NormalizeRoll(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static bool RollMatches(ExamRegistration registration, string roll) =>
        string.Equals(NormalizeRoll(registration.ExamRollNumber), roll, StringComparison.OrdinalIgnoreCase)
        || string.Equals(NormalizeRoll(registration.SymbolNumber), roll, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves the registrations a row can belong to. A supplied admission id is
    /// authoritative: the roll is only used to narrow those candidates (legacy
    /// vouchers share one admission across several rolls). Next come the forms of
    /// the student the row's registration number names. The roll becomes the sole
    /// key only when neither lookup finds anything. Used when an exam is selected:
    /// every form loaded then is on that exam.
    /// </summary>
    private static List<ExamRegistration> CollectIdentityCandidates(
        ResultImportRowDto row,
        IReadOnlyDictionary<int, List<ExamRegistration>> admissionMap,
        IReadOnlyDictionary<string, List<ExamRegistration>> rollMap,
        IReadOnlyDictionary<int, List<ExamRegistration>> studentMap)
    {
        var candidates = IdentityLookups(row, admissionMap, rollMap, studentMap)
            .FirstOrDefault(lookup => lookup.Count > 0);

        return candidates == null ? [] : DistinctById(candidates);
    }

    /// <summary>
    /// The forms a row can belong to when no exam is selected. The lookups run in the
    /// order of <see cref="CollectIdentityCandidates"/>, but a lookup whose forms are
    /// all for other exams does not end the search. An earlier upload links a student
    /// to the forms of its own exams; the student's form for this row's exam may still
    /// name no student, and then only its roll finds it. When no lookup finds a form
    /// for the row's exam, the first that found any is returned, so the error names
    /// the exams the student does have.
    /// </summary>
    private static List<ExamRegistration> CollectCandidatesForRowExam(
        ResultImportRowDto row,
        IReadOnlyDictionary<int, List<ExamRegistration>> admissionMap,
        IReadOnlyDictionary<string, List<ExamRegistration>> rollMap,
        IReadOnlyDictionary<int, List<ExamRegistration>> studentMap)
    {
        List<ExamRegistration>? firstFound = null;

        foreach (var lookup in IdentityLookups(row, admissionMap, rollMap, studentMap))
        {
            if (lookup.Count == 0) continue;

            if (lookup.Any(registration => MatchesRow(registration, row)))
                return DistinctById(lookup);

            firstFound ??= lookup;
        }

        return firstFound == null ? [] : DistinctById(firstFound);
    }

    /// <summary>
    /// The ways a row names its exam form, in order: the student admission, the forms
    /// known to belong to the student of the row's registration number, the exam roll.
    /// </summary>
    private static IEnumerable<List<ExamRegistration>> IdentityLookups(
        ResultImportRowDto row,
        IReadOnlyDictionary<int, List<ExamRegistration>> admissionMap,
        IReadOnlyDictionary<string, List<ExamRegistration>> rollMap,
        IReadOnlyDictionary<int, List<ExamRegistration>> studentMap)
    {
        if (row.StudentAdmissionId > 0)
            yield return admissionMap.GetValueOrDefault(row.StudentAdmissionId) ?? [];

        if (row.StudentRegistrationId is int studentId)
            yield return studentMap.GetValueOrDefault(studentId) ?? [];

        var roll = NormalizeRoll(row.ExamRollNo);
        if (roll != null)
            yield return rollMap.GetValueOrDefault(roll) ?? [];
    }

    private static List<ExamRegistration> DistinctById(IEnumerable<ExamRegistration> registrations) =>
        registrations
            .GroupBy(registration => registration.Id)
            .Select(group => group.First())
            .ToList();

    private static List<ExamRegistration> PreferRollMatches(
        List<ExamRegistration> candidates,
        string? examRollNo)
    {
        var roll = NormalizeRoll(examRollNo);
        if (roll == null || candidates.Count <= 1) return candidates;

        var rollMatches = candidates.Where(registration => RollMatches(registration, roll)).ToList();
        return rollMatches.Count > 0 ? rollMatches : candidates;
    }

    private static string MissingIdentityColumn(ResultImportRowDto row) =>
        row.StudentAdmissionId > 0
            ? ResultImportHeaders.StudentAdmissionID
            : ResultImportHeaders.ExamRollNo;

    private static string AmbiguousIdentityColumn(ResultImportRowDto row) => MissingIdentityColumn(row);

    private static string MissingIdentityMessage(ResultImportRowDto row, string suffix)
    {
        var identity = row.StudentAdmissionId > 0
            ? $"Student admission {row.StudentAdmissionId}"
            : $"Exam roll '{row.ExamRollNo}'";

        return $"{identity} {suffix}";
    }

    /// <summary>
    /// Restricts a registration query to what the caller may import into: a super
    /// admin everything the office filter shows, a faculty admin only forms at the
    /// faculty's colleges for the faculty's own programs, anyone else nothing.
    /// </summary>
    private IQueryable<ExamRegistration> ApplyFacultyScope(IQueryable<ExamRegistration> query)
    {
        if (userContext.IsSuperAdmin) return query;

        if (IsFacultyAdminWithFaculty)
        {
            var facultyId = userContext.FacultyId!.Value;
            var collegeIds = userContext.FacultyCollegeIds;
            return query.Where(registration =>
                collegeIds.Contains(registration.CollegeId)
                && registration.ExamSchedule != null
                && registration.ExamSchedule.Program != null
                && registration.ExamSchedule.Program.FacultyId == facultyId);
        }

        return query.Where(_ => false);
    }

    private sealed record OfferingResolution(
        ExamRegistration? Registration,
        SubjectOffering? Offering,
        string? Column,
        string? Error)
    {
        /// <summary>
        /// True when none of the student's matched exams offers the row's subject,
        /// so the row may belong to an exam the student has no form for.
        /// </summary>
        public bool SubjectNotOffered { get; init; }

        public static OfferingResolution Resolved(ExamRegistration registration, SubjectOffering offering) =>
            new(registration, offering, null, null);

        public static OfferingResolution Failed(string column, string error) =>
            new(null, null, column, error);
    }

    /// <summary>
    /// Picks the registration/offering pair a row belongs to. When a student has
    /// registrations on several schedules (for example a Partial 2nd-semester and
    /// 4th-semester sitting in the same year), the subject code decides which one
    /// the row belongs to.
    /// </summary>
    private async Task<OfferingResolution> ResolveOfferingForRowAsync(
        List<ExamRegistration> matches,
        ResultImportRowDto row,
        Dictionary<int, List<SubjectOffering>> offeringCache,
        CancellationToken cancellationToken)
    {
        var code = row.SubjectCode.Trim();
        var resolved = new List<(ExamRegistration Registration, SubjectOffering Offering)>();

        foreach (var registration in matches)
        {
            var schedule = registration.ExamSchedule;
            if (schedule == null) continue;

            if (!offeringCache.TryGetValue(schedule.Id, out var offerings))
            {
                offerings = await LoadOfferingsForScheduleAsync(schedule, cancellationToken);
                offeringCache[schedule.Id] = offerings;
            }

            foreach (var offering in offerings.Where(offering => string.Equals(
                         (offering.SubjectCatalog?.SubjectCode ?? "").Trim(),
                         code,
                         StringComparison.OrdinalIgnoreCase)))
            {
                resolved.Add((registration, offering));
            }
        }

        if (resolved.Count == 0)
        {
            var scheduleNames = string.Join(", ", matches
                .Select(match => match.ExamSchedule?.ExamScheduleName ?? $"Schedule #{match.ExamScheduleId}")
                .Distinct(StringComparer.OrdinalIgnoreCase));

            return OfferingResolution.Failed(
                    ResultImportHeaders.SubjectCode,
                    $"Subject code '{row.SubjectCode}' is not offered for the matched exam schedule(s): {scheduleNames}.")
                with { SubjectNotOffered = true };
        }

        if (resolved.Count > 1)
        {
            var registrations = resolved
                .Select(pair => pair.Registration)
                .DistinctBy(registration => registration.Id)
                .ToList();

            if (registrations.Count > 1)
            {
                var scheduleNames = string.Join(", ", registrations
                    .Select(registration => registration.ExamSchedule?.ExamScheduleName
                                            ?? $"Schedule #{registration.ExamScheduleId}")
                    .Distinct(StringComparer.OrdinalIgnoreCase));

                return OfferingResolution.Failed(
                    MissingIdentityColumn(row),
                    $"More than one exam registration matches this row ({scheduleNames}). Add ExamRollNo or select the exam schedule and subject.");
            }

            return OfferingResolution.Failed(
                ResultImportHeaders.SubjectCode,
                $"More than one subject offering matches code '{row.SubjectCode}'.");
        }

        return OfferingResolution.Resolved(resolved[0].Registration, resolved[0].Offering);
    }

    /// <summary>
    /// Offerings that can be matched by subject code for a schedule.
    /// <para>
    /// Offerings already recorded on the schedule are authoritative: legacy
    /// schedules store results against offerings that belong to other
    /// program/semester rows, so the program-scoped catalogue alone would never
    /// find them. The schedule's own active offerings are then added for
    /// subjects that have no result on the schedule yet.
    /// </para>
    /// </summary>
    private async Task<List<SubjectOffering>> LoadOfferingsForScheduleAsync(
        ExamSchedule schedule,
        CancellationToken cancellationToken)
    {
        var offerings = new List<SubjectOffering>();
        var recordedCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Every offering that already has a result on this schedule, including
        //    soft-deleted result rows: that is the offering identity the database
        //    already uses for the subject, so new/updated marks must reuse it.
        var recordedOfferingIds = await context.ExamSubjectResults
            .AsNoTracking()
            .Where(esr => esr.ExamScheduleId == schedule.Id)
            .Select(esr => esr.SubjectOfferingId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (recordedOfferingIds.Count > 0)
        {
            var recorded = await context.SubjectOfferings
                .AsNoTracking()
                .Include(so => so.SubjectCatalog)
                .Include(so => so.Semester)
                .Include(so => so.CurriculumVersion)
                .Where(so => recordedOfferingIds.Contains(so.Id))
                .OrderBy(so => so.DisplayOrder).ThenBy(so => so.Id)
                .ToListAsync(cancellationToken);

            foreach (var offering in recorded)
            {
                offerings.Add(offering);

                var code = offering.SubjectCatalog?.SubjectCode?.Trim();
                if (!string.IsNullOrEmpty(code))
                    recordedCodes.Add(code);
            }
        }

        // 2. Active offerings of the schedule's program/semester for subjects that
        //    have no result on the schedule yet. Inactive offerings are retired and
        //    must not be picked by code.
        var semesterNumber = schedule.SemesterInstance?.Semester?.Number ?? 0;
        if (semesterNumber > 0)
        {
            var curriculumVersionId = await CurriculumVersionResolver.ResolveAsync(
                context, schedule.ProgramId, schedule.SemesterInstance!.AcademicYearId);

            var programOfferings = await context.SubjectOfferings
                .AsNoTracking()
                .Include(so => so.SubjectCatalog)
                .Include(so => so.Semester)
                .Include(so => so.CurriculumVersion)
                .Where(so => so.IsActive
                          && so.ProgramId == schedule.ProgramId
                          && so.Semester != null && so.Semester.Number == semesterNumber)
                .OrderByDescending(so => curriculumVersionId.HasValue
                                         && so.CurriculumVersionId == curriculumVersionId.Value)
                .ThenBy(so => so.DisplayOrder)
                .ThenBy(so => so.Id)
                .ToListAsync(cancellationToken);

            foreach (var offering in programOfferings)
            {
                var code = offering.SubjectCatalog?.SubjectCode?.Trim() ?? "";
                if (code.Length == 0 || !recordedCodes.Contains(code))
                    offerings.Add(offering);
            }
        }

        return offerings;
    }

    private void ApplyWideOfferingDefaults(ResultImportRowDto row, SubjectOffering offering, GradingScheme? scheme)
    {
        var catalog = offering.SubjectCatalog;
        if (catalog != null)
        {
            if (string.IsNullOrWhiteSpace(row.SubjectName))
                row.SubjectName = catalog.SubjectName ?? "";
            if (row.CreditHour <= 0)
                row.CreditHour = catalog.CreditHours ?? 0;
        }

        if (!row.TheoryFullMark.HasValue) row.TheoryFullMark = offering.TheoryFullMarks;
        if (!row.PracticalFullMark.HasValue) row.PracticalFullMark = offering.PracticalFullMarks;
        if (!row.InternalFullMark.HasValue) row.InternalFullMark = offering.InternalTheoryFullMarks;
        if (!row.TheoryPassMark.HasValue) row.TheoryPassMark = offering.TheoryPassMarks;
        if (!row.PracticalPassMark.HasValue) row.PracticalPassMark = offering.PracticalPassMarks;
        if (!row.InternalPassMark.HasValue) row.InternalPassMark = offering.InternalTheoryPassMarks;

        if (!row.GradePoint.HasValue && !string.IsNullOrWhiteSpace(row.GradeLetter) && scheme != null)
        {
            var gp = gradeCalculationService.GetGradePointValue(row.GradeLetter!, scheme);
            if (gp.HasValue) row.GradePoint = gp.Value;
        }
    }

    private const string ExistingResultMessage =
        "A result already exists for this student and subject. Existing results are not replaced by this import.";

    private const string DifferentExistingResultMessage =
        "A result already exists for this student and subject, with different marks or grade. Existing results are not replaced by this import.";

    /// <summary>
    /// Subject identity, credit hour, marks, and grade checks shared by both the
    /// selected-context and auto-resolution validation paths.
    /// <para>
    /// <paramref name="storedResult"/> is the one result already stored for the
    /// row, when the upload may not replace results. A row that holds the same
    /// marks and grade is marked as already imported and is not an error; a row
    /// that holds anything else is rejected.
    /// </para>
    /// </summary>
    private void ValidateRowContent(
        List<ResultImportRowErrorDto> rowErrors,
        ResultImportRowDto row,
        ExamSchedule schedule,
        SubjectOffering offering,
        GradingScheme? scheme,
        ExamSubjectResult? storedResult = null)
    {
        row.AlreadyImported = false;

        var semesterNumber = schedule.SemesterInstance?.Semester?.Number ?? 0;
        var subjectCode = offering.SubjectCatalog?.SubjectCode ?? "";
        var subjectName = offering.SubjectCatalog?.SubjectName ?? "";
        var creditHours = offering.SubjectCatalog?.CreditHours ?? 0;

        if (!string.Equals(subjectCode.Trim(), row.SubjectCode.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.SubjectCode,
                $"Subject code does not match the resolved offering ('{subjectCode}').");
        }

        if (!string.Equals(subjectName.Trim(), row.SubjectName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.SubjectName,
                $"Subject name does not match the resolved offering ('{subjectName}').");
        }

        if (creditHours > 0 && row.CreditHour <= 0)
        {
            AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.CreditHour,
                $"Credit hour is required for this subject ({creditHours}).");
        }
        else if (creditHours > 0 && row.CreditHour != creditHours)
        {
            AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.CreditHour,
                $"Credit hour does not match the subject catalog value ({creditHours}).");
        }

        if (semesterNumber <= 0)
        {
            AddRowError(rowErrors, row.ExcelRow, null,
                "The exam schedule does not have a semester, so results cannot be imported.");
        }

        // These two check what the import would write. They also settle the
        // row's grade letter, so they run before the row is compared.
        var valueErrors = new List<ResultImportRowErrorDto>();
        ValidateOfferingMarks(valueErrors, row, offering);
        ValidateGrade(valueErrors, row, offering, schedule, scheme);

        if (storedResult != null && HoldsSameResult(storedResult, row))
        {
            // Nothing is written for this row, so the checks on its marks and
            // grade do not apply to it.
            row.AlreadyImported = true;
            return;
        }

        if (storedResult != null)
            AddRowError(rowErrors, row.ExcelRow, null, DifferentExistingResultMessage);

        rowErrors.AddRange(valueErrors);
    }

    /// <summary>
    /// True when the stored result already holds what the row would write: the
    /// same theory, practical and internal marks and the same grade letter. An
    /// empty mark and a zero are different.
    /// </summary>
    private static bool HoldsSameResult(ExamSubjectResult stored, ResultImportRowDto row) =>
        SameMark(stored.ObtainedMarksTheory, row.TheoryMarks)
        && SameMark(stored.ObtainedMarksPractical, row.PracticalMarks)
        && SameMark(stored.ObtainedMarksTheoryInternal, row.InternalMarks)
        && stored.TheoryMarkStatus == row.TheoryStatus
        && stored.PracticalMarkStatus == row.PracticalStatus
        && stored.InternalMarkStatus == row.InternalStatus
        && string.Equals(
            (stored.GradeLetter ?? "").Trim(), (row.GradeLetter ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool SameMark(float? stored, float? supplied) =>
        stored.HasValue == supplied.HasValue
        && (!stored.HasValue || Math.Abs(stored.Value - supplied!.Value) < 0.001f);

    private void ValidateOfferingMarks(
        List<ResultImportRowErrorDto> rowErrors,
        ResultImportRowDto row,
        SubjectOffering offering)
    {
        CheckFullMark(rowErrors, row, ResultImportHeaders.TheoryFullMark, row.TheoryFullMark, offering.TheoryFullMarks, offering.HasTheory);
        CheckFullMark(rowErrors, row, ResultImportHeaders.PracticalFullMark, row.PracticalFullMark, offering.PracticalFullMarks, offering.HasPractical);
        CheckFullMark(rowErrors, row, ResultImportHeaders.InternalFullMark, row.InternalFullMark, offering.InternalTheoryFullMarks, offering.HasInternal);
        CheckFullMark(rowErrors, row, ResultImportHeaders.TheoryPassMark, row.TheoryPassMark, offering.TheoryPassMarks, offering.HasTheory);
        CheckFullMark(rowErrors, row, ResultImportHeaders.PracticalPassMark, row.PracticalPassMark, offering.PracticalPassMarks, offering.HasPractical);
        CheckFullMark(rowErrors, row, ResultImportHeaders.InternalPassMark, row.InternalPassMark, offering.InternalTheoryPassMarks, offering.HasInternal);

        CheckMarks(rowErrors, row, ResultImportHeaders.TheoryMarks, row.TheoryMarks, offering.TheoryFullMarks, offering.HasTheory);
        CheckMarks(rowErrors, row, ResultImportHeaders.PracticalMarks, row.PracticalMarks, offering.PracticalFullMarks, offering.HasPractical);
        CheckMarks(rowErrors, row, ResultImportHeaders.InternalMarks, row.InternalMarks, offering.InternalTheoryFullMarks, offering.HasInternal);

        CheckMarkStatus(rowErrors, row, ResultImportHeaders.TheoryMarks, row.TheoryStatus, MarkComponent.Theory, offering.HasTheory);
        CheckMarkStatus(rowErrors, row, ResultImportHeaders.PracticalMarks, row.PracticalStatus, MarkComponent.Practical, offering.HasPractical);
        CheckMarkStatus(rowErrors, row, ResultImportHeaders.InternalMarks, row.InternalStatus, MarkComponent.Internal, offering.HasInternal);
    }

    /// <summary>
    /// A status token (Abs, Exp, NQ, WH) in a mark cell must belong to a component the
    /// subject offers and must be one FWUEMIS allowed on that component.
    /// </summary>
    private static void CheckMarkStatus(
        List<ResultImportRowErrorDto> rowErrors,
        ResultImportRowDto row,
        string column,
        MarkStatus status,
        MarkComponent component,
        bool isOffered)
    {
        if (status == MarkStatus.Normal) return;

        if (!isOffered)
        {
            AddRowError(rowErrors, row.ExcelRow, column,
                $"'{MarkStatusRules.Token(status)}' was supplied for a component that is not offered by the selected subject.");
            return;
        }

        if (!MarkStatusRules.IsAllowed(component, status))
        {
            AddRowError(rowErrors, row.ExcelRow, column,
                $"'{MarkStatusRules.Token(status)}' cannot be recorded on the {component.ToString().ToLowerInvariant()} marks.");
        }
    }

    private static void CheckFullMark(
        List<ResultImportRowErrorDto> rowErrors,
        ResultImportRowDto row,
        string column,
        float? supplied,
        float? configured,
        bool isOffered)
    {
        if (supplied.HasValue && !isOffered && supplied.Value > 0)
        {
            AddRowError(rowErrors, row.ExcelRow, column, "This mark component is not offered by the selected subject.");
            return;
        }

        if (supplied.HasValue && configured.HasValue && Math.Abs(supplied.Value - configured.Value) > 0.001f)
        {
            AddRowError(rowErrors, row.ExcelRow, column,
                $"Full/pass mark does not match the selected offering value ({configured.Value.ToString(CultureInfo.InvariantCulture)}).");
        }
    }

    private static void CheckMarks(
        List<ResultImportRowErrorDto> rowErrors,
        ResultImportRowDto row,
        string column,
        float? marks,
        float? fullMarks,
        bool isOffered)
    {
        if (!marks.HasValue) return;

        if (!isOffered)
        {
            AddRowError(rowErrors, row.ExcelRow, column, "Marks were supplied for a component that is not offered by the selected subject.");
            return;
        }

        if (marks.Value < 0)
        {
            AddRowError(rowErrors, row.ExcelRow, column, "Marks cannot be negative.");
        }
        else if (fullMarks.HasValue && marks.Value > fullMarks.Value)
        {
            AddRowError(rowErrors, row.ExcelRow, column,
                $"Marks cannot exceed the full marks ({fullMarks.Value.ToString(CultureInfo.InvariantCulture)}).");
        }
    }

    private void ValidateGrade(
        List<ResultImportRowErrorDto> rowErrors,
        ResultImportRowDto row,
        SubjectOffering offering,
        ExamSchedule schedule,
        GradingScheme? scheme)
    {
        var letter = (row.GradeLetter ?? "").Trim().ToUpperInvariant();
        row.GradeLetter = letter;

        // A mark status decides the grade: the token is the letter and the grade point
        // is 0, as in FWUEMIS. A grade letter that disagrees with the token is an error;
        // a blank or token letter is set to the token of the combined status.
        var combinedStatus = row.CombinedStatus;
        if (combinedStatus != MarkStatus.Normal)
        {
            var token = MarkStatusRules.Token(combinedStatus)!;
            if (letter.Length > 0 && !MarkStatusRules.IsToken(letter))
            {
                AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.GradeLetter,
                    $"Grade letter '{letter}' does not match the mark '{token}'; the grade of such a subject is '{token}'.");
            }

            row.GradeLetter = token;

            if (row.GradePoint.HasValue && row.GradePoint.Value != 0m)
            {
                AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.GradePoint,
                    $"Grade point must be 0 for grade '{token}'.");
            }

            return;
        }

        if (letter.Length == 0)
            return;

        if (MarkStatusRules.IsToken(letter))
        {
            AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.GradeLetter,
                $"Grade letter '{letter}' needs the same token in a mark column (TheoryMarks, PracticalMarks or InternalMarks).");
            return;
        }

        GradeDefinition? definition = null;
        if (scheme?.GradeDefinitions is { Count: > 0 })
        {
            definition = scheme.GradeDefinitions
                .FirstOrDefault(gd => string.Equals(gd.GradeLetter, letter, StringComparison.OrdinalIgnoreCase));

            if (definition == null)
            {
                AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.GradeLetter,
                    $"Grade letter '{letter}' is not defined by the grading scheme '{scheme.Name}'.");
            }
            else
            {
                row.GradeLetter = definition.GradeLetter;
                if (row.GradePoint.HasValue
                    && Math.Abs(row.GradePoint.Value - definition.GradePoint) > 0.01m)
                {
                    AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.GradePoint,
                        $"Grade point does not match the grading scheme value ({definition.GradePoint.ToString(CultureInfo.InvariantCulture)}) for grade '{definition.GradeLetter}'.");
                }
            }
        }
        else if (!GradeLetterPattern().IsMatch(letter))
        {
            AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.GradeLetter,
                "Grade letter is not in a recognised format.");
        }

        if (!row.GradePoint.HasValue)
        {
            AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.GradePoint, "Grade point is required.");
        }
        else if (row.GradePoint.Value < 0 || row.GradePoint.Value > 4.0m)
        {
            AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.GradePoint,
                "Grade point must be between 0 and 4.");
        }

        var hasMarks = row.TheoryMarks.HasValue || row.PracticalMarks.HasValue || row.InternalMarks.HasValue;
        if (!hasMarks || definition == null)
            return;

        var scratch = new ExamSubjectResult
        {
            ObtainedMarksTheory = row.TheoryMarks,
            ObtainedMarksPractical = row.PracticalMarks,
            ObtainedMarksTheoryInternal = row.InternalMarks,
            TheoryMarkStatus = row.TheoryStatus,
            PracticalMarkStatus = row.PracticalStatus,
            InternalMarkStatus = row.InternalStatus,
            GradingSchemeId = scheme!.Id
        };
        gradeCalculationService.AssignGrades(scratch, offering, false);

        if (string.IsNullOrWhiteSpace(scratch.GradeLetter))
            return;

        if (row.MergedDuplicateBlocks)
        {
            // Repeated subject blocks in one wide row were merged, so the grade
            // must follow the merged marks rather than either source block.
            row.GradeLetter = scratch.GradeLetter;

            var mergedPoint = gradeCalculationService.GetGradePointValue(scratch.GradeLetter, scheme);
            if (mergedPoint.HasValue)
                row.GradePoint = mergedPoint.Value;

            return;
        }

        if (!string.Equals(scratch.GradeLetter, row.GradeLetter, StringComparison.OrdinalIgnoreCase))
        {
            AddRowError(rowErrors, row.ExcelRow, ResultImportHeaders.GradeLetter,
                $"Grade letter '{row.GradeLetter}' does not match the grade calculated from the supplied marks ('{scratch.GradeLetter}').");
        }
    }

    private static System.Text.RegularExpressions.Regex GradeLetterPattern() =>
        new("^[A-F][+-]?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    // ---------------------------------------------------------------------
    // Commit
    // ---------------------------------------------------------------------

    public async Task<ResultImportCommitResultDto> CommitAsync(
        string token,
        bool allowUpdate,
        CancellationToken cancellationToken = default)
    {
        EnsureCanImportResults();

        if (string.IsNullOrWhiteSpace(token))
            return FailedCommit("A validation token is required.");

        if (!cache.TryGetValue<TokenPayload>(CacheKey(token), out var payload) || payload == null)
            return FailedCommit("The validation session has expired or is invalid. Upload the workbook again.");

        if (!string.Equals(payload.UserId, userContext.UserId, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("This validation session belongs to a different user.");

        if (payload.Committed)
            return FailedCommit("This validation session has already been committed. Upload the workbook again to import it a second time.");

        if (!payload.Valid || payload.Errors.Count > 0)
            return FailedCommit("The uploaded workbook still has validation errors and cannot be committed.", payload.Errors);

        if (allowUpdate && !payload.AllowUpdate)
            return FailedCommit("Updating existing results was not authorised during validation.");

        if (payload.AllowUpdate && payload.Rows.Any(r => r.ExistingResult) && !allowUpdate)
            return FailedCommit("Existing results must be re-confirmed for update before committing. Validate the workbook again.");

        if (payload.CreateMissingForms && !CanCreateExamForms)
            throw new UnauthorizedAccessException("Only a super admin or a faculty admin can create exam forms from a result import.");

        var revalidation = new ResultImportValidationResultDto
        {
            AutoResolved = payload.AutoResolved,
            ExamScheduleId = payload.ExamScheduleId,
            SubjectOfferingId = payload.SubjectOfferingId,
            CollegeId = payload.CollegeId,
            AllowUpdate = payload.AllowUpdate,
            Rows = payload.Rows
        };

        ExamSchedule? contextSchedule = null;
        SubjectOffering? contextOffering = null;

        if (payload.AutoResolved)
        {
            await ValidateAutoContextAsync(
                revalidation, payload.AllowUpdate, payload.CreateMissingForms, cancellationToken);
        }
        else
        {
            (contextSchedule, contextOffering) = await LoadContextAsync(
                payload.ExamScheduleId, payload.SubjectOfferingId, payload.CollegeId!.Value, cancellationToken);

            await ValidateSingleContextAsync(
                revalidation, contextSchedule, contextOffering, payload.CollegeId.Value, payload.AllowUpdate, cancellationToken);
        }

        FinalizeCounts(revalidation);
        if (revalidation.Errors.Count > 0)
        {
            await auditLogWriter.LogAsync(
                ActivityTypes.ResultImportFailed,
                $"Result import commit revalidation failed for {ScopeLabel(contextSchedule, contextOffering, payload.AutoResolved)}.",
                new
                {
                    examScheduleId = contextSchedule?.Id,
                    subjectOfferingId = contextOffering?.Id,
                    autoResolved = payload.AutoResolved,
                    errorCount = revalidation.Errors.Count
                },
                severity: AuditSeverity.Warning,
                entityName: nameof(ExamSubjectResult),
                entityId: contextOffering?.Id.ToString(CultureInfo.InvariantCulture) ?? "auto",
                actorUserId: userContext.UserId);

            return FailedCommit("The database changed after validation. Review the errors and validate the workbook again.", revalidation.Errors);
        }

        var created = 0;
        var updated = 0;
        var unchanged = 0;
        var formsCreated = 0;
        var formsLinked = 0;
        var written = new Dictionary<ResultImportRowDto, (ExamSubjectResult Entity, bool WasUpdate)>();
        ExamResultImportBatch? batch = null;
        var batchReference = BuildBatchReference();

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // The exam forms planned during validation come first: the results
            // written below need the real ids of the forms they belong to.
            formsCreated = await CreatePlannedFormsAsync(
                revalidation.NewForms, payload.Rows, batchReference, cancellationToken);

            var scheduleIds = payload.Rows.Select(r => r.ExamScheduleId).Distinct().ToList();
            var offeringIds = payload.Rows.Select(r => r.SubjectOfferingId).Distinct().ToList();
            var registrationIds = payload.Rows.Select(r => r.ExamRegistrationId).Distinct().ToList();

            var schedules = await context.ExamSchedules
                .Include(es => es.SemesterInstance)
                .Where(es => scheduleIds.Contains(es.Id))
                .ToDictionaryAsync(es => es.Id, cancellationToken);

            var offerings = await context.SubjectOfferings
                .Include(so => so.SubjectCatalog)
                .Where(so => offeringIds.Contains(so.Id))
                .ToDictionaryAsync(so => so.Id, cancellationToken);

            var existingRows = await context.ExamSubjectResults
                .Where(esr => registrationIds.Contains(esr.ExamRegistrationId)
                           && offeringIds.Contains(esr.SubjectOfferingId)
                           && esr.IsActive)
                .ToListAsync(cancellationToken);

            var existingByKey = new Dictionary<(int RegistrationId, int ScheduleId, int OfferingId), ExamSubjectResult>();
            foreach (var existing in existingRows)
            {
                var key = (existing.ExamRegistrationId, existing.ExamScheduleId ?? 0, existing.SubjectOfferingId);
                if (existingByKey.ContainsKey(key))
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return FailedCommit("More than one result row already exists for one or more student/subject pairs. Resolve the duplicate data before importing.");
                }

                existingByKey[key] = existing;
            }

            var registrations = await context.ExamRegistrations
                .Where(er => registrationIds.Contains(er.Id))
                .ToDictionaryAsync(er => er.Id, cancellationToken);

            // Attach the student to every form that names none. A form that got a
            // student since validation keeps the one it has.
            foreach (var (formId, studentId) in revalidation.StudentLinks)
            {
                if (registrations.TryGetValue(formId, out var form) && !form.StudentRegistrationId.HasValue)
                {
                    form.StudentRegistrationId = studentId;
                    formsLinked++;
                }
            }

            var schemeIds = new Dictionary<int, int?>();

            foreach (var group in payload.Rows.GroupBy(r => (r.ExamScheduleId, r.SubjectOfferingId)))
            {
                var schedule = schedules[group.Key.ExamScheduleId]
                    ?? throw new InvalidOperationException($"Exam schedule {group.Key.ExamScheduleId} no longer exists.");
                var offering = offerings[group.Key.SubjectOfferingId]
                    ?? throw new InvalidOperationException($"Subject offering {group.Key.SubjectOfferingId} no longer exists.");

                if (!schemeIds.TryGetValue(schedule.Id, out var schemeId))
                {
                    schemeId = gradeCalculationService.ResolveSchemeForProgram(
                        schedule.ProgramId, schedule.SemesterInstance?.AcademicYearId)?.Id;
                    schemeIds[schedule.Id] = schemeId;
                }

                foreach (var row in group)
                {
                    var key = (row.ExamRegistrationId, schedule.Id, offering.Id);
                    var wasUpdate = false;

                    if (!existingByKey.TryGetValue(key, out var entity))
                    {
                        entity = new ExamSubjectResult
                        {
                            TenantId = schedule.TenantId,
                            ExamRegistrationId = row.ExamRegistrationId,
                            ExamTypeId = schedule.ExamTypeId,
                            SubjectOfferingId = offering.Id,
                            ExamScheduleId = schedule.Id,
                            GradingSchemeId = schemeId,
                            IsActive = true,
                            IsSubmitted = false
                        };
                        context.ExamSubjectResults.Add(entity);
                        existingByKey[key] = entity;
                        created++;
                    }
                    else if (!payload.AllowUpdate)
                    {
                        // Validation let this row through only because the stored
                        // result holds the same marks and grade. It is checked once
                        // more against the row read inside this transaction, and
                        // then left exactly as it is.
                        if (!row.AlreadyImported || !HoldsSameResult(entity, row))
                            throw new InvalidOperationException("A result already exists for this student and subject.");

                        unchanged++;
                        continue;
                    }
                    else
                    {
                        if (!entity.GradingSchemeId.HasValue)
                            entity.GradingSchemeId = schemeId;

                        entity.IsActive = true;
                        updated++;
                        wasUpdate = true;
                    }

                    if (registrations.TryGetValue(row.ExamRegistrationId, out var lockedForm) && lockedForm.IsResultConfirmed)
                        throw new InvalidOperationException(ResultConfirmationRules.LockedMessage);

                    entity.ObtainedMarksTheory = row.TheoryMarks;
                    entity.ObtainedMarksPractical = row.PracticalMarks;
                    entity.ObtainedMarksTheoryInternal = row.InternalMarks;
                    entity.TheoryMarkStatus = row.TheoryStatus;
                    entity.PracticalMarkStatus = row.PracticalStatus;
                    entity.InternalMarkStatus = row.InternalStatus;

                    gradeCalculationService.AssignGrades(entity, offering, entity.IsSupplementary);

                    // The validated workbook value is authoritative for the letter;
                    // the service above supplies the remaining derived fields.
                    entity.GradeLetter = row.GradeLetter;

                    if (!string.IsNullOrWhiteSpace(row.ResultStatus))
                        entity.Remarks = row.ResultStatus;

                    if (row.Sgpa.HasValue && registrations.TryGetValue(row.ExamRegistrationId, out var registration))
                        registration.Sgpa = row.Sgpa.Value.ToString(CultureInfo.InvariantCulture);

                    written[row] = (entity, wasUpdate);
                }
            }

            await context.SaveChangesAsync(cancellationToken);

            // Keep an immutable, per-workbook-row trail in its own table. The rows
            // written above stay in ExamSubjectResults, so export and marks entry
            // continue to read the live results unchanged.
            batch = new ExamResultImportBatch
            {
                TenantId = schedules.Values.Select(es => es.TenantId).Distinct().FirstOrDefault(),
                BatchReference = batchReference,
                FileName = payload.FileName,
                FileSizeBytes = payload.FileSizeBytes,
                AutoResolved = payload.AutoResolved,
                AllowUpdate = payload.AllowUpdate,
                ExamScheduleId = payload.AutoResolved ? null : payload.ExamScheduleId,
                SubjectOfferingId = payload.AutoResolved ? null : payload.SubjectOfferingId,
                CollegeId = payload.CollegeId,
                ExamScheduleName = payload.AutoResolved ? null : NullIfBlank(payload.ExamScheduleName),
                SubjectCode = payload.AutoResolved ? null : NullIfBlank(payload.SubjectCode),
                SubjectName = payload.AutoResolved ? null : NullIfBlank(payload.SubjectName),
                RowCount = written.Count,
                CreatedCount = created,
                UpdatedCount = updated,
                FormsCreatedCount = formsCreated,
                FormsLinkedCount = formsLinked,
                Status = "Completed",
                ImportedByUserId = userContext.UserId ?? string.Empty,
                ImportedAtUtc = DateTime.UtcNow
            };
            context.ExamResultImportBatches.Add(batch);
            await context.SaveChangesAsync(cancellationToken);

            var importRows = new List<ExamResultImportRow>(written.Count);
            foreach (var (row, entry) in written)
            {
                if (!schedules.TryGetValue(row.ExamScheduleId, out var rowSchedule))
                    continue;

                importRows.Add(new ExamResultImportRow
                {
                    TenantId = rowSchedule.TenantId,
                    ExamResultImportBatchId = batch.Id,
                    ExamSubjectResultId = entry.Entity.Id,
                    ExamRegistrationId = row.ExamRegistrationId,
                    StudentRegistrationId = row.StudentRegistrationId,
                    CreatedExamForm = row.CreatesExamForm,
                    ExamScheduleId = row.ExamScheduleId,
                    SubjectOfferingId = row.SubjectOfferingId,
                    ExamTypeId = rowSchedule.ExamTypeId,
                    RegistrationNo = NullIfBlank(row.RegistrationNo),
                    StudentName = NullIfBlank(row.FullName),
                    ExamRollNo = NullIfBlank(row.ExamRollNo),
                    SubjectCode = NullIfBlank(row.SubjectCode),
                    SubjectName = NullIfBlank(row.SubjectName),
                    TheoryMarks = row.TheoryMarks,
                    PracticalMarks = row.PracticalMarks,
                    InternalMarks = row.InternalMarks,
                    GradeLetter = NullIfBlank(row.GradeLetter),
                    GradePoint = row.GradePoint,
                    Sgpa = row.Sgpa,
                    ResultStatus = NullIfBlank(row.ResultStatus),
                    WasUpdate = entry.WasUpdate,
                    ExcelRow = row.ExcelRow
                });
            }

            context.ExamResultImportRows.AddRange(importRows);
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not UnauthorizedAccessException)
        {
            await transaction.RollbackAsync(cancellationToken);
            await auditLogWriter.LogAsync(
                ActivityTypes.ResultImportFailed,
                $"Result import failed for {ScopeLabel(contextSchedule, contextOffering, payload.AutoResolved)}.",
                new
                {
                    examScheduleId = contextSchedule?.Id,
                    subjectOfferingId = contextOffering?.Id,
                    autoResolved = payload.AutoResolved,
                    created,
                    updated,
                    unchanged,
                    error = ex.Message
                },
                severity: AuditSeverity.Error,
                entityName: nameof(ExamSubjectResult),
                entityId: contextOffering?.Id.ToString(CultureInfo.InvariantCulture) ?? "auto",
                actorUserId: userContext.UserId);

            return FailedCommit("The import failed and no changes were saved. " + ex.Message);
        }

        // Keep the payload so the same upload can be exported, but block replay.
        payload.Committed = true;
        payload.Valid = false;
        cache.Set(CacheKey(token), payload, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TokenLifetime
        });

        await auditLogWriter.LogAsync(
            ActivityTypes.ResultImportCompleted,
            $"Imported results for {ScopeLabel(contextSchedule, contextOffering, payload.AutoResolved)}: {created} created, {updated} updated, {unchanged} already stored and left unchanged, {formsCreated} exam form(s) created, {formsLinked} exam form(s) linked to their student.",
            new
            {
                examScheduleId = contextSchedule?.Id,
                subjectOfferingId = contextOffering?.Id,
                collegeId = payload.CollegeId,
                autoResolved = payload.AutoResolved,
                created,
                updated,
                unchanged,
                formsCreated,
                formsLinked,
                importBatchId = batch?.Id,
                batchReference = batch?.BatchReference
            },
            entityName: nameof(ExamResultImportBatch),
            entityId: batch?.Id.ToString(CultureInfo.InvariantCulture)
                ?? contextOffering?.Id.ToString(CultureInfo.InvariantCulture)
                ?? "auto",
            actorUserId: userContext.UserId);

        return new ResultImportCommitResultDto
        {
            Success = true,
            CreatedCount = created,
            UpdatedCount = updated,
            UnchangedCount = unchanged,
            FormsCreatedCount = formsCreated,
            FormsLinkedCount = formsLinked,
            ImportBatchId = batch?.Id,
            BatchReference = batch?.BatchReference,
            Message = $"Import complete: {created} created and {updated} updated result row(s)."
                + (unchanged > 0 ? $" {unchanged} row(s) were already stored with the same marks and grade and were left as they are." : "")
                + (formsCreated > 0 ? $" {formsCreated} exam form(s) were created with their student attached." : "")
                + (formsLinked > 0 ? $" {formsLinked} existing exam form(s) were linked to their student." : "")
        };
    }

    // ---------------------------------------------------------------------
    // Template / export / error report
    // ---------------------------------------------------------------------

    public async Task<byte[]> DownloadTemplateAsync(
        int? examScheduleId,
        int? subjectOfferingId,
        int? collegeId,
        CancellationToken cancellationToken = default)
    {
        EnsureCanImportResults();

        var hasSchedule = examScheduleId is > 0;
        var hasOffering = subjectOfferingId is > 0;
        if (hasSchedule != hasOffering)
            throw new ArgumentException("Select both an exam schedule and a subject offering, or neither.");

        List<ResultImportRowDto> rows = [];
        if (hasSchedule)
        {
            var effectiveCollege = GetEffectiveCollegeId(collegeId);
            var (schedule, offering) = await LoadContextAsync(
                examScheduleId!.Value, subjectOfferingId!.Value, effectiveCollege, cancellationToken);
            rows = await BuildDataRowsAsync(
                schedule, offering, effectiveCollege, includeWithoutResults: true, cancellationToken);
        }

        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add(TemplateSheetName);
        WriteWideHeaderRow(ws);
        var lastRow = WriteWideStudentRows(ws, rows);
        StyleWideDataRange(ws, lastRow);

        return SaveWorkbook(workbook);
    }

    public async Task<byte[]> ExportResultsAsync(
        int? examScheduleId,
        int? subjectOfferingId,
        int? collegeId,
        string? token,
        CancellationToken cancellationToken = default)
    {
        ExamSchedule? schedule = null;
        SubjectOffering? offering = null;
        TokenPayload? payload = null;
        List<ResultImportRowDto> rows;
        int? auditCollegeId = null;

        EnsureCanImportResults();

        if (!string.IsNullOrWhiteSpace(token))
        {
            if (!cache.TryGetValue<TokenPayload>(CacheKey(token), out payload) || payload == null)
                throw new KeyNotFoundException("The validation session has expired or is invalid.");

            if (!string.Equals(payload.UserId, userContext.UserId, StringComparison.Ordinal))
                throw new UnauthorizedAccessException("This validation session belongs to a different user.");

            rows = await BuildRowsForPayloadAsync(payload, cancellationToken);
            auditCollegeId = payload.CollegeId;
        }
        else
        {
            if (examScheduleId is not > 0 || subjectOfferingId is not > 0)
                throw new KeyNotFoundException("Select an exam schedule and subject, or validate an upload first.");

            auditCollegeId = GetEffectiveCollegeId(collegeId);
            (schedule, offering) = await LoadContextAsync(
                examScheduleId.Value, subjectOfferingId.Value, auditCollegeId.Value, cancellationToken);
            rows = await BuildDataRowsAsync(
                schedule, offering, auditCollegeId.Value, includeWithoutResults: false, cancellationToken);
        }

        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Results");

        WriteWideHeaderRow(ws);
        var lastRow = WriteWideStudentRows(ws, rows);
        StyleWideDataRange(ws, lastRow);

        await auditLogWriter.LogAsync(
            ActivityTypes.ResultExported,
            $"Exported results for {ScopeLabel(schedule, offering, payload?.AutoResolved ?? false)}.",
            new
            {
                examScheduleId = schedule?.Id,
                subjectOfferingId = offering?.Id,
                collegeId = auditCollegeId,
                fromValidationToken = payload != null,
                autoResolved = payload?.AutoResolved ?? false,
                rowCount = rows.Count
            },
            entityName: nameof(ExamSubjectResult),
            entityId: offering?.Id.ToString(CultureInfo.InvariantCulture) ?? "auto",
            actorUserId: userContext.UserId);

        return SaveWorkbook(workbook);
    }

    /// <summary>
    /// Rebuilds export rows for exactly the students/subjects of a previously
    /// validated upload, using the current persisted results.
    /// </summary>
    private async Task<List<ResultImportRowDto>> BuildRowsForPayloadAsync(
        TokenPayload payload,
        CancellationToken cancellationToken)
    {
        var rows = new List<ResultImportRowDto>();

        foreach (var group in payload.Rows.GroupBy(r => (r.ExamScheduleId, r.SubjectOfferingId)))
        {
            ExamSchedule schedule;
            SubjectOffering offering;
            try
            {
                (schedule, offering) = await LoadContextByIdsAsync(
                    group.Key.ExamScheduleId, group.Key.SubjectOfferingId, cancellationToken);
            }
            catch (KeyNotFoundException)
            {
                continue;
            }

            var registrationIds = group
                .Select(r => r.ExamRegistrationId)
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            if (registrationIds.Count == 0)
                continue;

            rows.AddRange(await BuildDataRowsAsync(
                schedule, offering, effectiveCollege: null, includeWithoutResults: false,
                cancellationToken, registrationFilter: registrationIds));
        }

        return rows
            .OrderBy(r => r.SubjectCode, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.ExamRollNo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.StudentAdmissionId)
            .ToList();
    }

    private async Task<(ExamSchedule Schedule, SubjectOffering Offering)> LoadContextByIdsAsync(
        int examScheduleId,
        int subjectOfferingId,
        CancellationToken cancellationToken)
    {
        var schedule = await context.ExamSchedules
            .AsNoTracking()
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(es => es.Program).ThenInclude(p => p!.Level)
            .Include(es => es.ExamType)
            .FirstOrDefaultAsync(es => es.Id == examScheduleId, cancellationToken)
            ?? throw new KeyNotFoundException("Exam schedule not found.");

        var offerings = await LoadOfferingsForScheduleAsync(schedule, cancellationToken);

        var offering = offerings.FirstOrDefault(so => so.Id == subjectOfferingId)
            ?? throw new KeyNotFoundException("Subject offering not found for the exam schedule.");

        return (schedule, offering);
    }

    public Task<byte[]> DownloadErrorReportAsync(string token, CancellationToken cancellationToken = default)
    {
        EnsureCanImportResults();

        if (string.IsNullOrWhiteSpace(token)
            || !cache.TryGetValue<TokenPayload>(CacheKey(token), out var payload)
            || payload == null)
        {
            throw new KeyNotFoundException("The validation session has expired or is invalid.");
        }

        if (!string.Equals(payload.UserId, userContext.UserId, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("This validation session belongs to a different user.");

        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add(ErrorReportSheetName);

        ws.Cell(1, 1).Value = "Stage";
        ws.Cell(1, 2).Value = "Excel Row";
        ws.Cell(1, 3).Value = "Column";
        ws.Cell(1, 4).Value = "Reason";
        ws.Cell(1, 5).Value = "Value";

        var headerRange = ws.Range(1, 1, 1, 5);
        headerRange.Style.Font.Bold = true;
        headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#1F2937");
        headerRange.Style.Font.FontColor = XLColor.White;

        var rowNumber = 2;
        foreach (var error in payload.Errors)
        {
            ws.Cell(rowNumber, 1).Value = error.Stage;
            ws.Cell(rowNumber, 2).Value = error.Row.HasValue ? error.Row.Value : "";
            ws.Cell(rowNumber, 3).Value = error.Column ?? "";
            ws.Cell(rowNumber, 4).Value = error.Message;
            ws.Cell(rowNumber, 5).Value = error.Value ?? "";
            rowNumber++;
        }

        ws.Column(1).Width = 12;
        ws.Column(2).Width = 12;
        ws.Column(3).Width = 22;
        ws.Column(4).Width = 90;
        ws.Column(5).Width = 24;
        ws.SheetView.FreezeRows(1);

        if (rowNumber > 2)
            ws.Range(1, 1, rowNumber - 1, 5).SetAutoFilter();

        return Task.FromResult(SaveWorkbook(workbook));
    }

    private async Task<List<ResultImportRowDto>> BuildDataRowsAsync(
        ExamSchedule schedule,
        SubjectOffering offering,
        int? effectiveCollege,
        bool includeWithoutResults,
        CancellationToken cancellationToken,
        IReadOnlyCollection<int>? registrationFilter = null)
    {
        var query = context.ExamRegistrations
            .AsNoTracking()
            .Include(er => er.SemesterEnrollment).ThenInclude(se => se!.StudentAdmission)
                .ThenInclude(sa => sa!.StudentRegistration)
            .Include(er => er.ApplicationVoucher).ThenInclude(av => av!.StudentRegistration)
            .Where(er => er.ExamScheduleId == schedule.Id
                      && er.IsActive
                      && er.Status != RegistrationStatus.Withheld
                      && er.Status != RegistrationStatus.Rejected);

        if (effectiveCollege.HasValue)
            query = query.Where(er => er.CollegeId == effectiveCollege.Value);

        if (registrationFilter is not null)
            query = query.Where(er => registrationFilter.Contains(er.Id));

        var registrations = await query
            .OrderBy(er => er.ExamRollNumber)
            .ThenBy(er => er.Id)
            .ToListAsync(cancellationToken);

        var registrationIds = registrations.Select(er => er.Id).ToList();
        var results = registrationIds.Count == 0
            ? []
            : await context.ExamSubjectResults
                .AsNoTracking()
                .Where(esr => esr.ExamScheduleId == schedule.Id
                           && esr.SubjectOfferingId == offering.Id
                           && registrationIds.Contains(esr.ExamRegistrationId)
                           && esr.IsActive)
                .ToListAsync(cancellationToken);

        var resultByRegistration = results
            .GroupBy(esr => esr.ExamRegistrationId)
            .ToDictionary(g => g.Key, g => g.First());

        var collegeCodes = await LoadCollegeCodesAsync(registrations.Select(er => er.CollegeId), cancellationToken);
        var genderNames = await LoadGenderNamesAsync(cancellationToken);

        var scheme = gradeCalculationService.ResolveSchemeForProgram(
            schedule.ProgramId, schedule.SemesterInstance?.AcademicYearId);

        var semesterNumber = schedule.SemesterInstance?.Semester?.Number ?? 0;
        var year = semesterNumber > 0 ? (semesterNumber + 1) / 2 : 0;
        var part = semesterNumber > 0 ? (semesterNumber % 2 == 0 ? 2 : 1) : 0;
        var subjectCatalog = offering.SubjectCatalog;

        var rows = new List<ResultImportRowDto>();
        foreach (var registration in registrations)
        {
            if (!includeWithoutResults && !resultByRegistration.ContainsKey(registration.Id))
                continue;

            resultByRegistration.TryGetValue(registration.Id, out var result);
            var admission = registration.SemesterEnrollment?.StudentAdmission;
            var studentRegistration = admission?.StudentRegistration
                                      ?? registration.ApplicationVoucher?.StudentRegistration;

            var gradePoint = result?.GradeLetter is { Length: > 0 } gradeLetter && scheme != null
                ? gradeCalculationService.GetGradePointValue(gradeLetter, scheme)
                : null;

            rows.Add(new ResultImportRowDto
            {
                ExcelRow = 0,
                RegistrationNo = studentRegistration?.RegistrationNumber ?? "",
                StudentAdmissionId = admission?.Id
                                     ?? registration.ApplicationVoucher?.StudentRegistration?.StudentAdmissionId
                                     ?? 0,
                FullName = admission != null
                    ? admission.FirstName.GetFullName(admission.MiddleName, admission.LastName)
                    : registration.ApplicationVoucher?.StudentName ?? "",
                AcademicYearId = registration.AcademicYearId,
                Year = year,
                Part = part,
                ExamTypeId = schedule.ExamTypeId,
                SubjectCode = subjectCatalog?.SubjectCode ?? "",
                SubjectName = subjectCatalog?.SubjectName ?? "",
                CreditHour = subjectCatalog?.CreditHours ?? 0,
                TheoryFullMark = offering.TheoryFullMarks,
                PracticalFullMark = offering.PracticalFullMarks,
                InternalFullMark = offering.InternalTheoryFullMarks,
                TheoryPassMark = offering.TheoryPassMarks,
                PracticalPassMark = offering.PracticalPassMarks,
                InternalPassMark = offering.InternalTheoryPassMarks,
                TheoryMarks = result?.ObtainedMarksTheory,
                PracticalMarks = result?.ObtainedMarksPractical,
                InternalMarks = result?.ObtainedMarksTheoryInternal,
                GradeLetter = result?.GradeLetter ?? "",
                GradePoint = gradePoint,
                Sgpa = ParseDecimal(registration.Sgpa),
                ResultStatus = result?.Remarks,
                ExamRollNo = registration.ExamRollNumber ?? registration.SymbolNumber,
                ExamRollNoCoding = registration.ExamRollNumberCoding,
                CollegeId = registration.CollegeId,
                CollegeCode = collegeCodes.GetValueOrDefault(registration.CollegeId),
                Gender = GenderNameOf(studentRegistration?.GenderId, genderNames)
                         ?? GenderNameOf(admission?.GenderId, genderNames),
                ProgramId = schedule.ProgramId,
                LevelId = schedule.LevelId ?? schedule.Program?.LevelId,
                ExamRegistrationId = registration.Id,
                ExamScheduleId = schedule.Id,
                SubjectOfferingId = offering.Id,
                ExistingResult = result != null
            });
        }

        return rows;
    }

    /// <summary>
    /// College codes by college id, for the wide layout's <c>Code</c> column.
    /// Read past the college filter: the caller has already scoped the forms
    /// these colleges come from, and a college the faculty is not linked to
    /// still has a code.
    /// </summary>
    private async Task<Dictionary<int, string>> LoadCollegeCodesAsync(
        IEnumerable<int> collegeIds,
        CancellationToken cancellationToken)
    {
        var ids = collegeIds.Distinct().ToList();
        if (ids.Count == 0)
            return [];

        return await context.Colleges
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => ids.Contains(c.Id) && c.Code != "")
            .ToDictionaryAsync(c => c.Id, c => c.Code.Trim(), cancellationToken);
    }

    /// <summary>Gender names by id (a handful of rows), for the wide layout's <c>Gender</c> column.</summary>
    private Task<Dictionary<int, string>> LoadGenderNamesAsync(CancellationToken cancellationToken) =>
        context.Genders
            .AsNoTracking()
            .ToDictionaryAsync(g => g.Id, g => g.GenderName, cancellationToken);

    private static string? GenderNameOf(int? genderId, IReadOnlyDictionary<int, string> genderNames) =>
        genderId is > 0 && genderNames.TryGetValue(genderId.Value, out var name)
            ? NullIfBlank(name)
            : null;

    // ---------------------------------------------------------------------
    // Workbook parsing
    // ---------------------------------------------------------------------

    private static int ParseExamType(string type)
    {
        if (string.IsNullOrWhiteSpace(type)) return 0;
        if (int.TryParse(type.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) return id;
        return type.Trim().ToLowerInvariant() switch
        {
            "regular" => 1,
            "partial" => 2,
            "supplementary" => 3,
            "chance" => 4,
            "special chance" => 5,
            "specialchance" => 5,
            _ => 0
        };
    }

    private static async Task ParseWorkbookAsync(
        XLWorkbook workbook,
        ResultImportValidationResultDto result,
        Func<ResultImportProgressDto, Task>? onProgress)
    {
        if (workbook.Worksheets.Count != 1)
        {
            AddError(result, null, null,
                $"The workbook must contain exactly one worksheet. Found {workbook.Worksheets.Count}.",
                ResultImportStages.Columns);
            return;
        }

        var worksheet = workbook.Worksheet(1);
        var lastColumn = worksheet.LastColumnUsed()?.ColumnNumber() ?? 0;
        var lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 0;

        if (lastColumn == 0 || lastRow == 0)
        {
            AddError(result, null, null, "The workbook is empty.", ResultImportStages.Columns);
            return;
        }

        var rawHeaders = new Dictionary<int, string>(capacity: lastColumn);
        for (var column = 1; column <= lastColumn; column++)
        {
            var raw = worksheet.Cell(1, column).GetString().Trim();
            if (raw.Length == 0) continue;
            rawHeaders[column] = raw;
        }

        var isWide = rawHeaders.Values.Any(v =>
            string.Equals(NormalizeHeader(v), "SUB1", StringComparison.OrdinalIgnoreCase))
            && rawHeaders.Values.Any(v =>
                string.Equals(NormalizeHeader(v), "RegistrationNo", StringComparison.OrdinalIgnoreCase));

        var requiredSet = isWide ? ResultImportWideHeaders.Required : ResultImportHeaders.All;
        var acceptedSet = isWide ? ResultImportWideHeaders.All : ResultImportHeaders.All;

        var headerColumns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (column, raw) in rawHeaders)
        {
            var normalized = NormalizeHeader(raw);
            var canonical = acceptedSet
                .FirstOrDefault(h => string.Equals(NormalizeHeader(h), normalized, StringComparison.OrdinalIgnoreCase));

            if (canonical == null)
            {
                AddError(result, 1, raw, $"Unexpected column '{raw}'.", ResultImportStages.Columns);
                continue;
            }

            if (!headerColumns.TryAdd(canonical, column))
                AddError(result, 1, canonical, $"Duplicate column '{canonical}'.", ResultImportStages.Columns);
        }

        foreach (var header in requiredSet)
        {
            if (!headerColumns.ContainsKey(header))
                AddError(result, 1, header, $"Required column '{header}' is missing.", ResultImportStages.Columns);
        }

        if (result.Errors.Count > 0)
        {
            await ReportProgressAsync(onProgress, ResultImportStages.Columns, 20,
                "The column layout needs attention.");
            return;
        }

        var layoutName = isWide ? "wide per-student" : "long per-subject";
        await ReportProgressAsync(onProgress, ResultImportStages.Columns, 20,
            $"All {requiredSet.Length} columns found ({layoutName} layout). Checking rows.");

        if (isWide)
        {
            await ParseWideWorkbookAsync(worksheet, headerColumns, result, onProgress, lastRow);
        }
        else
        {
            var dataRowCount = Math.Max(1, lastRow - 1);
            for (var rowNumber = 2; rowNumber <= lastRow; rowNumber++)
            {
                if (IsBlankRow(worksheet, rowNumber, headerColumns))
                    continue;

                result.Rows.Add(ParseRow(worksheet, rowNumber, headerColumns, result));

                if ((rowNumber - 1) % 50 == 0 || rowNumber == lastRow)
                {
                    var percent = 25 + (int)(30.0 * (rowNumber - 1) / dataRowCount);
                    await ReportProgressAsync(onProgress, ResultImportStages.Rows, percent,
                        $"Checking row {rowNumber} of {lastRow}.");
                }
            }

            if (result.Rows.Count == 0)
            {
                AddError(result, null, null, "The worksheet contains no data rows.", ResultImportStages.Rows);
                return;
            }

            await ReportProgressAsync(onProgress, ResultImportStages.Rows, 55,
                $"{result.Rows.Count} data row(s) checked.");
        }
    }

    private static async Task ParseWideWorkbookAsync(
        IXLWorksheet worksheet,
        IReadOnlyDictionary<string, int> headers,
        ResultImportValidationResultDto result,
        Func<ResultImportProgressDto, Task>? onProgress,
        int lastRow)
    {
        var dataRowCount = Math.Max(1, lastRow - 1);
        for (var rowNumber = 2; rowNumber <= lastRow; rowNumber++)
        {
            if (IsWideBlankRow(worksheet, rowNumber, headers))
                continue;

            var blockErrors = new List<ResultImportRowErrorDto>();
            var created = ParseWideStudentRow(worksheet, rowNumber, headers, blockErrors);
            result.Rows.AddRange(created);
            result.Errors.AddRange(blockErrors);

            if ((rowNumber - 1) % 50 == 0 || rowNumber == lastRow)
            {
                var percent = 25 + (int)(30.0 * (rowNumber - 1) / dataRowCount);
                await ReportProgressAsync(onProgress, ResultImportStages.Rows, percent,
                    $"Checking row {rowNumber} of {lastRow}.");
            }
        }

        if (result.Rows.Count == 0)
        {
            AddError(result, null, null, "The worksheet contains no data rows.", ResultImportStages.Rows);
            return;
        }

        await ReportProgressAsync(onProgress, ResultImportStages.Rows, 55,
            $"{result.Rows.Count} data row(s) checked.");
    }

    private static bool IsWideBlankRow(IXLWorksheet worksheet, int rowNumber, IReadOnlyDictionary<string, int> headers)
    {
        var reg = worksheet.Cell(rowNumber, headers["Registration No"]).GetString().Trim();
        var sub1 = worksheet.Cell(rowNumber, headers["SUB1"]).GetString().Trim();
        return reg.Length == 0 && sub1.Length == 0;
    }

    private static List<ResultImportRowDto> ParseWideStudentRow(
        IXLWorksheet worksheet,
        int rowNumber,
        IReadOnlyDictionary<string, int> headers,
        List<ResultImportRowErrorDto> errors)
    {
        var created = new List<ResultImportRowDto>();

        var registrationNo = ReadText(worksheet, rowNumber, headers, "Registration No", rowNumber, errors);
        var fullName = ReadText(worksheet, rowNumber, headers, "Student Name", rowNumber, errors);
        var examRollNo = ReadText(worksheet, rowNumber, headers, "Exam Roll No", rowNumber, errors);
        var type = ReadText(worksheet, rowNumber, headers, "Type", rowNumber, errors);
        var code = ReadText(worksheet, rowNumber, headers, "Code", rowNumber, errors);

        var studentAdmissionId = ReadInt(worksheet, rowNumber, headers, "Student Admission ID", rowNumber, errors, allowZero: true) ?? 0;
        var academicYearId = ReadInt(worksheet, rowNumber, headers, "Academic Year ID", rowNumber, errors);
        var year = ReadYearOrPart(worksheet, rowNumber, headers, "Year", rowNumber, errors) ?? 0;
        var part = ReadYearOrPart(worksheet, rowNumber, headers, "Part", rowNumber, errors) ?? 0;
        var collegeId = ReadInt(worksheet, rowNumber, headers, "College ID", rowNumber, errors);
        var programId = ReadInt(worksheet, rowNumber, headers, "Program ID", rowNumber, errors);
        var levelId = ReadInt(worksheet, rowNumber, headers, "Level ID", rowNumber, errors);

        if (registrationNo.Length > 50)
            AddRowError(errors, rowNumber, "Registration No", "Registration number cannot exceed 50 characters.");
        if (fullName.Length > 255)
            AddRowError(errors, rowNumber, "Student Name", "Student name cannot exceed 255 characters.");
        if (examRollNo.Length > 20)
            AddRowError(errors, rowNumber, "Exam Roll No", "Exam roll number cannot exceed 20 characters.");

        if (registrationNo.Length == 0 && NormalizeRoll(examRollNo) == null)
            AddRowError(errors, rowNumber, "Exam Roll No",
                "Provide Registration No or Exam Roll No so the row can be matched to a student.");

        // Validate the sheet-level total against the subject totals.
        // The legacy Total column is an aggregate that is often stale or rounded
        // (the sample carries 436 where the subject totals add up to 435), so it
        // is only checked for being numeric. Per-subject Tn values are the
        // authoritative data and are reconciled with their components below.
        ReadFloat(worksheet, rowNumber, headers, "Total", rowNumber, errors);

        var hasAnyBlock = false;
        for (var n = 1; n <= 12; n++)
        {
            var subjectCode = ReadText(worksheet, rowNumber, headers, $"SUB{n}", rowNumber, errors);
            if (subjectCode.Length == 0)
                continue;

            hasAnyBlock = true;

            var pr = ReadMark(worksheet, rowNumber, headers, $"PR{n}", rowNumber, errors, out var prStatus);
            var ir = ReadMark(worksheet, rowNumber, headers, $"IR{n}", rowNumber, errors, out var irStatus);
            var th = ReadMark(worksheet, rowNumber, headers, $"TH{n}", rowNumber, errors, out var thStatus);
            var total = ReadFloat(worksheet, rowNumber, headers, $"T{n}", rowNumber, errors);
            var grade = ReadText(worksheet, rowNumber, headers, $"G{n}", rowNumber, errors);

            var em = n >= 11 ? ReadFloat(worksheet, rowNumber, headers, $"EM{n}", rowNumber, errors) : null;
            var diff = n >= 11 ? ReadFloat(worksheet, rowNumber, headers, $"Diff{n}", rowNumber, errors) : null;
            var id = n >= 11 ? ReadText(worksheet, rowNumber, headers, $"ID{n}", rowNumber, errors) : string.Empty;

            if (grade.Length == 0)
                AddRowError(errors, rowNumber, $"G{n}", "Grade letter is required.", grade);

            // Total should reconcile with the components.
            var componentSum = (pr ?? 0f) + (ir ?? 0f) + (th ?? 0f);
            if (total.HasValue && Math.Abs(total.Value - componentSum) > 0.001f)
                AddRowError(errors, rowNumber, $"T{n}",
                    $"Total T{n} ({total.Value}) does not match PR{n} + IR{n} + TH{n} ({componentSum}).");

            // Surface unsupported extra columns instead of silently dropping them.
            if (em.HasValue || (diff.HasValue) || !string.IsNullOrWhiteSpace(id))
            {
                var parts = new List<string>();
                if (em.HasValue) parts.Add($"EM{n}={em.Value}");
                if (diff.HasValue) parts.Add($"Diff{n}={diff.Value}");
                if (!string.IsNullOrWhiteSpace(id)) parts.Add($"ID{n}={id}");
                AddRowError(errors, rowNumber, $"EM{n}",
                    $"Extra columns are not yet supported by the importer: {string.Join(", ", parts)}.");
            }

            var row = new ResultImportRowDto
            {
                ExcelRow = rowNumber,
                RegistrationNo = registrationNo,
                FullName = fullName,
                ExamRollNo = examRollNo,
                SubjectCode = subjectCode,
                TheoryMarks = th,
                PracticalMarks = pr,
                InternalMarks = ir,
                TheoryStatus = thStatus,
                PracticalStatus = prStatus,
                InternalStatus = irStatus,
                GradeLetter = string.IsNullOrWhiteSpace(grade) ? string.Empty : grade.Trim().ToUpperInvariant(),
                StudentAdmissionId = studentAdmissionId,
                AcademicYearId = academicYearId,
                Year = year,
                Part = part,
                ExamTypeId = ParseExamType(type),
                IsWide = true,
                CollegeCode = NullIfBlank(code),
                CreditHour = 0,
                SubjectName = string.Empty,
                CollegeId = collegeId,
                ProgramId = programId,
                LevelId = levelId,
            };

            created.Add(row);
        }

        if (!hasAnyBlock)
            AddRowError(errors, rowNumber, "SUB1", "The row has no subject blocks.");

        created = MergeRepeatedSubjectBlocks(created);

        foreach (var error in errors)
            error.Stage = ResultImportStages.Rows;

        return created;
    }

    /// <summary>
    /// Collapses repeated subject blocks in one wide student row (for example
    /// SUB1 and SUB2 both holding SH1102) into a single result row. Later
    /// non-empty component and grade values win, so the extra block can
    /// complete or correct a subject that was split across columns. The first
    /// block keeps its original position in the row.
    /// </summary>
    private static List<ResultImportRowDto> MergeRepeatedSubjectBlocks(List<ResultImportRowDto> blocks)
    {
        var merged = new List<ResultImportRowDto>(blocks.Count);
        var bySubject = new Dictionary<string, ResultImportRowDto>(StringComparer.OrdinalIgnoreCase);

        foreach (var block in blocks)
        {
            var code = block.SubjectCode?.Trim() ?? string.Empty;
            if (code.Length == 0 || !bySubject.TryGetValue(code, out var existing))
            {
                if (code.Length > 0)
                    bySubject[code] = block;

                merged.Add(block);
                continue;
            }

            existing.TheoryMarks = block.TheoryMarks ?? existing.TheoryMarks;
            existing.PracticalMarks = block.PracticalMarks ?? existing.PracticalMarks;
            existing.InternalMarks = block.InternalMarks ?? existing.InternalMarks;
            if (block.TheoryStatus != MarkStatus.Normal) existing.TheoryStatus = block.TheoryStatus;
            if (block.PracticalStatus != MarkStatus.Normal) existing.PracticalStatus = block.PracticalStatus;
            if (block.InternalStatus != MarkStatus.Normal) existing.InternalStatus = block.InternalStatus;

            if (!string.IsNullOrWhiteSpace(block.GradeLetter))
                existing.GradeLetter = block.GradeLetter;

            existing.MergedDuplicateBlocks = true;
        }

        return merged;
    }

    private static bool IsBlankRow(IXLWorksheet worksheet, int rowNumber, IReadOnlyDictionary<string, int> headers)
    {
        foreach (var column in headers.Values)
        {
            if (!string.IsNullOrWhiteSpace(worksheet.Cell(rowNumber, column).GetString()))
                return false;
        }

        return true;
    }

    private static ResultImportRowDto ParseRow(
        IXLWorksheet worksheet,
        int rowNumber,
        IReadOnlyDictionary<string, int> headers,
        ResultImportValidationResultDto result)
    {
        var errors = new List<ResultImportRowErrorDto>();
        var row = new ResultImportRowDto { ExcelRow = rowNumber };

        row.RegistrationNo = ReadText(worksheet, rowNumber, headers, ResultImportHeaders.RegistrationNo, rowNumber, errors);
        row.StudentAdmissionId = ReadInt(worksheet, rowNumber, headers, ResultImportHeaders.StudentAdmissionID, rowNumber, errors, allowZero: true) ?? 0;
        row.FullName = ReadText(worksheet, rowNumber, headers, ResultImportHeaders.FullName, rowNumber, errors);
        row.AcademicYearId = ReadInt(worksheet, rowNumber, headers, ResultImportHeaders.AcademicYearID, rowNumber, errors);
        row.Year = ReadYearOrPart(worksheet, rowNumber, headers, ResultImportHeaders.Year, rowNumber, errors) ?? 0;
        row.Part = ReadYearOrPart(worksheet, rowNumber, headers, ResultImportHeaders.Part, rowNumber, errors) ?? 0;
        row.ExamTypeId = ReadInt(worksheet, rowNumber, headers, ResultImportHeaders.ExamTypeID, rowNumber, errors);
        row.SubjectCode = ReadText(worksheet, rowNumber, headers, ResultImportHeaders.SubjectCode, rowNumber, errors, required: true);
        row.SubjectName = ReadText(worksheet, rowNumber, headers, ResultImportHeaders.SubjectName, rowNumber, errors, required: true);
        row.CreditHour = ReadInt(worksheet, rowNumber, headers, ResultImportHeaders.CreditHour, rowNumber, errors) ?? 0;
        row.TheoryFullMark = ReadFloat(worksheet, rowNumber, headers, ResultImportHeaders.TheoryFullMark, rowNumber, errors);
        row.PracticalFullMark = ReadFloat(worksheet, rowNumber, headers, ResultImportHeaders.PracticalFullMark, rowNumber, errors);
        row.InternalFullMark = ReadFloat(worksheet, rowNumber, headers, ResultImportHeaders.InternalFullMark, rowNumber, errors);
        row.TheoryPassMark = ReadFloat(worksheet, rowNumber, headers, ResultImportHeaders.TheoryPassMark, rowNumber, errors);
        row.PracticalPassMark = ReadFloat(worksheet, rowNumber, headers, ResultImportHeaders.PracticalPassMark, rowNumber, errors);
        row.InternalPassMark = ReadFloat(worksheet, rowNumber, headers, ResultImportHeaders.InternalPassMark, rowNumber, errors);
        row.TheoryMarks = ReadMark(worksheet, rowNumber, headers, ResultImportHeaders.TheoryMarks, rowNumber, errors, out var theoryStatus);
        row.PracticalMarks = ReadMark(worksheet, rowNumber, headers, ResultImportHeaders.PracticalMarks, rowNumber, errors, out var practicalStatus);
        row.InternalMarks = ReadMark(worksheet, rowNumber, headers, ResultImportHeaders.InternalMarks, rowNumber, errors, out var internalStatus);
        row.TheoryStatus = theoryStatus;
        row.PracticalStatus = practicalStatus;
        row.InternalStatus = internalStatus;
        row.GradeLetter = ReadText(worksheet, rowNumber, headers, ResultImportHeaders.GradeLetter, rowNumber, errors, required: true)
            .Trim().ToUpperInvariant();
        row.GradePoint = ReadDecimal(worksheet, rowNumber, headers, ResultImportHeaders.GradePoint, rowNumber, errors, required: true);
        row.Sgpa = ReadDecimal(worksheet, rowNumber, headers, ResultImportHeaders.Sgpa, rowNumber, errors);
        row.ResultStatus = ReadText(worksheet, rowNumber, headers, ResultImportHeaders.ResultStatus, rowNumber, errors);
        row.ExamRollNo = ReadText(worksheet, rowNumber, headers, ResultImportHeaders.ExamRollNo, rowNumber, errors);
        row.ExamRollNoCoding = ReadLong(worksheet, rowNumber, headers, ResultImportHeaders.ExamRollNoCoding, rowNumber, errors);
        row.CollegeId = ReadInt(worksheet, rowNumber, headers, ResultImportHeaders.CollegeID, rowNumber, errors);
        row.ProgramId = ReadInt(worksheet, rowNumber, headers, ResultImportHeaders.ProgramID, rowNumber, errors);
        row.LevelId = ReadInt(worksheet, rowNumber, headers, ResultImportHeaders.LevelID, rowNumber, errors);

        if (row.RegistrationNo.Length > 50)
            AddRowError(errors, rowNumber, ResultImportHeaders.RegistrationNo, "Registration number cannot exceed 50 characters.");
        if (row.FullName.Length > 255)
            AddRowError(errors, rowNumber, ResultImportHeaders.FullName, "Full name cannot exceed 255 characters.");
        if (row.ExamRollNo is { Length: > 20 })
            AddRowError(errors, rowNumber, ResultImportHeaders.ExamRollNo, "Exam roll number cannot exceed 20 characters.");

        if (row.Sgpa.HasValue && (row.Sgpa.Value < 0 || row.Sgpa.Value > 4.0m))
            AddRowError(errors, rowNumber, ResultImportHeaders.Sgpa, "SGPA must be between 0 and 4.");

        if (row.ExamRollNoCoding.HasValue && row.ExamRollNoCoding.Value < 0)
            AddRowError(errors, rowNumber, ResultImportHeaders.ExamRollNoCoding, "Exam roll number coding cannot be negative.");

        if (!string.IsNullOrWhiteSpace(row.ResultStatus) && !AllowedResultStatuses.Contains(row.ResultStatus))
            AddRowError(errors, rowNumber, ResultImportHeaders.ResultStatus,
                $"Result status must be one of: {string.Join(", ", AllowedResultStatuses)}.");

        if (row.StudentAdmissionId < 1 && NormalizeRoll(row.ExamRollNo) == null)
            AddRowError(errors, rowNumber, ResultImportHeaders.ExamRollNo,
                "Provide StudentAdmissionID or ExamRollNo so the row can be matched to a student.");

        foreach (var error in errors)
            error.Stage = ResultImportStages.Rows;

        result.Errors.AddRange(errors);
        return row;
    }

    private static string ReadText(
        IXLWorksheet worksheet,
        int rowNumber,
        IReadOnlyDictionary<string, int> headers,
        string header,
        int excelRow,
        List<ResultImportRowErrorDto> errors,
        bool required = false)
    {
        var cell = GetCell(worksheet, rowNumber, headers, header, excelRow, errors);
        if (cell == null) return "";

        var value = cell.GetString().Trim();
        if (required && value.Length == 0)
            AddRowError(errors, excelRow, header, "A value is required.");

        return value;
    }

    private static int? ReadInt(
        IXLWorksheet worksheet,
        int rowNumber,
        IReadOnlyDictionary<string, int> headers,
        string header,
        int excelRow,
        List<ResultImportRowErrorDto> errors,
        bool required = false,
        bool allowZero = false)
    {
        var raw = ReadText(worksheet, rowNumber, headers, header, excelRow, errors, required);
        if (raw.Length == 0) return null;

        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            AddRowError(errors, excelRow, header, "Must be a whole number.", raw);
            return null;
        }

        if (value < 0 || (!allowZero && value < 1))
            AddRowError(errors, excelRow, header,
                allowZero ? "Must be zero or a positive whole number." : "Must be a positive whole number.",
                raw);

        return value;
    }

    private static long? ReadLong(
        IXLWorksheet worksheet,
        int rowNumber,
        IReadOnlyDictionary<string, int> headers,
        string header,
        int excelRow,
        List<ResultImportRowErrorDto> errors)
    {
        var raw = ReadText(worksheet, rowNumber, headers, header, excelRow, errors);
        if (raw.Length == 0) return null;

        if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            AddRowError(errors, excelRow, header, "Must be a whole number.", raw);
            return null;
        }

        return value;
    }

    private static float? ReadFloat(
        IXLWorksheet worksheet,
        int rowNumber,
        IReadOnlyDictionary<string, int> headers,
        string header,
        int excelRow,
        List<ResultImportRowErrorDto> errors)
    {
        var raw = ReadText(worksheet, rowNumber, headers, header, excelRow, errors);
        if (raw.Length == 0) return null;

        if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || float.IsNaN(value) || float.IsInfinity(value))
        {
            AddRowError(errors, excelRow, header, "Must be a number in invariant format (for example 42 or 42.5).", raw);
            return null;
        }

        if (value < 0)
            AddRowError(errors, excelRow, header, "Cannot be negative.", raw);

        return value;
    }

    /// <summary>
    /// A mark cell: a number, or one of the FWUEMIS tokens Abs, Exp, NQ or WH (in any
    /// case, and the short forms ab and ex). A token leaves the mark null and sets
    /// <paramref name="status"/>; anything else is read as <see cref="ReadFloat"/> does.
    /// </summary>
    private static float? ReadMark(
        IXLWorksheet worksheet,
        int rowNumber,
        IReadOnlyDictionary<string, int> headers,
        string header,
        int excelRow,
        List<ResultImportRowErrorDto> errors,
        out MarkStatus status)
    {
        status = MarkStatus.Normal;

        var raw = ReadText(worksheet, rowNumber, headers, header, excelRow, errors);
        if (raw.Length == 0) return null;

        if (MarkStatusRules.TryParse(raw, out var parsed) && parsed != MarkStatus.Normal)
        {
            status = parsed;
            return null;
        }

        return ReadFloat(worksheet, rowNumber, headers, header, excelRow, errors);
    }

    private static decimal? ReadDecimal(
        IXLWorksheet worksheet,
        int rowNumber,
        IReadOnlyDictionary<string, int> headers,
        string header,
        int excelRow,
        List<ResultImportRowErrorDto> errors,
        bool required = false)
    {
        var raw = ReadText(worksheet, rowNumber, headers, header, excelRow, errors, required);
        if (raw.Length == 0) return null;

        if (!decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            AddRowError(errors, excelRow, header, "Must be a number in invariant format (for example 3.5).", raw);
            return null;
        }

        if (value < 0)
            AddRowError(errors, excelRow, header, "Cannot be negative.", raw);

        return value;
    }

    private static int? ReadYearOrPart(
        IXLWorksheet worksheet,
        int rowNumber,
        IReadOnlyDictionary<string, int> headers,
        string header,
        int excelRow,
        List<ResultImportRowErrorDto> errors)
    {
        var raw = ReadText(worksheet, rowNumber, headers, header, excelRow, errors, required: true);
        if (raw.Length == 0) return null;

        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric)
            && numeric is >= 1 and <= 10)
        {
            return numeric;
        }

        var roman = raw.Trim().ToUpperInvariant() switch
        {
            "I" => 1,
            "II" => 2,
            "III" => 3,
            "IV" => 4,
            "V" => 5,
            "VI" => 6,
            "VII" => 7,
            "VIII" => 8,
            "IX" => 9,
            "X" => 10,
            _ => 0
        };

        if (roman > 0) return roman;

        AddRowError(errors, excelRow, header, "Must be a number from 1 to 10 (or a roman numeral I to X).", raw);
        return null;
    }

    private static IXLCell? GetCell(
        IXLWorksheet worksheet,
        int rowNumber,
        IReadOnlyDictionary<string, int> headers,
        string header,
        int excelRow,
        List<ResultImportRowErrorDto> errors)
    {
        if (!headers.TryGetValue(header, out var column))
            return null;

        var cell = worksheet.Cell(rowNumber, column);
        if (cell.HasFormula)
        {
            AddRowError(errors, excelRow, header, "Formulas are not allowed.");
            return null;
        }

        if (cell.DataType == XLDataType.Error)
        {
            AddRowError(errors, excelRow, header, "Excel error values are not allowed.");
            return null;
        }

        if (cell.DataType == XLDataType.DateTime)
        {
            AddRowError(errors, excelRow, header, "Date/time values are not supported.");
            return null;
        }

        return cell;
    }

    // ---------------------------------------------------------------------
    // Workbook writing
    // ---------------------------------------------------------------------

    // ---------------------------------------------------------------------
    // Wide per-student template / export writer
    // ---------------------------------------------------------------------

    private const int WideSubjectBlockCount = 12;

    private static void WriteWideHeaderRow(IXLWorksheet worksheet)
    {
        var headers = ResultImportWideHeaders.Required;
        for (var column = 1; column <= headers.Length; column++)
            worksheet.Cell(1, column).Value = headers[column - 1];

        var range = worksheet.Range(1, 1, 1, headers.Length);
        range.Style.Font.Bold = true;
        range.Style.Fill.BackgroundColor = XLColor.FromHtml("#1F2937");
        range.Style.Font.FontColor = XLColor.White;
        range.Style.Alignment.WrapText = true;
        range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;

        worksheet.SheetView.FreezeRows(1);
        worksheet.SheetView.FreezeColumns(6);
    }

    /// <summary>
    /// Writes one row per student, expanding each subject result into a
    /// <c>SUBn</c> block. Returns the last row number written.
    /// </summary>
    private static int WriteWideStudentRows(IXLWorksheet worksheet, IReadOnlyList<ResultImportRowDto> rows)
    {
        var students = rows
            .GroupBy(WideStudentKey)
            .Select(group => group.ToList())
            .OrderBy(group => group[0].RegistrationNo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group[0].ExamRollNo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group[0].FullName, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var first = group[0];
                var subjects = group
                    .OrderBy(row => row.SubjectCode, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(row => row.SubjectName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(row => row.SubjectOfferingId)
                    .Select(row => new WideSubject(
                        row.SubjectCode, row.PracticalMarks, row.InternalMarks, row.TheoryMarks, row.GradeLetter,
                        row.PracticalStatus, row.InternalStatus, row.TheoryStatus))
                    .ToList();

                return new WideStudent(
                    first.CollegeCode,
                    first.RegistrationNo,
                    first.FullName,
                    first.ExamTypeId,
                    first.ExamRollNo,
                    first.Sgpa,
                    first.ResultStatus,
                    first.Gender,
                    subjects);
            });

        return WriteWideStudents(worksheet, students);
    }

    /// <summary>
    /// One student row of the wide layout, its subjects already in block order.
    /// <paramref name="CollegeCode"/> fills the <c>Code</c> column.
    /// </summary>
    private sealed record WideStudent(
        string? CollegeCode,
        string RegistrationNo,
        string FullName,
        int? ExamTypeId,
        string? ExamRollNo,
        decimal? Sgpa,
        string? Remark,
        string? Gender,
        IReadOnlyList<WideSubject> Subjects);

    /// <summary>
    /// One <c>SUBn</c> block. A null mark has not been entered and stays a blank cell,
    /// unless its status says why (absent, expelled, not qualified, withheld): then the
    /// cell holds the FWUEMIS token (Abs, Exp, NQ, WH).
    /// </summary>
    private sealed record WideSubject(
        string SubjectCode,
        float? Practical,
        float? Internal,
        float? Theory,
        string? Grade,
        MarkStatus PracticalStatus = MarkStatus.Normal,
        MarkStatus InternalStatus = MarkStatus.Normal,
        MarkStatus TheoryStatus = MarkStatus.Normal);

    /// <summary>
    /// Writes the students in the order given, one row each (a student with more
    /// than 12 subjects continues on the next row; one with none still gets a row).
    /// Returns the last row number written.
    /// </summary>
    private static int WriteWideStudents(IXLWorksheet worksheet, IEnumerable<WideStudent> students)
    {
        var headers = ResultImportWideHeaders.Required;
        var columns = headers
            .Select((header, index) => (header, column: index + 1))
            .ToDictionary(entry => entry.header, entry => entry.column, StringComparer.OrdinalIgnoreCase);

        void SetText(int excelRow, string header, string? value)
        {
            if (!columns.TryGetValue(header, out var column)) return;
            var cell = worksheet.Cell(excelRow, column);
            cell.Style.NumberFormat.Format = "@";
            cell.Value = value ?? "";
        }

        void SetNumber(int excelRow, string header, double? value)
        {
            if (!value.HasValue) return;
            if (!columns.TryGetValue(header, out var column)) return;
            worksheet.Cell(excelRow, column).Value = value.Value;
        }

        // A mark cell: the number, or the FWUEMIS token when the component has a status.
        void SetMark(int excelRow, string header, float? value, MarkStatus status)
        {
            if (status != MarkStatus.Normal)
                SetText(excelRow, header, MarkStatusRules.Token(status));
            else
                SetNumber(excelRow, header, value);
        }

        var excelRow = 1;
        var sequence = 0;

        foreach (var student in students)
        {
            // A student with more than 12 subjects is continued on another row
            // so no result is silently dropped.
            var chunks = student.Subjects.Count == 0
                ? [Array.Empty<WideSubject>()]
                : student.Subjects.Chunk(WideSubjectBlockCount).ToList();

            foreach (var chunk in chunks)
            {
                excelRow++;
                sequence++;

                SetNumber(excelRow, "SN", sequence);
                SetText(excelRow, "Code", student.CollegeCode);
                SetText(excelRow, "Registration No", student.RegistrationNo);
                SetText(excelRow, "Student Name", student.FullName);
                SetText(excelRow, "Type", ExamTypeName(student.ExamTypeId));
                SetText(excelRow, "Exam Roll No", student.ExamRollNo);

                var total = 0d;
                var hasMarks = false;
                for (var block = 0; block < chunk.Length; block++)
                {
                    var subject = chunk[block];
                    var blockNumber = block + 1;
                    var blockHasMarks = subject.Theory.HasValue
                                        || subject.Practical.HasValue
                                        || subject.Internal.HasValue
                                        || subject.TheoryStatus != MarkStatus.Normal
                                        || subject.PracticalStatus != MarkStatus.Normal
                                        || subject.InternalStatus != MarkStatus.Normal;
                    var blockTotal = (subject.Theory ?? 0f)
                                     + (subject.Practical ?? 0f)
                                     + (subject.Internal ?? 0f);
                    total += blockTotal;
                    hasMarks |= blockHasMarks;

                    SetText(excelRow, $"SUB{blockNumber}", subject.SubjectCode);
                    SetMark(excelRow, $"PR{blockNumber}", subject.Practical, subject.PracticalStatus);
                    SetMark(excelRow, $"IR{blockNumber}", subject.Internal, subject.InternalStatus);
                    SetMark(excelRow, $"TH{blockNumber}", subject.Theory, subject.TheoryStatus);

                    // A subject with no mark entered keeps a blank total, not 0.
                    SetNumber(excelRow, $"T{blockNumber}", blockHasMarks ? blockTotal : null);
                    SetText(excelRow, $"G{blockNumber}", subject.Grade);

                    // EM/Diff/ID stay blank: the importer rejects values it cannot map.
                }

                if (hasMarks)
                    SetNumber(excelRow, "Total", total);

                SetNumber(excelRow, "SGPA", student.Sgpa.HasValue ? (double)student.Sgpa.Value : null);
                SetText(excelRow, "Remark", student.Remark);
                SetText(excelRow, "Gender", student.Gender);
            }
        }

        return Math.Max(1, excelRow);
    }

    private static string WideStudentKey(ResultImportRowDto row) =>
        row.ExamRegistrationId > 0
            ? $"{row.ExamScheduleId}:{row.ExamRegistrationId}"
            : $"{row.ExamScheduleId}:{row.ExamRollNo}:{row.RegistrationNo}:{row.FullName}";

    private static string ExamTypeName(int? examTypeId) => examTypeId switch
    {
        1 => "Regular",
        2 => "Partial",
        3 => "Supplementary",
        4 => "Chance",
        5 => "Special Chance",
        > 0 => examTypeId.Value.ToString(CultureInfo.InvariantCulture),
        _ => ""
    };

    private static void StyleWideDataRange(IXLWorksheet worksheet, int lastRow)
    {
        var headers = ResultImportWideHeaders.Required;
        for (var column = 1; column <= headers.Length; column++)
            worksheet.Column(column).Width = WideColumnWidth(headers[column - 1]);

        if (lastRow > 1)
        {
            worksheet.Range(2, 1, lastRow, headers.Length)
                .Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            worksheet.Range(1, 1, lastRow, headers.Length).SetAutoFilter();
        }
    }

    private static double WideColumnWidth(string header) => header switch
    {
        "SN" => 6,
        "Code" => 11,
        "Registration No" => 24,
        "Student Name" => 30,
        "Type" => 16,
        "Exam Roll No" => 14,
        "SUB1" or "SUB2" or "SUB3" or "SUB4" or "SUB5" or "SUB6"
            or "SUB7" or "SUB8" or "SUB9" or "SUB10" or "SUB11" or "SUB12" => 12,
        "G1" or "G2" or "G3" or "G4" or "G5" or "G6" or "G7" or "G8"
            or "G9" or "G10" or "G11" or "G12" => 7,
        "Total" => 10,
        "SGPA" => 9,
        "Remark" => 12,
        "IsResultConfirm" => 15,
        "Gender" => 10,
        _ => 8
    };

    private static byte[] SaveWorkbook(XLWorkbook workbook)
    {
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private async Task<(ExamSchedule Schedule, SubjectOffering Offering)> LoadContextAsync(
        int examScheduleId,
        int subjectOfferingId,
        int effectiveCollege,
        CancellationToken cancellationToken)
    {
        var schedule = await ScopedScheduleQuery(effectiveCollege)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(es => es.Program).ThenInclude(p => p!.Level)
            .Include(es => es.ExamType)
            .FirstOrDefaultAsync(es => es.Id == examScheduleId, cancellationToken)
            ?? throw new KeyNotFoundException("Exam schedule not found.");

        if (schedule.SemesterInstance == null)
            throw new KeyNotFoundException("Exam schedule semester data is missing.");

        var offerings = await LoadOfferingsForScheduleAsync(schedule, cancellationToken);

        var offering = offerings.FirstOrDefault(so => so.Id == subjectOfferingId)
            ?? throw new KeyNotFoundException("Subject offering not found for the selected exam schedule.");

        return (schedule, offering);
    }

    private static void FillContextSummary(
        ResultImportValidationResultDto result,
        ExamSchedule schedule,
        SubjectOffering offering)
    {
        result.ExamScheduleName = schedule.ExamScheduleName;
        result.AcademicYearName = schedule.SemesterInstance?.AcademicYear?.AcademicYearName ?? "";
        result.LevelName = schedule.Program?.Level?.LevelName ?? "";
        result.ProgramName = schedule.Program?.ProgramName ?? "";
        result.SemesterName = schedule.SemesterInstance?.Semester?.Name ?? "";
        result.ExamTypeName = schedule.ExamType?.Name ?? "";
        result.SubjectCode = offering.SubjectCatalog?.SubjectCode ?? "";
        result.SubjectName = offering.SubjectCatalog?.SubjectName ?? "";
        result.ContextSummary = string.Join("  ·  ", new[]
        {
            schedule.ExamScheduleName,
            schedule.SemesterInstance?.AcademicYear?.AcademicYearName,
            schedule.Program?.ProgramName,
            schedule.SemesterInstance?.Semester?.Name,
            schedule.ExamType?.Name,
            offering.SubjectCatalog?.SubjectCode
        }.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    private TokenPayload StoreToken(
        ResultImportValidationResultDto result,
        ExamSchedule? schedule,
        SubjectOffering? offering,
        int? effectiveCollege,
        bool allowUpdate,
        bool autoResolved,
        string? fileName,
        long? fileSizeBytes,
        bool createMissingForms = false)
    {
        var token = Guid.NewGuid().ToString("N");
        var payload = new TokenPayload
        {
            Token = token,
            UserId = userContext.UserId ?? "",
            AutoResolved = autoResolved,
            ExamScheduleId = schedule?.Id ?? 0,
            SubjectOfferingId = offering?.Id ?? 0,
            CollegeId = effectiveCollege,
            AllowUpdate = allowUpdate,
            CreateMissingForms = createMissingForms,
            Valid = result.Success,
            ExpiresUtc = DateTime.UtcNow.Add(TokenLifetime),
            Rows = result.Rows,
            Errors = result.Errors,
            ExamScheduleName = result.ExamScheduleName,
            SubjectCode = result.SubjectCode,
            SubjectName = result.SubjectName,
            FileName = fileName,
            FileSizeBytes = fileSizeBytes
        };

        cache.Set(CacheKey(token), payload, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TokenLifetime
        });

        return payload;
    }

    private static string ScopeLabel(ExamSchedule? schedule, SubjectOffering? offering, bool autoResolved) =>
        autoResolved
            ? "an auto-resolved upload"
            : $"schedule {schedule?.Id}, subject offering {offering?.Id}";

    private static string BuildBatchReference() =>
        $"RI-{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string CacheKey(string token) => $"exam-result-import:{token}";

    private static void FinalizeCounts(ResultImportValidationResultDto result)
    {
        // Collapse identical row-level errors (common with wide layouts where one
        // student row expands into several subject rows that share the same issue).
        var distinct = new List<ResultImportRowErrorDto>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var error in result.Errors)
        {
            var key = $"{error.Row}|{error.Column}|{error.Message}";
            if (!seen.Add(key)) continue;
            distinct.Add(error);
        }
        result.Errors.Clear();
        result.Errors.AddRange(distinct);

        result.TotalRows = result.Rows.Count;
        var invalidExcelRows = result.Errors
            .Where(e => e.Row.HasValue)
            .Select(e => e.Row!.Value)
            .Distinct()
            .ToHashSet();
        var invalidRows = result.Rows.Count(r => invalidExcelRows.Contains(r.ExcelRow));
        result.InvalidRows = invalidRows;
        result.ValidRows = Math.Max(0, result.TotalRows - invalidRows);
        result.ExistingRows = result.Rows.Count(r => r.ExistingResult);
        result.AlreadyImportedRows = result.Rows.Count(r => r.AlreadyImported && !invalidExcelRows.Contains(r.ExcelRow));
    }

    private static void AddError(
        ResultImportValidationResultDto result,
        int? row,
        string? column,
        string message,
        string stage = ResultImportStages.Data) =>
        result.Errors.Add(new ResultImportRowErrorDto { Row = row, Column = column, Message = message, Stage = stage });

    private static void AddRowError(List<ResultImportRowErrorDto> errors, int row, string? column, string message, string? value = null) =>
        errors.Add(new ResultImportRowErrorDto { Row = row, Column = column, Message = message, Value = value, Stage = ResultImportStages.Data });

    private static async Task ReportProgressAsync(
        Func<ResultImportProgressDto, Task>? onProgress,
        string stage,
        int percent,
        string message)
    {
        if (onProgress == null) return;

        try
        {
            await onProgress(new ResultImportProgressDto
            {
                Stage = stage,
                Percent = Math.Clamp(percent, 0, 100),
                Message = message
            });
        }
        catch
        {
            // Progress reporting is best-effort: a disconnected client must not fail validation.
        }
    }

    private static string NormalizeHeader(string value)
    {
        return string.Concat(value.Where(c => !char.IsWhiteSpace(c)));
    }

    private static decimal? ParseDecimal(string? value)
    {
        return decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static ResultImportCommitResultDto FailedCommit(string message, List<ResultImportRowErrorDto>? errors = null) =>
        new()
        {
            Success = false,
            Message = message,
            Errors = errors ?? []
        };

    private IQueryable<ExamSchedule> ScopedScheduleQuery(int effectiveCollegeId)
    {
        var collegeProgramIds = context.CollegePrograms
            .Where(cp => cp.CollegeId == effectiveCollegeId && cp.IsActive)
            .Select(cp => cp.ProgramId);

        var query = context.ExamSchedules
            .AsNoTracking()
            .Where(es => es.IsActive
                && (es.CollegeId == null || es.CollegeId == effectiveCollegeId)
                && collegeProgramIds.Contains(es.ProgramId));

        return ApplyFacultyScope(query);
    }

    /// <summary>
    /// Exams a faculty admin may import into are those of the faculty's own
    /// programs; a super admin sees every exam the office filter shows.
    /// </summary>
    private IQueryable<ExamSchedule> ApplyFacultyScope(IQueryable<ExamSchedule> query)
    {
        if (userContext.IsSuperAdmin) return query;

        if (IsFacultyAdminWithFaculty)
        {
            var facultyId = userContext.FacultyId!.Value;
            return query.Where(es => es.Program != null && es.Program.FacultyId == facultyId);
        }

        return query.Where(_ => false);
    }

    private int GetEffectiveCollegeId(int? requestedCollegeId)
    {
        EnsureCanImportResults();

        if (!requestedCollegeId.HasValue)
            throw new UnauthorizedAccessException("A college must be selected.");

        if (!CanAccessCollege(requestedCollegeId.Value))
            throw new UnauthorizedAccessException("You do not have access to this college.");

        return requestedCollegeId.Value;
    }

    /// <summary>
    /// A faculty admin with no faculty on the account has no data to import into;
    /// such an account is refused rather than shown an empty or unscoped page.
    /// </summary>
    private bool IsFacultyAdminWithFaculty =>
        userContext.IsFacultyAdmin && userContext.FacultyId.HasValue;

    /// <summary>
    /// Result import belongs to the exam offices: a super admin (the central
    /// office, every faculty its office filter shows) and a faculty admin (their
    /// own faculty only, in the central or a standard office). College admins,
    /// students and every other role are refused, even when the permission has
    /// been granted to their role by hand.
    /// </summary>
    private void EnsureCanImportResults()
    {
        if (userContext.IsSuperAdmin || IsFacultyAdminWithFaculty)
            return;

        if (userContext.IsFacultyAdmin)
            throw new UnauthorizedAccessException(
                "Your account is not linked to a faculty, so you cannot import results. Ask the central exam office to set your faculty.");

        throw new UnauthorizedAccessException(
            "Only the central exam office and faculty admins can import results.");
    }

    private bool CanAccessCollege(int collegeId)
    {
        if (userContext.IsSuperAdmin)
            return true;

        if (IsFacultyAdminWithFaculty)
            return userContext.FacultyCollegeIds.Contains(collegeId);

        return false;
    }

    /// <summary>
    /// A row may write to an exam form only when the caller may import into that
    /// form: a faculty admin needs both the college (one of the faculty's) and the
    /// exam's program (the faculty's own), because a college can teach programs of
    /// several faculties.
    /// </summary>
    private bool CanAccessRegistration(ExamRegistration registration)
    {
        if (!CanAccessCollege(registration.CollegeId))
            return false;

        if (userContext.IsSuperAdmin)
            return true;

        return registration.ExamSchedule?.Program?.FacultyId is int facultyId
            && facultyId == userContext.FacultyId;
    }

    private static int? ResolveAdmissionId(ExamRegistration registration) =>
        registration.SemesterEnrollment?.StudentAdmissionId
        ?? registration.ApplicationVoucher?.StudentRegistration?.StudentAdmissionId;

    private sealed class TokenPayload
    {
        public string Token { get; set; } = "";
        public string UserId { get; set; } = "";
        public bool AutoResolved { get; set; }
        public bool Committed { get; set; }
        public int ExamScheduleId { get; set; }
        public int SubjectOfferingId { get; set; }
        public int? CollegeId { get; set; }
        public bool AllowUpdate { get; set; }
        public bool CreateMissingForms { get; set; }
        public bool Valid { get; set; }
        public DateTime ExpiresUtc { get; set; }
        public string ExamScheduleName { get; set; } = "";
        public string SubjectCode { get; set; } = "";
        public string SubjectName { get; set; } = "";
        public string? FileName { get; set; }
        public long? FileSizeBytes { get; set; }
        public List<ResultImportRowDto> Rows { get; set; } = [];
        public List<ResultImportRowErrorDto> Errors { get; set; } = [];
    }
}
