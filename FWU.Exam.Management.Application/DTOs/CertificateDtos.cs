using FWU.Exam.Management.Domain.Enums;

namespace FWU.Exam.Management.Application.DTOs;

/// <summary>Filters of the certificate register list.</summary>
public class CertificateSearchDto
{
    public string? Search { get; set; }
    public IssuedDocumentType? DocumentType { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public bool IncludeCancelled { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

/// <summary>One row of the register list.</summary>
public class CertificateRegisterRowDto
{
    public int Id { get; set; }
    public IssuedDocumentType DocumentType { get; set; }
    public int IssueNumber { get; set; }
    public string? DocumentNumber { get; set; }
    public int StudentRegistrationId { get; set; }
    public string? RegistrationNumber { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public string? ProgramName { get; set; }
    public string? CollegeName { get; set; }
    public string? CompletionYear { get; set; }
    public decimal? Cgpa { get; set; }
    public string? Division { get; set; }
    public DateTime IssuedDate { get; set; }
    public string? IssuedDateBs { get; set; }
    public string? IssuedByUsername { get; set; }
    public int ReprintCount { get; set; }
    public bool IsReturned { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>What the office sees about a student before issuing: who they are and what their published results give.</summary>
public class CertificateStudentSummaryDto
{
    public int StudentRegistrationId { get; set; }
    public int? StudentAdmissionId { get; set; }
    public string? RegistrationNumber { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public string? StudentNameNepali { get; set; }
    public string? DateOfBirthBs { get; set; }
    public string? Gender { get; set; }
    public int? ProgramId { get; set; }
    public string? ProgramName { get; set; }
    public string? ProgramNameNepali { get; set; }
    public string? DegreeNameNepali { get; set; }
    public string? LevelName { get; set; }
    public string? LevelNameNepali { get; set; }
    public string? FacultyName { get; set; }
    public string? FacultyNameNepali { get; set; }
    public string? CollegeName { get; set; }
    public string? CollegeNameNepali { get; set; }
    public string? AcademicYearName { get; set; }

    /// <summary>Published exams, credits, CGPA and division over the latest published attempt of each subject.</summary>
    public int PublishedExams { get; set; }
    public int SubjectsCounted { get; set; }
    public decimal CreditsCounted { get; set; }
    public decimal? Cgpa { get; set; }
    public string? Division { get; set; }
    public string? DivisionNepali { get; set; }
    public bool HasFailedSubject { get; set; }

    /// <summary>The academic year of the student's latest published exam: the default completion year.</summary>
    public string? LatestPublishedAcademicYear { get; set; }

    /// <summary>Documents already issued to the student, newest first.</summary>
    public List<CertificateRegisterRowDto> IssuedDocuments { get; set; } = [];
}

/// <summary>The office's issue form.</summary>
public class IssueCertificateDto
{
    public int StudentRegistrationId { get; set; }
    public IssuedDocumentType DocumentType { get; set; }
    public string? DocumentNumber { get; set; }
    public string? DocumentNumber2 { get; set; }
    public string? DocumentNumber3 { get; set; }
    public string? CompletionYear { get; set; }
    public DateTime? IssuedDate { get; set; }
    public string? IssuedDateBs { get; set; }
    public string? Remarks { get; set; }

    /// <summary>True to issue a transcript although a counted subject is failed (a transcript of an incomplete program).</summary>
    public bool AllowIncomplete { get; set; }
}

public class CertificateActionResultDto
{
    public bool Success { get; set; }
    public string? Message { get; set; }
    public int? IssuedDocumentId { get; set; }
    public int? IssueNumber { get; set; }
}

/// <summary>Everything a printed certificate shows.</summary>
public class CertificatePrintDto
{
    public int Id { get; set; }
    public IssuedDocumentType DocumentType { get; set; }
    public int IssueNumber { get; set; }
    public string? DocumentNumber { get; set; }
    public DateTime IssuedDate { get; set; }
    public string? IssuedDateBs { get; set; }
    public int ReprintCount { get; set; }
    public bool IsActive { get; set; }
    public bool IsReturned { get; set; }

    public string UniversityName { get; set; } = string.Empty;
    public string? OfficeName { get; set; }
    public string? OfficeAddress { get; set; }
    public string? LogoPath { get; set; }
    public string? ControllerSignaturePath { get; set; }

    /// <summary>Office setting: print the Nepali names (program, degree, level, faculty, college, subjects, division) under the English ones.</summary>
    public bool PrintNepaliNames { get; set; }

    public CertificateStudentSummaryDto Student { get; set; } = new();
    public string? CompletionYear { get; set; }
    public decimal? Cgpa { get; set; }
    public string? Division { get; set; }
    public string? DivisionNepali { get; set; }
    public string? Remarks { get; set; }

    /// <summary>The published exams in order, for the transcript body.</summary>
    public List<CertificatePrintExamDto> Exams { get; set; } = [];
}

public class CertificatePrintExamDto
{
    public int ExamScheduleId { get; set; }
    public string? ExamScheduleName { get; set; }
    public string? SemesterName { get; set; }
    public int SemesterNumber { get; set; }
    public string? AcademicYearName { get; set; }
    public string? ExamTypeName { get; set; }
    public string? Sgpa { get; set; }
    public string? Result { get; set; }
    public List<CertificatePrintSubjectDto> Subjects { get; set; } = [];
}

public class CertificatePrintSubjectDto
{
    public string? SubjectCode { get; set; }
    public string? SubjectName { get; set; }
    public string? SubjectNameNepali { get; set; }
    public float? CreditHours { get; set; }
    public string? TheoryMarks { get; set; }
    public string? PracticalMarks { get; set; }
    public string? InternalMarks { get; set; }
    public string? TotalMarks { get; set; }
    public string? Grade { get; set; }
    public decimal? GradePoint { get; set; }
    public string? Remarks { get; set; }
}
