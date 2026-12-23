using FWU.Exam.Management.Domain.Enums;

namespace FWU.Exam.Management.Application.DTOs;

public class PublishResultsPreviewDto
{
    public int ExamScheduleId { get; set; }
    public string? ExamScheduleName { get; set; }
    public int CollegeId { get; set; }
    public string? CollegeName { get; set; }
    public string? ProgramName { get; set; }
    public string? FacultyName { get; set; }
    public string? LevelName { get; set; }
    public string? ExamTypeName { get; set; }
    public string? SemesterName { get; set; }
    public string? AcademicYearName { get; set; }
    public List<PublishResultsStudentDto> Students { get; set; } = [];
    public int TotalStudents { get; set; }
    /// <summary>
    /// Active exam forms in this schedule and college that are not published because
    /// they are pending verification, withheld or rejected.
    /// </summary>
    public int NotClearedCount { get; set; }
    /// <summary>
    /// Results already stored for this schedule and college that this system did not
    /// publish, such as results imported from the old system. Publishing deletes every
    /// result of the schedule and college, so it is refused while there are any.
    /// </summary>
    public int NotPublishedHereCount { get; set; }
    public int SubjectsCount { get; set; }

    /// <summary>
    /// Exam forms in this schedule and college whose result is confirmed (FWUEMIS
    /// <c>IsResultConfirm</c>). Their marks cannot change and the schedule cannot be
    /// republished until they are unlocked.
    /// </summary>
    public int ConfirmedCount { get; set; }

    /// <summary>Office setting (FWUEMIS IsDoubleEntry): every theory and practical mark needs an agreeing second entry before publishing.</summary>
    public bool RequiresDoubleEntry { get; set; }

    /// <summary>Subjects, over all students, whose theory or practical mark has no agreeing second entry.</summary>
    public int NotDoubleEnteredCount { get; set; }
}

public class PublishResultsStudentDto
{
    public int ExamRegistrationId { get; set; }
    public string? StudentName { get; set; }
    public string? SymbolNumber { get; set; }
    public string? RegistrationNumber { get; set; }
    public string? DateOfBirthBs { get; set; }
    public string? Sex { get; set; }
    public List<PublishResultsSubjectDto> Subjects { get; set; } = [];

    /// <summary>The GPA publishing writes, calculated from the marks.</summary>
    public decimal? GPA { get; set; }

    /// <summary>The result publishing writes, Pass or Fail, calculated from the marks.</summary>
    public string? Result { get; set; }

    /// <summary>
    /// True when a published result exists for this exam and the student's registration
    /// number. That is the result the student's marksheet shows.
    /// </summary>
    public bool IsPublished { get; set; }

    /// <summary>The GPA of the published result, as stored.</summary>
    public string? PublishedGpa { get; set; }

    /// <summary>The result of the published result, as stored.</summary>
    public string? PublishedResult { get; set; }

    /// <summary>True when the exam form's result is confirmed and locked against changes.</summary>
    public bool IsResultConfirmed { get; set; }

    public DateTime? ResultConfirmedDate { get; set; }

    /// <summary>Subjects whose stored grade differs from the grade publishing calculates from the marks.</summary>
    public int GradesDifferingFromCalculation => Subjects.Count(s => s.StoredGradeDiffers);
}

public class PublishResultsSubjectDto
{
    public int ExamSubjectResultId { get; set; }
    public int SubjectOfferingId { get; set; }
    public string? SubjectCode { get; set; }
    public string? SubjectName { get; set; }
    public int? CreditHours { get; set; }
    public float? TheoryMarks { get; set; }
    public float? InternalMarks { get; set; }
    public float? PracticalMarks { get; set; }
    public float? TotalMarks { get; set; }

    /// <summary>Why the theory mark is blank (absent, expelled, withheld); Normal when it is a number or not entered.</summary>
    public MarkStatus TheoryStatus { get; set; }

    /// <summary>Why the practical mark is blank; Normal when it is a number or not entered.</summary>
    public MarkStatus PracticalStatus { get; set; }

    /// <summary>Why the internal marks are blank; Normal when they are numbers or not entered.</summary>
    public MarkStatus InternalStatus { get; set; }

    /// <summary>
    /// The subject's combined status. When it is not Normal the grade is its token
    /// (Abs, Exp, NQ, WH), the grade point is 0 and the subject is failed.
    /// </summary>
    public MarkStatus MarkStatus { get; set; }

    /// <summary>The grade publishing calculates from the total marks. The GPA and result use it.</summary>
    public string? GradeLetter { get; set; }

    /// <summary>The grade point of <see cref="GradeLetter"/>.</summary>
    public decimal? GradePoint { get; set; }

    /// <summary>
    /// The grade stored with the subject result, from marks entry or an import. The
    /// student's marksheet shows this one.
    /// </summary>
    public string? StoredGradeLetter { get; set; }

    /// <summary>The grade point of <see cref="StoredGradeLetter"/>; null when the grading scheme does not define the letter.</summary>
    public decimal? StoredGradePoint { get; set; }

    /// <summary>Whether the grading scheme counts <see cref="StoredGradeLetter"/> as a pass; null when it does not define the letter.</summary>
    public bool? StoredGradeIsPass { get; set; }

    public bool StoredGradeDiffers =>
        !string.Equals(StoredGradeLetter?.Trim(), GradeLetter?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when every entered theory and practical mark has a confirming second entry equal
    /// to it (FWUEMIS double entry). A mark not entered, or replaced by a status, needs none.
    /// </summary>
    public bool IsDoubleEntered { get; set; } = true;
}

public class PublishResultsConfirmDto
{
    public int ExamScheduleId { get; set; }
    public int CollegeId { get; set; }
    public string PublishedBy { get; set; } = string.Empty;
}

public class PublishResultsResultDto
{
    public bool Success { get; set; }
    public int RecordsCreated { get; set; }
    public string? Message { get; set; }
}
