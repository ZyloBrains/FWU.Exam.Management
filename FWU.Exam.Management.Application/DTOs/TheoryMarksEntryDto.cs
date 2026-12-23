using FWU.Exam.Management.Domain.Enums;

namespace FWU.Exam.Management.Application.DTOs;

public class TheoryMarksPageViewModel
{
    public bool IsSuperAdmin { get; set; }
    public bool IsFacultyAdmin { get; set; }
    public List<SelectOption> Faculties { get; set; } = [];
    public List<SelectOption> Colleges { get; set; } = [];
}

public class StudentTheoryMarksRowDto
{
    public int ExamRegistrationId { get; set; }
    public int? ExamSubjectResultId { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public string RegistrationNumber { get; set; } = string.Empty;
    public string SymbolNumber { get; set; } = string.Empty;
    public string AcademicYearName { get; set; } = string.Empty;
    public float? Theory { get; set; }

    /// <summary>Why the theory mark is not a number; Normal when it is one. Clears <see cref="Theory"/> when set.</summary>
    public MarkStatus TheoryStatus { get; set; }
    public bool IsSubmitted { get; set; }
}

public class StudentTheoryMarksViewModel
{
    public int ExamScheduleId { get; set; }
    public int SubjectOfferingId { get; set; }
    public float TheoryFullMarks { get; set; }
    public float TheoryPassMarks { get; set; }
    public List<StudentTheoryMarksRowDto> Students { get; set; } = [];
}

public class TheoryMarksSaveDto
{
    public int CollegeId { get; set; }
    public int ExamScheduleId { get; set; }
    public int SubjectOfferingId { get; set; }
    public bool SubmitAll { get; set; }
    public List<StudentTheoryMarksRowDto> Students { get; set; } = [];
}
