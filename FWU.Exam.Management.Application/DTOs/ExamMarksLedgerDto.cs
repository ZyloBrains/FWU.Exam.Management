namespace FWU.Exam.Management.Application.DTOs;

/// <summary>
/// Every student's marks for one exam at one college: the data behind the
/// exam marks export. The Excel file writes it in the result import layout,
/// the PDF as a ledger; both come from this one object, so they always agree.
/// A mark that has not been entered stays null and is shown as a blank cell.
/// </summary>
public class ExamMarksLedgerDto
{
    public int ExamScheduleId { get; set; }
    public string ExamScheduleName { get; set; } = string.Empty;
    public int ExamTypeId { get; set; }
    public string ExamTypeName { get; set; } = string.Empty;
    public string AcademicYearName { get; set; } = string.Empty;
    public string LevelName { get; set; } = string.Empty;
    public string ProgramName { get; set; } = string.Empty;
    public string SemesterName { get; set; } = string.Empty;

    public int CollegeId { get; set; }
    public string CollegeName { get; set; } = string.Empty;
    public string? CollegeCode { get; set; }

    public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Every subject any student of the exam sits, in the exam's subject order.</summary>
    public List<ExamMarksLedgerSubjectDto> Subjects { get; set; } = [];

    /// <summary>Students in exam roll number order.</summary>
    public List<ExamMarksLedgerStudentDto> Students { get; set; } = [];

    /// <summary>Subjects, over all students, for which no mark at all has been entered.</summary>
    public int SubjectsWithoutMarks => Students.Sum(s => s.Subjects.Count(m => !m.HasAnyMarks));

    /// <summary>Subjects, over all students, the students sit.</summary>
    public int SubjectEntries => Students.Sum(s => s.Subjects.Count);

    /// <summary>
    /// File name without extension; the caller still cleans it for the download.
    /// Exam names usually end with the college code already, so it is not repeated.
    /// </summary>
    public string FileBaseName
    {
        get
        {
            var college = string.IsNullOrWhiteSpace(CollegeCode)
                ? $"College{CollegeId.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
                : CollegeCode;

            return ExamScheduleName.Contains(college, StringComparison.OrdinalIgnoreCase)
                ? $"Marks_{ExamScheduleName}"
                : $"Marks_{ExamScheduleName}_{college}";
        }
    }
}

/// <summary>An exam marks export ready to download.</summary>
public sealed record ExamMarksExportFile(byte[] Content, string FileBaseName);

/// <summary>
/// An exam a college has students in, for the export's academic year, level and
/// exam lists. Finished exams are included: an exam stops being active when its
/// application window closes, long before the marks are in.
/// </summary>
public class ExamMarksExportExamOptionDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int AcademicYearId { get; set; }
    public string AcademicYearName { get; set; } = string.Empty;
    public int LevelId { get; set; }
    public string LevelName { get; set; } = string.Empty;
}

/// <summary>A subject column of the ledger.</summary>
public class ExamMarksLedgerSubjectDto
{
    public string SubjectCode { get; set; } = string.Empty;
    public string SubjectName { get; set; } = string.Empty;

    /// <summary>The subject has theory marks (TH), from the offering or from a stored mark.</summary>
    public bool HasTheory { get; set; }

    /// <summary>The subject has internal marks (IR), from the offering or from a stored mark.</summary>
    public bool HasInternal { get; set; }

    /// <summary>The subject has practical marks (PR), from the offering or from a stored mark.</summary>
    public bool HasPractical { get; set; }

    public float? TheoryFullMark { get; set; }
    public float? InternalFullMark { get; set; }
    public float? PracticalFullMark { get; set; }
}

/// <summary>One student (one exam form) of the ledger.</summary>
public class ExamMarksLedgerStudentDto
{
    public int ExamRegistrationId { get; set; }
    public string RegistrationNo { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? ExamRollNo { get; set; }
    public decimal? Sgpa { get; set; }

    /// <summary>The student's gender (Male, Female, ...); null when the form names no student.</summary>
    public string? Gender { get; set; }

    /// <summary>
    /// Fail when a subject's stored result is Fail, Pass when every subject's is
    /// Pass, otherwise blank (for example while marks are still missing).
    /// </summary>
    public string? Remark { get; set; }

    /// <summary>The subjects the student sits, in the exam's subject order.</summary>
    public List<ExamMarksLedgerMarksDto> Subjects { get; set; } = [];

    public ExamMarksLedgerMarksDto? For(string subjectCode) =>
        Subjects.FirstOrDefault(m => string.Equals(m.SubjectCode, subjectCode, StringComparison.OrdinalIgnoreCase));

    /// <summary>Sum of the subject totals; null while no mark has been entered.</summary>
    public float? Total => Subjects.Any(m => m.HasAnyMarks)
        ? Subjects.Sum(m => m.Total ?? 0f)
        : null;
}

/// <summary>A student's marks in one subject. Null means not entered.</summary>
public class ExamMarksLedgerMarksDto
{
    public string SubjectCode { get; set; } = string.Empty;
    public float? Theory { get; set; }
    public float? Internal { get; set; }
    public float? Practical { get; set; }
    public string? Grade { get; set; }

    /// <summary>The stored subject result (Pass/Fail), used for the student's remark.</summary>
    public string? Remark { get; set; }

    public bool HasAnyMarks => Theory.HasValue || Internal.HasValue || Practical.HasValue;

    /// <summary>PR + IR + TH, as the import checks it; null while no mark has been entered.</summary>
    public float? Total => HasAnyMarks
        ? (Practical ?? 0f) + (Internal ?? 0f) + (Theory ?? 0f)
        : null;
}
