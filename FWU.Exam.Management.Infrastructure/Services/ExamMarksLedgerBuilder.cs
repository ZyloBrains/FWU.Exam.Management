using System.Globalization;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Extensions;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// Builds the <see cref="ExamMarksLedgerDto"/> for one exam schedule and college from the
/// exam forms and their subject result rows. Shared by the exam marks export (results.export)
/// and the marks ledger report (reports.marksledger): the two differ only in how the forms are
/// scoped, which the caller decides through the query it passes in.
/// </summary>
internal static class ExamMarksLedgerBuilder
{
    /// <summary>
    /// Loads and builds the ledger. <paramref name="registrationQuery"/> is the already scoped
    /// query of the exam forms to list (active, not withheld or rejected, this schedule and
    /// college). <paramref name="scheme"/> gives each grade letter its grade point; F and the
    /// mark tokens are 0 even when the scheme has no band for them.
    /// </summary>
    public static async Task<ExamMarksLedgerDto> LoadAsync(
        AppDbContext context,
        ExamSchedule schedule,
        int collegeId,
        IQueryable<ExamRegistration> registrationQuery,
        GradingScheme? scheme,
        Func<string, GradingScheme, decimal?> gradePointOf,
        CancellationToken cancellationToken)
    {
        // Read past the college filter: access to this college was checked by the caller,
        // and its code fills the Code column even where the faculty link is missing.
        var college = await context.Colleges
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.Id == collegeId)
            .Select(c => new { c.Name, c.Code })
            .FirstOrDefaultAsync(cancellationToken);

        var registrations = await registrationQuery
            .AsNoTracking()
            .Include(er => er.SemesterEnrollment).ThenInclude(se => se!.StudentAdmission)
                .ThenInclude(sa => sa!.StudentRegistration)
            .Include(er => er.ApplicationVoucher).ThenInclude(av => av!.StudentRegistration)
            .Include(er => er.StudentRegistration)
            .Include(er => er.ExamCenter).ThenInclude(ec => ec!.College)
            .ToListAsync(cancellationToken);

        // A form's subjects are its result rows on this exam: registering creates
        // one per subject with no marks, and marks entry fills them in.
        var registrationIds = registrationQuery.Select(er => er.Id);
        var results = await context.ExamSubjectResults
            .AsNoTracking()
            .Where(esr => esr.ExamScheduleId == schedule.Id
                       && esr.IsActive
                       && registrationIds.Contains(esr.ExamRegistrationId))
            .ToListAsync(cancellationToken);

        // The subjects are read past the office filter, and apart from the marks. The
        // FWUEMIS import left the Engineering office's marks on subjects whose catalogue
        // entry belongs to the Controller Office; joined under the filter, such a subject
        // is hidden and takes its marks row out of the export with it.
        var offeringIds = results.Select(esr => esr.SubjectOfferingId).Distinct().ToList();
        var offerings = await context.SubjectOfferings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(so => so.SubjectCatalog)
            .Where(so => offeringIds.Contains(so.Id))
            .ToDictionaryAsync(so => so.Id, cancellationToken);
        foreach (var result in results)
            result.SubjectOffering = offerings.GetValueOrDefault(result.SubjectOfferingId);

        var subjects = BuildSubjects(results);
        var subjectOrder = subjects
            .Select((subject, index) => (subject.SubjectCode, index))
            .ToDictionary(entry => entry.SubjectCode, entry => entry.index, StringComparer.OrdinalIgnoreCase);

        var resultsByRegistration = results
            .GroupBy(esr => esr.ExamRegistrationId)
            .ToDictionary(group => group.Key, group => group.ToList());

        var genderNames = await context.Genders
            .AsNoTracking()
            .ToDictionaryAsync(g => g.Id, g => g.GenderName, cancellationToken);

        var yearNames = await context.AcademicYears
            .IgnoreQueryFilters()
            .AsNoTracking()
            .ToDictionaryAsync(y => y.Id, y => y.AcademicYearName, cancellationToken);

        // The published results of this exam and college, by registration number: they give
        // the ledger's Result and SGPA columns once a result is published.
        var published = (await context.ResultRecords
                .AsNoTracking()
                .Where(r => r.ExamScheduleId == schedule.Id && r.CollegeId == collegeId && r.RegistrationNumber != null)
                .Select(r => new { r.RegistrationNumber, r.Gpa, r.Result, r.Id })
                .ToListAsync(cancellationToken))
            .OrderBy(r => r.Id)
            .GroupBy(r => r.RegistrationNumber!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (g.First().Gpa, g.First().Result), StringComparer.OrdinalIgnoreCase);

        decimal? GradePoint(string? letter)
        {
            var trimmed = NullIfBlank(letter);
            if (trimmed == null) return null;
            var fromScheme = scheme == null ? null : gradePointOf(trimmed, scheme);
            if (fromScheme.HasValue) return fromScheme;
            return MarkStatusRules.IsToken(trimmed) || string.Equals(trimmed, "F", StringComparison.OrdinalIgnoreCase)
                ? 0m
                : null;
        }

        var students = registrations
            .Select(registration => BuildStudent(
                registration,
                resultsByRegistration.GetValueOrDefault(registration.Id) ?? [],
                subjectOrder,
                genderNames,
                GradePoint,
                published,
                yearNames))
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
            ProgramCode = NullIfBlank(schedule.Program?.ProgramCode),
            SemesterNumber = schedule.SemesterInstance?.Semester?.Number,
            ExamStartDate = schedule.StartDate,
            ExamEndDate = schedule.EndDate,
            CollegeId = collegeId,
            CollegeName = college?.Name ?? $"College {collegeId.ToString(CultureInfo.InvariantCulture)}",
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
    public static List<ExamMarksLedgerSubjectDto> BuildSubjects(List<ExamSubjectResult> results) =>
        results
            .GroupBy(SubjectCode, StringComparer.OrdinalIgnoreCase)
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

    /// <param name="gradePointOf">The grade point of a grade letter; null for an unknown letter.</param>
    /// <param name="published">Published result records of the exam and college by registration number.</param>
    public static ExamMarksLedgerStudentDto BuildStudent(
        ExamRegistration registration,
        List<ExamSubjectResult> results,
        IReadOnlyDictionary<string, int> subjectOrder,
        IReadOnlyDictionary<int, string> genderNames,
        Func<string?, decimal?>? gradePointOf = null,
        IReadOnlyDictionary<string, (string? Gpa, string? Result)>? published = null,
        IReadOnlyDictionary<int, string>? yearNames = null)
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

        var intakeYearId = (ownStudent ?? admission?.StudentRegistration)?.AcademicYearId;

        // One entry per subject code: marks stored on two rows of one subject
        // (for example theory and practical apart) are put together.
        var subjects = results
            .OrderBy(esr => esr.Id)
            .GroupBy(SubjectCode, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var grade = group.Select(esr => NullIfBlank(esr.GradeLetter)).FirstOrDefault(g => g != null);
                return new ExamMarksLedgerMarksDto
                {
                    SubjectCode = group.Key,
                    Theory = group.Select(esr => esr.ObtainedMarksTheory).FirstOrDefault(m => m.HasValue),
                    Internal = group.Select(esr => esr.ObtainedMarksTheoryInternal).FirstOrDefault(m => m.HasValue),
                    Practical = group.Select(esr => esr.ObtainedMarksPractical).FirstOrDefault(m => m.HasValue),
                    TheoryStatus = group.Select(esr => esr.TheoryMarkStatus).FirstOrDefault(s => s != MarkStatus.Normal),
                    InternalStatus = group.Select(esr => esr.InternalMarkStatus).FirstOrDefault(s => s != MarkStatus.Normal),
                    PracticalStatus = group.Select(esr => esr.PracticalMarkStatus).FirstOrDefault(s => s != MarkStatus.Normal),
                    Grade = grade,
                    GradePoint = gradePointOf?.Invoke(grade),
                    LegacyGradePoint = group.Select(esr => esr.LegacyGradePoint).FirstOrDefault(p => p.HasValue),
                    CreditHours = group.Select(esr => esr.SubjectOffering?.SubjectCatalog?.CreditHours).FirstOrDefault(c => c.HasValue),
                    Remark = group.Select(esr => NullIfBlank(esr.Remarks)).FirstOrDefault(r => r != null)
                };
            })
            .OrderBy(marks => subjectOrder.GetValueOrDefault(marks.SubjectCode, int.MaxValue))
            .ThenBy(marks => marks.SubjectCode, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var remark = Remark(subjects);
        (string? Gpa, string? Result) record = default;
        var hasRecord = published != null && registrationNo.Length > 0 && published.TryGetValue(registrationNo, out record);

        return new ExamMarksLedgerStudentDto
        {
            ExamRegistrationId = registration.Id,
            RegistrationNo = registrationNo,
            FullName = fullName,
            ExamRollNo = NullIfBlank(registration.ExamRollNumber) ?? NullIfBlank(registration.SymbolNumber),
            Sgpa = ParseDecimal(registration.Sgpa),
            Gender = gender,
            Remark = remark,
            Subjects = subjects,
            PublishedSgpa = hasRecord ? NullIfBlank(record.Gpa) : null,
            StudentResult = hasRecord ? NullIfBlank(record.Result) ?? remark : remark,
            HasPublishedResult = hasRecord,
            IsLegacyForm = registration.LegacyExamRegistrationId.HasValue,
            LegacyYear = NullIfBlank(registration.LegacyYear),
            LegacyPart = NullIfBlank(registration.LegacyPart),
            LegacyResultStatus = NullIfBlank(registration.LegacyResultStatus),
            IsBack = registration.IsBack,
            IsWithHeld = registration.IsWithHeld,
            IsResultConfirmed = registration.IsResultConfirmed,
            ResultConfirmedDate = registration.ResultConfirmedDate,
            RegistrationDate = registration.RegistrationDate,
            FormRemarks = NullIfBlank(registration.Remarks),
            CenterCode = NullIfBlank(registration.ExamCenter?.College?.Code) ?? NullIfBlank(registration.ExamCenter?.Code),
            IntakeYearName = intakeYearId.HasValue ? NullIfBlank(yearNames?.GetValueOrDefault(intakeYearId.Value)) : null
        };
    }

    /// <summary>Fail when a subject failed, Pass when every subject passed, otherwise blank.</summary>
    public static string? Remark(List<ExamMarksLedgerMarksDto> subjects)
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
    public static string SubjectCode(ExamSubjectResult result) =>
        NullIfBlank(result.SubjectOffering?.SubjectCatalog?.SubjectCode)
        ?? $"#{result.SubjectOfferingId.ToString(CultureInfo.InvariantCulture)}";

    public static string ExamTypeName(int? examTypeId) => examTypeId switch
    {
        1 => "Regular",
        2 => "Partial",
        3 => "Supplementary",
        4 => "Chance",
        5 => "Special Chance",
        > 0 => examTypeId.Value.ToString(CultureInfo.InvariantCulture),
        _ => ""
    };

    private static string? GenderNameOf(int? genderId, IReadOnlyDictionary<int, string> genderNames) =>
        genderId is > 0 && genderNames.TryGetValue(genderId.Value, out var name)
            ? NullIfBlank(name)
            : null;

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static decimal? ParseDecimal(string? value) =>
        decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
}
