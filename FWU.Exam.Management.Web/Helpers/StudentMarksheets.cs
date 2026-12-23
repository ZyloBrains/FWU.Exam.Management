using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Web.ViewModels;

namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// Builds the marksheets a student sees on the Marksheet page and its print view.
/// A result is the student's to see only once it is published, which is when a
/// <see cref="ResultRecord"/> exists for their registration number and the exam
/// schedule. Until then the exam is listed without any marks, grades or outcome,
/// however far marks entry has got.
/// </summary>
public static class StudentMarksheets
{
    /// <summary>Shown in place of Pass or Fail while a result is not published.</summary>
    public const string NotPublished = "Not published";

    /// <param name="registration">The signed-in student's registration.</param>
    /// <param name="resultRecords">The student's published results.</param>
    /// <param name="examRegistrations">The student's exam forms, with their subject results.</param>
    /// <param name="gradePointByLetter">Grade point for each grade letter.</param>
    /// <param name="onlyExamScheduleId">When set, only that exam schedule's marksheet is built.</param>
    public static List<MarksheetViewModel> Build(
        StudentRegistration registration,
        IEnumerable<ResultRecord> resultRecords,
        List<ExamRegistration> examRegistrations,
        IReadOnlyDictionary<string, decimal> gradePointByLetter,
        int? onlyExamScheduleId = null)
    {
        var marksheets = new List<MarksheetViewModel>();

        foreach (var rr in resultRecords)
        {
            var scheduleId = rr.ExamScheduleId;
            if (scheduleId == null) continue;
            if (onlyExamScheduleId.HasValue && scheduleId.Value != onlyExamScheduleId.Value) continue;

            var semester = rr.ExamSchedule?.SemesterInstance?.Semester;

            marksheets.Add(new MarksheetViewModel
            {
                IsPublished = true,
                RegistrationNumber = rr.RegistrationNumber,
                StudentName = rr.StudentName,
                Program = rr.Program?.ProgramName,
                Faculty = rr.Program?.Faculty?.Name,
                ExamSchedule = rr.ExamSchedule?.ExamScheduleName,
                Semester = semester?.Name,
                SemesterId = semester?.Id,
                SemesterYear = semester?.Number ?? 0,
                SemesterNumber = semester?.Number ?? 0,
                Level = rr.ExamSchedule?.Level?.LevelName,
                ExamType = rr.ExamType?.Name,
                AcademicYear = rr.AcademicYear?.AcademicYearName,
                College = registration.College?.Name,
                TotalGpa = rr.Gpa,
                Result = rr.Result,
                TheoryGrade = rr.TheoryObtainedGrade,
                PracticalGrade = rr.PracticalObtainedGrade,
                SymbolNumber = rr.SymbolNumber,
                ExamScheduleId = scheduleId.Value,
                Subjects = GetSubjects(examRegistrations, scheduleId.Value, gradePointByLetter)
            });
        }

        // An exam the student sat, or has a form for, whose result is not published yet.
        // It is listed so the student can see the result is awaited, but nothing from
        // marks entry goes on it: no subjects, no grades, no GPA and no pass or fail.
        foreach (var er in examRegistrations)
        {
            if (onlyExamScheduleId.HasValue && er.ExamScheduleId != onlyExamScheduleId.Value) continue;
            if (marksheets.Any(m => m.ExamScheduleId == er.ExamScheduleId)) continue;

            var semester = er.ExamSchedule?.SemesterInstance?.Semester;

            marksheets.Add(new MarksheetViewModel
            {
                IsPublished = false,
                RegistrationNumber = registration.RegistrationNumber,
                StudentName = registration.FirstName.GetFullName(registration.MiddleName, registration.LastName),
                Program = er.ExamSchedule?.Program?.ProgramName,
                Faculty = er.ExamSchedule?.Program?.Faculty?.Name,
                AcademicYear = er.ExamSchedule?.SemesterInstance?.AcademicYear?.AcademicYearName,
                College = registration.College?.Name,
                ExamSchedule = er.ExamSchedule?.ExamScheduleName,
                Semester = semester?.Name,
                SemesterId = semester?.Id,
                SemesterYear = semester?.Number ?? 0,
                SemesterNumber = semester?.Number ?? 0,
                Level = er.ExamSchedule?.Level?.LevelName,
                ExamType = er.ExamSchedule?.ExamType?.Name,
                ExamScheduleId = er.ExamScheduleId,
                SymbolNumber = SymbolNumber(er),
                Result = NotPublished
            });
        }

        return marksheets;
    }

    private static string? SymbolNumber(ExamRegistration? er)
        => !string.IsNullOrEmpty(er?.ExamRollNumber) ? er.ExamRollNumber : er?.SymbolNumber;

    private static List<MarksheetSubjectViewModel> GetSubjects(
        List<ExamRegistration> examRegistrations,
        int examScheduleId,
        IReadOnlyDictionary<string, decimal> gradePointByLetter)
    {
        var results = examRegistrations
            .Where(er => er.ExamScheduleId == examScheduleId)
            .SelectMany(er => er.ExamSubjectResults ?? Enumerable.Empty<ExamSubjectResult>())
            .Where(esr => esr.IsActive)
            .GroupBy(esr => esr.SubjectOfferingId)
            .Select(g => g.OrderByDescending(esr => esr.Id).First())
            .ToList();

        if (results.Count == 0) return new();

        return results
            .Select(esr =>
            {
                var gradeLetter = esr.GradeLetter?.Trim().ToUpperInvariant();
                // FWUEMIS: Abs, Exp, NQ and WH are failed subjects. The token is shown
                // in its own casing, not upper-cased like a grade.
                var isToken = esr.MarkStatus != MarkStatus.Normal || MarkStatusRules.IsToken(gradeLetter);
                if (isToken && MarkStatusRules.TryParse(gradeLetter, out var tokenStatus) && tokenStatus != MarkStatus.Normal)
                    gradeLetter = MarkStatusRules.Token(tokenStatus);
                else if (isToken && esr.MarkStatus != MarkStatus.Normal)
                    gradeLetter = MarkStatusRules.Token(esr.MarkStatus);
                var isFailed = isToken || gradeLetter is "F" or "NG";
                var isSubmitted = esr.IsSubmitted;
                var hasGrade = !string.IsNullOrEmpty(gradeLetter);

                var creditHours = esr.SubjectOffering?.SubjectCatalog?.CreditHours;
                var gradeValue = hasGrade && gradePointByLetter.TryGetValue(gradeLetter!, out var gradeValueRaw)
                    ? gradeValueRaw
                    : (decimal?)null;
                var gradePoint = gradeValue.HasValue
                    ? (creditHours.HasValue ? gradeValue.Value * creditHours.Value : gradeValue.Value)
                    : (decimal?)null;

                var theoryLetter = esr.GradeLetterTheory?.Trim().ToUpperInvariant();
                var practicalLetter = esr.GradeLetterPractical?.Trim().ToUpperInvariant();
                var theoryGv = !string.IsNullOrEmpty(theoryLetter) && gradePointByLetter.TryGetValue(theoryLetter, out var tv) ? tv : (decimal?)null;
                var practicalGv = !string.IsNullOrEmpty(practicalLetter) && gradePointByLetter.TryGetValue(practicalLetter, out var pv) ? pv : (decimal?)null;

                return new MarksheetSubjectViewModel
                {
                    ExamSubjectResultId = esr.Id,
                    SubjectName = esr.SubjectOffering?.SubjectCatalog?.SubjectName,
                    SubjectCode = esr.SubjectOffering?.SubjectCatalog?.SubjectCode,
                    CreditHours = creditHours,
                    TheoryMarks = esr.ObtainedMarksTheory,
                    PracticalMarks = esr.ObtainedMarksPractical,
                    InternalMarks = esr.ObtainedMarksTheoryInternal,
                    TotalMarks = esr.ObtainedMarks,
                    Grade = gradeLetter,
                    GradeValue = gradeValue,
                    GradePoint = gradePoint,
                    TheoryGrade = theoryLetter,
                    TheoryGradePoint = theoryGv,
                    PracticalGrade = practicalLetter,
                    PracticalGradePoint = practicalGv,
                    IsPassed = hasGrade && !isFailed,
                    Status = !hasGrade ? "Pending"
                        : isSubmitted && isFailed ? "Fail"
                        : isSubmitted && !isFailed ? "Pass"
                        : "Pending"
                };
            })
            .OrderBy(s => s.SubjectName)
            .ToList();
    }
}
