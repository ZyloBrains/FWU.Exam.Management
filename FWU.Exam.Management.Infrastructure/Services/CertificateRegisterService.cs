using System.Globalization;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// The certificate issue register (FWUEMIS PrintedDocument). Students are read through the
/// signed-in user's scope, so a college admin sees only their college and a faculty admin only
/// their faculty's colleges. <see cref="IssuedDocument"/> is tenant-scoped, so the register of
/// one exam office never shows another office's entries.
/// </summary>
public class CertificateRegisterService(
    AppDbContext context,
    IUserContext userContext,
    ITenantContext tenantContext,
    IGradeCalculationService gradeCalculationService,
    IAuditLogWriter auditLogWriter,
    ITenantSettingsService tenantSettingsService) : ICertificateRegisterService
{
    private const string UniversityName = "Far Western University";

    // ------------------------------------------------------------------
    // Register list
    // ------------------------------------------------------------------

    public async Task<(List<CertificateRegisterRowDto> Items, int TotalCount)> SearchAsync(CertificateSearchDto filter)
    {
        var page = filter.Page < 1 ? 1 : filter.Page;
        var pageSize = filter.PageSize is < 1 or > 200 ? 25 : filter.PageSize;

        var query =
            from d in context.IssuedDocuments.AsNoTracking()
            join s in context.StudentRegistrations.AsNoTracking().ApplyScope(userContext)
                on d.StudentRegistrationId equals s.Id
            select new { Document = d, Student = s };

        if (!filter.IncludeCancelled)
            query = query.Where(x => x.Document.IsActive);

        if (filter.DocumentType.HasValue)
            query = query.Where(x => x.Document.DocumentType == filter.DocumentType.Value);

        if (filter.From.HasValue)
        {
            var from = filter.From.Value.Date;
            query = query.Where(x => x.Document.IssuedDate >= from);
        }

        if (filter.To.HasValue)
        {
            // The whole of the "to" day counts.
            var toExclusive = filter.To.Value.Date.AddDays(1);
            query = query.Where(x => x.Document.IssuedDate < toExclusive);
        }

        var search = filter.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            var isNumber = int.TryParse(search, NumberStyles.Integer, CultureInfo.InvariantCulture, out var issueNumber);
            query = query.Where(x =>
                (x.Student.RegistrationNumber != null && x.Student.RegistrationNumber.Contains(search))
                || x.Student.FirstName.Contains(search)
                || (x.Student.MiddleName != null && x.Student.MiddleName.Contains(search))
                || x.Student.LastName.Contains(search)
                || (x.Document.DocumentNumber != null && x.Document.DocumentNumber.Contains(search))
                || (isNumber && x.Document.IssueNumber == issueNumber));
        }

        var total = await query.CountAsync();

        var rows = await query
            .OrderByDescending(x => x.Document.IssuedDate)
            .ThenByDescending(x => x.Document.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new
            {
                x.Document,
                x.Student.RegistrationNumber,
                x.Student.FirstName,
                x.Student.MiddleName,
                x.Student.LastName,
                ProgramName = x.Document.Program != null ? x.Document.Program.ProgramName
                    : x.Student.Program != null ? x.Student.Program.ProgramName : null,
                CollegeName = x.Student.College != null ? x.Student.College.Name : null
            })
            .ToListAsync();

        var items = rows.Select(x => ToRow(x.Document, x.RegistrationNumber,
                x.FirstName.GetFullName(x.MiddleName, x.LastName), x.ProgramName, x.CollegeName))
            .ToList();

        return (items, total);
    }

    public async Task<CertificateRegisterRowDto?> GetAsync(int issuedDocumentId)
    {
        var document = await context.IssuedDocuments
            .AsNoTracking()
            .Include(d => d.Program)
            .FirstOrDefaultAsync(d => d.Id == issuedDocumentId);
        if (document == null) return null;

        var student = await ScopedStudents().FirstOrDefaultAsync(s => s.Id == document.StudentRegistrationId);
        if (student == null) return null;

        return ToRow(document, student.RegistrationNumber,
            student.FirstName.GetFullName(student.MiddleName, student.LastName),
            document.Program?.ProgramName ?? student.Program?.ProgramName,
            student.College?.Name);
    }

    private static CertificateRegisterRowDto ToRow(IssuedDocument d, string? registrationNumber, string studentName,
        string? programName, string? collegeName) => new()
    {
        Id = d.Id,
        DocumentType = d.DocumentType,
        IssueNumber = d.IssueNumber,
        DocumentNumber = d.DocumentNumber,
        StudentRegistrationId = d.StudentRegistrationId,
        RegistrationNumber = registrationNumber,
        StudentName = studentName,
        ProgramName = programName,
        CollegeName = collegeName,
        CompletionYear = d.CompletionYear,
        Cgpa = d.Cgpa,
        Division = d.Division,
        IssuedDate = d.IssuedDate,
        IssuedDateBs = d.IssuedDateBs,
        IssuedByUsername = d.IssuedByUsername,
        ReprintCount = d.ReprintCount,
        IsReturned = d.IsReturned,
        IsActive = d.IsActive
    };

    // ------------------------------------------------------------------
    // Students
    // ------------------------------------------------------------------

    private IQueryable<StudentRegistration> ScopedStudents() =>
        context.StudentRegistrations
            .AsNoTracking()
            .ApplyScope(userContext)
            .Include(s => s.Program).ThenInclude(p => p!.Faculty)
            .Include(s => s.Program).ThenInclude(p => p!.Level)
            .Include(s => s.Level)
            .Include(s => s.Faculty)
            .Include(s => s.College)
            .Include(s => s.Gender)
            .Include(s => s.AcademicYear);

    public async Task<List<CertificateStudentSummaryDto>> FindStudentsAsync(string query)
    {
        var text = query?.Trim() ?? string.Empty;
        if (text.Length == 0) return [];

        var students = await ScopedStudents()
            .Where(s => s.IsActive)
            .Where(s =>
                (s.RegistrationNumber != null && s.RegistrationNumber.Contains(text))
                || s.FirstName.Contains(text)
                || (s.MiddleName != null && s.MiddleName.Contains(text))
                || s.LastName.Contains(text))
            .OrderByDescending(s => s.Id)
            .Take(20)
            .ToListAsync();

        return students.Select(Identity).ToList();
    }

    public async Task<CertificateStudentSummaryDto?> GetStudentSummaryAsync(int studentRegistrationId)
    {
        var student = await ScopedStudents().FirstOrDefaultAsync(s => s.Id == studentRegistrationId);
        if (student == null) return null;

        var summary = Identity(student);
        var published = await LoadPublishedAsync(student);
        FillResults(summary, published, student.ProgramId, student.AcademicYearId);

        var issued = await context.IssuedDocuments
            .AsNoTracking()
            .Include(d => d.Program)
            .Where(d => d.StudentRegistrationId == student.Id)
            .OrderByDescending(d => d.IssuedDate)
            .ThenByDescending(d => d.Id)
            .ToListAsync();

        summary.IssuedDocuments = issued
            .Select(d => ToRow(d, student.RegistrationNumber, summary.StudentName,
                d.Program?.ProgramName ?? student.Program?.ProgramName, student.College?.Name))
            .ToList();

        return summary;
    }

    private static CertificateStudentSummaryDto Identity(StudentRegistration s) => new()
    {
        StudentRegistrationId = s.Id,
        StudentAdmissionId = s.StudentAdmissionId,
        RegistrationNumber = s.RegistrationNumber,
        StudentName = s.FirstName.GetFullName(s.MiddleName, s.LastName),
        StudentNameNepali = s.NepaliName,
        DateOfBirthBs = s.DateOfBirthBS,
        Gender = s.Gender?.GenderName,
        ProgramId = s.ProgramId,
        ProgramName = s.Program?.ProgramName,
        ProgramNameNepali = s.Program?.ProgramNameNepali,
        DegreeNameNepali = s.Program?.DegreeNameNepali,
        LevelName = s.Program?.Level?.LevelName ?? s.Level?.LevelName,
        LevelNameNepali = s.Program?.Level?.LevelNameNepali ?? s.Level?.LevelNameNepali,
        FacultyName = s.Program?.Faculty?.Name ?? s.Faculty?.Name,
        FacultyNameNepali = s.Program?.Faculty?.NameNepali ?? s.Faculty?.NameNepali,
        CollegeName = s.College?.Name,
        CollegeNameNepali = s.College?.CollegeNameNepali,
        AcademicYearName = s.AcademicYear?.AcademicYearName
    };

    // ------------------------------------------------------------------
    // Published results: the FWUEMIS CGPA and division
    // ------------------------------------------------------------------

    /// <summary>One published exam of the student: the form, its result record and its schedule.</summary>
    private sealed record PublishedExam(ExamRegistration Form, ResultRecord Record, ExamSchedule Schedule);

    /// <summary>
    /// The student's exam forms on schedules that hold a published result record for the
    /// student's registration number. That record is what makes a result published in this
    /// system (see StudentMarksheets); marks without one are not shown to anyone outside the office.
    /// </summary>
    private async Task<List<PublishedExam>> LoadPublishedAsync(StudentRegistration student)
    {
        if (string.IsNullOrWhiteSpace(student.RegistrationNumber)) return [];

        var id = student.Id;
        // The admission side of the one-to-one lives on the registration (StudentAdmissionId),
        // so a form reached through a semester enrolment is matched on that admission id.
        var admissionId = student.StudentAdmissionId ?? -1;
        var forms = await context.ExamRegistrations
            .AsNoTracking()
            .Include(er => er.ExamSchedule).ThenInclude(es => es!.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(er => er.ExamSchedule).ThenInclude(es => es!.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Include(er => er.ExamSchedule).ThenInclude(es => es!.ExamType)
            .Include(er => er.ExamSubjectResults).ThenInclude(r => r.SubjectOffering).ThenInclude(so => so!.SubjectCatalog)
            .Where(er => er.IsActive
                && (er.StudentRegistrationId == id
                    || (er.ApplicationVoucher != null && er.ApplicationVoucher.StudentRegistrationId == id)
                    || (er.SemesterEnrollment != null && er.SemesterEnrollment.StudentAdmissionId == admissionId)))
            .ToListAsync();

        if (forms.Count == 0) return [];

        var scheduleIds = forms.Select(f => f.ExamScheduleId).Distinct().ToList();
        var registrationNumber = student.RegistrationNumber;
        var records = await context.ResultRecords
            .AsNoTracking()
            .Where(r => r.RegistrationNumber == registrationNumber
                     && r.ExamScheduleId != null
                     && scheduleIds.Contains(r.ExamScheduleId.Value))
            .OrderBy(r => r.Id)
            .ToListAsync();

        var recordBySchedule = records
            .GroupBy(r => r.ExamScheduleId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        return forms
            .Where(f => f.ExamSchedule != null && recordBySchedule.ContainsKey(f.ExamScheduleId))
            .GroupBy(f => f.ExamScheduleId)
            .Select(g => g.OrderByDescending(f => f.Id).First())
            .Select(f => new PublishedExam(f, recordBySchedule[f.ExamScheduleId], f.ExamSchedule!))
            .OrderBy(p => p.Schedule.SemesterInstance?.Semester?.Number ?? 0)
            .ThenBy(p => p.Schedule.Id)
            .ToList();
    }

    private sealed record CountedSubject(string Code, ExamSubjectResult Result, int ScheduleId);

    /// <summary>
    /// Per subject code the latest attempt with a grade; grade points from the program's
    /// scheme, 0 for F and the mark tokens (FWUEMIS), skipped when the scheme does not know
    /// the letter; credits from the subject catalogue.
    /// </summary>
    private void FillResults(CertificateStudentSummaryDto summary, List<PublishedExam> published, int? programId, int? batchAcademicYearId)
    {
        summary.PublishedExams = published.Count;
        if (published.Count == 0) return;

        var latestExam = published.OrderByDescending(p => p.Schedule.Id).First();
        summary.LatestPublishedAcademicYear = latestExam.Schedule.SemesterInstance?.AcademicYear?.AcademicYearName;

        // The scheme of the student's batch year, as marks entry resolves it; the program-wide one when the batch has none.
        var scheme = programId.HasValue ? gradeCalculationService.ResolveSchemeForProgram(programId.Value, batchAcademicYearId) : null;

        var latestBySubject = new Dictionary<string, CountedSubject>(StringComparer.OrdinalIgnoreCase);
        foreach (var exam in published)
        {
            foreach (var result in exam.Form.ExamSubjectResults.Where(r => r.IsActive && !string.IsNullOrWhiteSpace(r.GradeLetter)))
            {
                var code = result.SubjectOffering?.SubjectCatalog?.SubjectCode?.Trim();
                if (string.IsNullOrEmpty(code))
                    code = result.SubjectOffering?.SubjectCatalog?.SubjectName?.Trim();
                if (string.IsNullOrEmpty(code))
                    code = $"#{result.SubjectOfferingId}";

                if (!latestBySubject.TryGetValue(code, out var current) || exam.Schedule.Id > current.ScheduleId)
                    latestBySubject[code] = new CountedSubject(code, result, exam.Schedule.Id);
            }
        }

        var counted = new List<(decimal GradePoint, decimal Credits)>();
        var anyFailed = false;
        foreach (var subject in latestBySubject.Values)
        {
            var letter = subject.Result.GradeLetter!.Trim();
            var point = GradePointFor(letter, scheme, out var isPass);
            if (!point.HasValue) continue;

            var credits = subject.Result.SubjectOffering?.SubjectCatalog?.CreditHours;
            if (!credits.HasValue || credits.Value <= 0) continue;

            counted.Add((point.Value, credits.Value));
            if (!isPass) anyFailed = true;
        }

        summary.SubjectsCounted = counted.Count;
        summary.CreditsCounted = counted.Sum(c => c.Credits);
        summary.HasFailedSubject = anyFailed;
        summary.Cgpa = DivisionRules.Cgpa(counted);

        if (summary.Cgpa.HasValue)
        {
            var division = DivisionRules.Resolve(summary.Cgpa.Value, scheme?.DivisionRules);
            summary.Division = division?.Name;
            summary.DivisionNepali = division?.NameNepali;
        }
    }

    /// <summary>The grade point of a letter; null when the scheme does not define it and it is not a fail or a token.</summary>
    private decimal? GradePointFor(string letter, GradingScheme? scheme, out bool isPass)
    {
        var isToken = MarkStatusRules.IsToken(letter);
        var isF = string.Equals(letter, "F", StringComparison.OrdinalIgnoreCase);

        if (isToken)
        {
            isPass = false;
            return 0m;
        }

        var definition = scheme?.GradeDefinitions?
            .FirstOrDefault(gd => string.Equals(gd.GradeLetter?.Trim(), letter, StringComparison.OrdinalIgnoreCase));

        if (definition != null)
        {
            isPass = definition.IsPass;
            return definition.GradePoint;
        }

        if (scheme != null)
        {
            var fromScheme = gradeCalculationService.GetGradePointValue(letter, scheme);
            if (fromScheme.HasValue)
            {
                isPass = !isF;
                return fromScheme.Value;
            }
        }

        if (isF)
        {
            isPass = false;
            return 0m;
        }

        isPass = true;
        return null;
    }

    // ------------------------------------------------------------------
    // Issue numbers
    // ------------------------------------------------------------------

    public Task<int> GetNextIssueNumberAsync(IssuedDocumentType documentType) =>
        NextIssueNumberAsync(tenantContext.TenantId, documentType);

    /// <summary>
    /// The highest number of the type in the office plus one, over every entry including
    /// cancelled ones: a cancelled number is never given out again (FWUEMIS IssueNo).
    /// </summary>
    private async Task<int> NextIssueNumberAsync(int tenantId, IssuedDocumentType documentType)
    {
        var max = await context.IssuedDocuments
            .IgnoreQueryFilters()
            .Where(d => d.TenantId == tenantId && d.DocumentType == documentType)
            .MaxAsync(d => (int?)d.IssueNumber);
        return (max ?? 0) + 1;
    }

    // ------------------------------------------------------------------
    // Issue
    // ------------------------------------------------------------------

    public async Task<CertificateActionResultDto> IssueAsync(IssueCertificateDto dto, string issuedBy)
    {
        var student = await ScopedStudents().FirstOrDefaultAsync(s => s.Id == dto.StudentRegistrationId);
        if (student == null)
            return Fail("The student was not found, or is not in your college or faculty.");

        var summary = Identity(student);
        var published = await LoadPublishedAsync(student);
        FillResults(summary, published, student.ProgramId, student.AcademicYearId);

        var typeName = DisplayName(dto.DocumentType);

        switch (dto.DocumentType)
        {
            case IssuedDocumentType.Transcript:
                if (summary.PublishedExams == 0)
                    return Fail($"A {typeName} needs at least one published result; this student has none.");
                if (summary.HasFailedSubject && !dto.AllowIncomplete)
                    return Fail($"This student has a failed subject in the published results. Tick \"Issue anyway\" to issue a {typeName} of an incomplete program.");
                break;

            case IssuedDocumentType.Provisional:
            case IssuedDocumentType.Original:
                if (summary.PublishedExams == 0)
                    return Fail($"A {typeName} needs at least one published result; this student has none.");
                if (summary.HasFailedSubject)
                    return Fail($"A {typeName} cannot be issued while a published subject is failed.");
                break;

            case IssuedDocumentType.Migration:
                break;

            default:
                return Fail("Unknown document type.");
        }

        if (dto.DocumentType != IssuedDocumentType.Transcript)
        {
            // One live provisional, migration or original certificate per student (FWUEMIS
            // issued a second one only after the first was cancelled); transcripts are
            // issued again and again (duplicate transcripts are a normal fee item).
            var existing = await context.IssuedDocuments
                .AsNoTracking()
                .Where(d => d.StudentRegistrationId == student.Id && d.DocumentType == dto.DocumentType && d.IsActive)
                .OrderByDescending(d => d.IssueNumber)
                .FirstOrDefaultAsync();
            if (existing != null)
                return Fail($"A {typeName} (issue no. {existing.IssueNumber}) is already issued to this student. Cancel it first to issue another.");
        }

        var now = DateTime.UtcNow;
        var tenantId = student.TenantId;
        var document = new IssuedDocument
        {
            TenantId = tenantId,
            DocumentType = dto.DocumentType,
            IssueNumber = await NextIssueNumberAsync(tenantId, dto.DocumentType),
            DocumentNumber = NullIfBlank(dto.DocumentNumber),
            DocumentNumber2 = NullIfBlank(dto.DocumentNumber2),
            DocumentNumber3 = NullIfBlank(dto.DocumentNumber3),
            StudentRegistrationId = student.Id,
            StudentAdmissionId = student.StudentAdmissionId,
            ProgramId = student.ProgramId,
            CompletionYear = NullIfBlank(dto.CompletionYear) ?? summary.LatestPublishedAcademicYear,
            Cgpa = summary.Cgpa,
            Division = summary.Division,
            DivisionNepali = summary.DivisionNepali,
            PreparedDate = now,
            IssuedDate = dto.IssuedDate ?? now,
            IssuedDateBs = NullIfBlank(dto.IssuedDateBs),
            IssuedByUsername = issuedBy,
            Remarks = NullIfBlank(dto.Remarks),
            IsActive = true
        };

        context.IssuedDocuments.Add(document);
        await context.SaveChangesAsync();

        await auditLogWriter.LogAsync(ActivityTypes.CertificateIssued,
            $"Issued {typeName} no. {document.IssueNumber} to {summary.StudentName} ({student.RegistrationNumber}).",
            new { document.Id, documentType = dto.DocumentType.ToString(), document.IssueNumber, studentRegistrationId = student.Id, document.Cgpa, document.Division },
            entityName: nameof(IssuedDocument), entityId: document.Id.ToString(CultureInfo.InvariantCulture),
            actorUserId: userContext.UserId);

        return new CertificateActionResultDto
        {
            Success = true,
            IssuedDocumentId = document.Id,
            IssueNumber = document.IssueNumber,
            Message = $"{typeName} no. {document.IssueNumber} issued to {summary.StudentName}."
        };
    }

    // ------------------------------------------------------------------
    // Print
    // ------------------------------------------------------------------

    public async Task<CertificatePrintDto?> GetForPrintAsync(int issuedDocumentId, bool recordPrint)
    {
        var document = await context.IssuedDocuments
            .Include(d => d.Program)
            .FirstOrDefaultAsync(d => d.Id == issuedDocumentId);
        if (document == null) return null;

        var student = await ScopedStudents().FirstOrDefaultAsync(s => s.Id == document.StudentRegistrationId);
        if (student == null) return null;

        if (recordPrint && !document.IsPrinted)
        {
            document.IsPrinted = true;
            document.PrintedDate = DateTime.UtcNow;
            await context.SaveChangesAsync();

            await auditLogWriter.LogAsync(ActivityTypes.CertificatePrinted,
                $"Printed {DisplayName(document.DocumentType)} no. {document.IssueNumber}.",
                new { document.Id, documentType = document.DocumentType.ToString(), document.IssueNumber },
                entityName: nameof(IssuedDocument), entityId: document.Id.ToString(CultureInfo.InvariantCulture),
                actorUserId: userContext.UserId);
        }

        var tenant = await context.Tenants
            .AsNoTracking()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == document.TenantId);

        var summary = Identity(student);
        var published = await LoadPublishedAsync(student);
        FillResults(summary, published, student.ProgramId, student.AcademicYearId);
        if (document.Program != null)
        {
            summary.ProgramName = document.Program.ProgramName;
            summary.ProgramNameNepali = document.Program.ProgramNameNepali;
            summary.DegreeNameNepali = document.Program.DegreeNameNepali;
        }

        var scheme = student.ProgramId.HasValue ? gradeCalculationService.ResolveSchemeForProgram(student.ProgramId.Value, student.AcademicYearId) : null;
        var settings = await tenantSettingsService.GetAsync(document.TenantId);

        return new CertificatePrintDto
        {
            Id = document.Id,
            DocumentType = document.DocumentType,
            IssueNumber = document.IssueNumber,
            DocumentNumber = document.DocumentNumber,
            IssuedDate = document.IssuedDate,
            IssuedDateBs = document.IssuedDateBs,
            ReprintCount = document.ReprintCount,
            IsActive = document.IsActive,
            IsReturned = document.IsReturned,
            UniversityName = UniversityName,
            OfficeName = tenant?.Name,
            OfficeAddress = tenant?.Address,
            LogoPath = tenant?.LogoPath,
            ControllerSignaturePath = tenant?.ControllerSignaturePath,
            PrintNepaliNames = settings.PrintNepaliNamesOnCertificates,
            Student = summary,
            // What was printed when the document was issued, not what the marks say today.
            CompletionYear = document.CompletionYear,
            Cgpa = document.Cgpa,
            Division = document.Division,
            DivisionNepali = document.DivisionNepali,
            Remarks = document.Remarks,
            Exams = published.Select(p => ToPrintExam(p, scheme)).ToList()
        };
    }

    private CertificatePrintExamDto ToPrintExam(PublishedExam exam, GradingScheme? scheme)
    {
        var subjects = exam.Form.ExamSubjectResults
            .Where(r => r.IsActive)
            .OrderBy(r => r.SubjectOffering?.DisplayOrder ?? int.MaxValue)
            .ThenBy(r => r.Id)
            .Select(r =>
            {
                var letter = r.GradeLetter?.Trim();
                decimal? point = null;
                if (!string.IsNullOrEmpty(letter))
                    point = GradePointFor(letter, scheme, out _);

                return new CertificatePrintSubjectDto
                {
                    SubjectCode = r.SubjectOffering?.SubjectCatalog?.SubjectCode,
                    SubjectName = r.SubjectOffering?.SubjectCatalog?.SubjectName,
                    SubjectNameNepali = r.SubjectOffering?.SubjectCatalog?.SubjectNameNepali,
                    CreditHours = r.SubjectOffering?.SubjectCatalog?.CreditHours,
                    TheoryMarks = FormatMark(r.ObtainedMarksTheory, r.TheoryMarkStatus),
                    PracticalMarks = FormatMark(r.ObtainedMarksPractical, r.PracticalMarkStatus),
                    InternalMarks = FormatMark(r.ObtainedMarksTheoryInternal, r.InternalMarkStatus),
                    TotalMarks = r.ObtainedMarks.HasValue ? r.ObtainedMarks.Value.ToString("0.##", CultureInfo.InvariantCulture) : "",
                    Grade = letter,
                    GradePoint = point,
                    Remarks = r.Remarks
                };
            })
            .ToList();

        return new CertificatePrintExamDto
        {
            ExamScheduleId = exam.Schedule.Id,
            ExamScheduleName = exam.Schedule.ExamScheduleName,
            SemesterName = exam.Schedule.SemesterInstance?.Semester?.Name,
            SemesterNumber = exam.Schedule.SemesterInstance?.Semester?.Number ?? 0,
            AcademicYearName = exam.Schedule.SemesterInstance?.AcademicYear?.AcademicYearName,
            ExamTypeName = exam.Schedule.ExamType?.Name,
            Sgpa = exam.Record.Gpa,
            Result = exam.Record.Result,
            Subjects = subjects
        };
    }

    /// <summary>The number, the FWUEMIS token when the component has a status, or blank.</summary>
    private static string FormatMark(float? value, MarkStatus status) =>
        status != MarkStatus.Normal
            ? MarkStatusRules.Token(status) ?? ""
            : value.HasValue ? value.Value.ToString("0.##", CultureInfo.InvariantCulture) : "";

    // ------------------------------------------------------------------
    // Reprint, return, cancel
    // ------------------------------------------------------------------

    public async Task<CertificateActionResultDto> ReprintAsync(int issuedDocumentId, string reprintedBy)
    {
        var document = await LoadInScopeAsync(issuedDocumentId);
        if (document == null) return Fail("The document was not found, or is not in your college or faculty.");
        if (!document.IsActive) return Fail("A cancelled document cannot be reprinted.");

        document.ReprintCount++;
        document.LastReprintedDate = DateTime.UtcNow;
        await context.SaveChangesAsync();

        await auditLogWriter.LogAsync(ActivityTypes.CertificateReprinted,
            $"Reprinted {DisplayName(document.DocumentType)} no. {document.IssueNumber} (reprint {document.ReprintCount}).",
            new { document.Id, documentType = document.DocumentType.ToString(), document.IssueNumber, document.ReprintCount, reprintedBy },
            entityName: nameof(IssuedDocument), entityId: document.Id.ToString(CultureInfo.InvariantCulture),
            actorUserId: userContext.UserId);

        return new CertificateActionResultDto
        {
            Success = true,
            IssuedDocumentId = document.Id,
            IssueNumber = document.IssueNumber,
            Message = $"Reprint {document.ReprintCount} of {DisplayName(document.DocumentType)} no. {document.IssueNumber} recorded."
        };
    }

    public async Task<CertificateActionResultDto> ReturnAsync(int issuedDocumentId, string returnedBy, string? remarks)
    {
        var document = await LoadInScopeAsync(issuedDocumentId);
        if (document == null) return Fail("The document was not found, or is not in your college or faculty.");
        if (!document.IsActive) return Fail("A cancelled document cannot be returned.");
        if (document.IsReturned) return Fail($"This document was already returned on {document.ReturnedDate:yyyy-MM-dd}.");

        document.IsReturned = true;
        document.ReturnedDate = DateTime.UtcNow;
        document.ReturnedByUsername = returnedBy;
        document.ReturnRemarks = NullIfBlank(remarks);
        await context.SaveChangesAsync();

        await auditLogWriter.LogAsync(ActivityTypes.CertificateReturned,
            $"{DisplayName(document.DocumentType)} no. {document.IssueNumber} returned to the office.",
            new { document.Id, documentType = document.DocumentType.ToString(), document.IssueNumber, remarks = document.ReturnRemarks },
            entityName: nameof(IssuedDocument), entityId: document.Id.ToString(CultureInfo.InvariantCulture),
            actorUserId: userContext.UserId);

        return new CertificateActionResultDto
        {
            Success = true,
            IssuedDocumentId = document.Id,
            IssueNumber = document.IssueNumber,
            Message = $"Return of {DisplayName(document.DocumentType)} no. {document.IssueNumber} recorded."
        };
    }

    public async Task<CertificateActionResultDto> CancelAsync(int issuedDocumentId, string cancelledBy, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return Fail("A reason is needed to cancel a document.");

        var document = await LoadInScopeAsync(issuedDocumentId);
        if (document == null) return Fail("The document was not found, or is not in your college or faculty.");
        if (!document.IsActive) return Fail("This document is already cancelled.");

        document.IsActive = false;
        document.CancelledDate = DateTime.UtcNow;
        document.CancelledByUsername = cancelledBy;
        var note = $"Cancelled: {reason.Trim()}";
        document.Remarks = string.IsNullOrWhiteSpace(document.Remarks) ? note : $"{document.Remarks} | {note}";
        if (document.Remarks.Length > 310) document.Remarks = document.Remarks[..310];
        await context.SaveChangesAsync();

        await auditLogWriter.LogAsync(ActivityTypes.CertificateCancelled,
            $"Cancelled {DisplayName(document.DocumentType)} no. {document.IssueNumber}: {reason.Trim()}",
            new { document.Id, documentType = document.DocumentType.ToString(), document.IssueNumber, reason = reason.Trim() },
            severity: AuditSeverity.Warning,
            entityName: nameof(IssuedDocument), entityId: document.Id.ToString(CultureInfo.InvariantCulture),
            actorUserId: userContext.UserId);

        return new CertificateActionResultDto
        {
            Success = true,
            IssuedDocumentId = document.Id,
            IssueNumber = document.IssueNumber,
            Message = $"{DisplayName(document.DocumentType)} no. {document.IssueNumber} cancelled. The number is not reused."
        };
    }

    /// <summary>A tracked document whose student the signed-in user may see; null otherwise.</summary>
    private async Task<IssuedDocument?> LoadInScopeAsync(int issuedDocumentId)
    {
        var document = await context.IssuedDocuments.FirstOrDefaultAsync(d => d.Id == issuedDocumentId);
        if (document == null) return null;

        var inScope = await context.StudentRegistrations
            .AsNoTracking()
            .ApplyScope(userContext)
            .AnyAsync(s => s.Id == document.StudentRegistrationId);

        return inScope ? document : null;
    }

    private static CertificateActionResultDto Fail(string message) => new() { Success = false, Message = message };

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static string DisplayName(IssuedDocumentType type) => type switch
    {
        IssuedDocumentType.Transcript => "Transcript",
        IssuedDocumentType.Provisional => "Provisional Certificate",
        IssuedDocumentType.Migration => "Migration Certificate",
        IssuedDocumentType.Original => "Original Certificate",
        _ => type.ToString()
    };
}
