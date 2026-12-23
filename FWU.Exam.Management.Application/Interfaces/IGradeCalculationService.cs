using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Subjects;

namespace FWU.Exam.Management.Application.Interfaces;

public interface IGradeCalculationService
{
    Domain.Entities.GradingScheme? ResolveSchemeForProgram(int programId, int? academicYearId = null);
    GradeResult CalculateGrade(float totalMarks, SubjectOffering subjectOffering, Domain.Entities.GradingScheme? gradingScheme = null);
    GradeResult CalculateTheoryGrade(float? theoryMarks, float? theoryInternalMarks, SubjectOffering offering, Domain.Entities.GradingScheme? gradingScheme = null);
    GradeResult CalculatePracticalGrade(float? practicalMarks, SubjectOffering offering, Domain.Entities.GradingScheme? gradingScheme = null);
    decimal? GetGradePointValue(string gradeLetter, Domain.Entities.GradingScheme gradingScheme);
    bool IsStudentPassing(float? theoryMarks, float? practicalMarks, SubjectOffering offering, bool isSupplementary = false);

    /// <summary>
    /// The same rule as the marks overload, and false as soon as any component carries a
    /// mark status (absent, expelled, not qualified, withheld).
    /// </summary>
    bool IsStudentPassing(ExamSubjectResult result, SubjectOffering offering, bool isSupplementary = false);

    /// <summary>
    /// The FWUEMIS component rule: theory, practical and internal marks must each reach
    /// their own pass mark. A component not yet entered is not judged.
    /// </summary>
    bool IsStudentPassing(float? theoryMarks, float? practicalMarks, float? theoryInternalMarks, SubjectOffering offering, bool isSupplementary = false);

    /// <summary>The grade a failed subject gets: the scheme's lowest failing band, or F with 0 points.</summary>
    GradeResult FailingGrade(Domain.Entities.GradingScheme? gradingScheme);
    float CalculateTotalMarks(float? theory, float? practical, float? theoryInternal, float? practicalInternal);
    void AssignGrades(ExamSubjectResult result, SubjectOffering offering, bool isSupplementary = false);
}
