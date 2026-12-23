using FWU.Exam.Management.Domain.Enums;

namespace FWU.Exam.Management.Application.DTOs;

/// <summary>
/// Rows that exist more than once under a key the system now keeps unique for new rows:
/// an active exam form per student and exam, an active result per form and subject, an
/// active admit card per form, and an enrolment per admission and semester instance.
/// Each row carries the key it shares, so a screen can show the rows of one key together.
/// The report only reads; what to do with each pair is the exam office's decision.
/// </summary>
public class DuplicateRecordsReportDto
{
    public List<DuplicateExamFormDto> ExamForms { get; set; } = [];
    public List<DuplicateSubjectResultDto> SubjectResults { get; set; } = [];
    public List<DuplicateAdmitCardDto> AdmitCards { get; set; } = [];
    public List<DuplicateEnrollmentDto> Enrollments { get; set; } = [];

    public int ExamFormGroups => ExamForms.Select(r => r.GroupKey).Distinct().Count();
    public int SubjectResultGroups => SubjectResults.Select(r => r.GroupKey).Distinct().Count();
    public int AdmitCardGroups => AdmitCards.Select(r => r.GroupKey).Distinct().Count();
    public int EnrollmentGroups => Enrollments.Select(r => r.GroupKey).Distinct().Count();

    /// <summary>Rows beyond the first of each key: what a clean database would not hold.</summary>
    public int ExtraRows =>
        (ExamForms.Count - ExamFormGroups) + (SubjectResults.Count - SubjectResultGroups)
        + (AdmitCards.Count - AdmitCardGroups) + (Enrollments.Count - EnrollmentGroups);

    public bool IsEmpty => ExamForms.Count == 0 && SubjectResults.Count == 0
        && AdmitCards.Count == 0 && Enrollments.Count == 0;
}

public class DuplicateExamFormDto
{
    public string GroupKey { get; set; } = "";
    public int Id { get; set; }
    public int StudentRegistrationId { get; set; }
    public string? RegistrationNumber { get; set; }
    public string? StudentName { get; set; }
    public int ExamScheduleId { get; set; }
    public string? ExamScheduleName { get; set; }
    public string? CollegeName { get; set; }
    public RegistrationStatus Status { get; set; }
    public string? SymbolNumber { get; set; }
    public DateTime? RegistrationDate { get; set; }
    public bool HasAdmitCard { get; set; }
    public int ResultCount { get; set; }
}

public class DuplicateSubjectResultDto
{
    public string GroupKey { get; set; } = "";
    public int Id { get; set; }
    public int ExamRegistrationId { get; set; }
    public string? SymbolNumber { get; set; }
    public string? ExamScheduleName { get; set; }
    public int SubjectOfferingId { get; set; }
    public string? SubjectCode { get; set; }
    public string? SubjectName { get; set; }
    public float? TheoryMarks { get; set; }
    public float? PracticalMarks { get; set; }
    public string? GradeLetter { get; set; }
    public bool IsSubmitted { get; set; }
}

public class DuplicateAdmitCardDto
{
    public string GroupKey { get; set; } = "";
    public int Id { get; set; }
    public int ExamRegistrationId { get; set; }
    public string? AdmitCardNumber { get; set; }
    public string? ExamScheduleName { get; set; }
    public string? RegistrationNumber { get; set; }
    public string? ExamRollNo { get; set; }
    public DateTime GeneratedDate { get; set; }
    public bool IsDownloaded { get; set; }
}

public class DuplicateEnrollmentDto
{
    public string GroupKey { get; set; } = "";
    public int Id { get; set; }
    public int StudentAdmissionId { get; set; }
    public string? StudentName { get; set; }
    public string? RegistrationNumber { get; set; }
    public int SemesterInstanceId { get; set; }
    public string? SemesterName { get; set; }
    public string? AcademicYearName { get; set; }
    public string? ProgramName { get; set; }
    public string? EnrollmentStatus { get; set; }
    public DateTime EnrolledDate { get; set; }
}
