using FWU.Exam.Management.Domain.Enums;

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

    /// <summary>The program's code (for example L092), which the core system shares.</summary>
    public string? ProgramCode { get; set; }

    /// <summary>The number of the exam's semester (1 to 10); null when the exam names none.</summary>
    public int? SemesterNumber { get; set; }

    public DateOnly? ExamStartDate { get; set; }
    public DateOnly? ExamEndDate { get; set; }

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

    /// <summary>Pass or Fail of the published result record when there is one, else <see cref="Remark"/>.</summary>
    public string? StudentResult { get; set; }

    /// <summary>The SGPA of the published result record, as stored; null while unpublished.</summary>
    public string? PublishedSgpa { get; set; }

    /// <summary>The exam has a published result record for this student.</summary>
    public bool HasPublishedResult { get; set; }

    // ---- The exam form's own fields, written to the core system file (CoreSystemMarksExporter).

    /// <summary>The form was carried over from FWUEMIS: its dates are Nepal time as stored, not UTC.</summary>
    public bool IsLegacyForm { get; set; }

    /// <summary>The year (I to V) and part (I or II) FWUEMIS recorded on the form; null for forms made here.</summary>
    public string? LegacyYear { get; set; }
    public string? LegacyPart { get; set; }

    /// <summary>The result FWUEMIS recorded on the form (Pass, Fail, DNS); null for forms made here.</summary>
    public string? LegacyResultStatus { get; set; }

    public bool IsBack { get; set; }
    public bool IsWithHeld { get; set; }
    public bool IsResultConfirmed { get; set; }
    public DateTime? ResultConfirmedDate { get; set; }
    public DateTime? RegistrationDate { get; set; }
    public string? FormRemarks { get; set; }

    /// <summary>The code of the exam centre the form is assigned to; null when it has none.</summary>
    public string? CenterCode { get; set; }

    /// <summary>The academic year the student was registered in (the core system's batch); null when unknown.</summary>
    public string? IntakeYearName { get; set; }

    public ExamMarksLedgerMarksDto? For(string subjectCode) =>
        Subjects.FirstOrDefault(m => string.Equals(m.SubjectCode, subjectCode, StringComparison.OrdinalIgnoreCase));

    /// <summary>Sum of the subject totals; null while no mark has been entered.</summary>
    public float? Total => Subjects.Any(m => m.HasAnyMarks)
        ? Subjects.Sum(m => m.Total ?? 0f)
        : null;

    /// <summary>Credit hours of the subjects that carry a grade point and credits (FWUEMIS TotalCrHr); null when none.</summary>
    public decimal? TotalCredits => Subjects.Any(m => m.GradeValue.HasValue)
        ? Subjects.Where(m => m.GradeValue.HasValue).Sum(m => (decimal)m.CreditHours!.Value)
        : null;

    /// <summary>Sum of credit × grade point over the same subjects (FWUEMIS TotalGV); null when none.</summary>
    public decimal? TotalGradeValue => Subjects.Any(m => m.GradeValue.HasValue)
        ? Subjects.Where(m => m.GradeValue.HasValue).Sum(m => m.GradeValue!.Value)
        : null;

    /// <summary>The FWUEMIS SGPA from the ledger itself: total grade value over total credits, two places.</summary>
    public decimal? ComputedSgpa => TotalCredits > 0 && TotalGradeValue.HasValue
        ? Math.Round(TotalGradeValue.Value / TotalCredits.Value, 2, MidpointRounding.AwayFromZero)
        : null;
}

/// <summary>A student's marks in one subject. Null means not entered.</summary>
public class ExamMarksLedgerMarksDto
{
    public string SubjectCode { get; set; } = string.Empty;
    public float? Theory { get; set; }
    public float? Internal { get; set; }
    public float? Practical { get; set; }

    /// <summary>Why the theory cell is blank; Normal when it holds a number or nothing was entered.</summary>
    public MarkStatus TheoryStatus { get; set; }

    /// <summary>Why the internal cell is blank; Normal when it holds a number or nothing was entered.</summary>
    public MarkStatus InternalStatus { get; set; }

    /// <summary>Why the practical cell is blank; Normal when it holds a number or nothing was entered.</summary>
    public MarkStatus PracticalStatus { get; set; }

    /// <summary>The theory cell as printed: the number, the token (Abs, Exp, WH), or blank.</summary>
    public string TheoryText => CellText(Theory, TheoryStatus);

    /// <summary>The internal cell as printed: the number, the token, or blank.</summary>
    public string InternalText => CellText(Internal, InternalStatus);

    /// <summary>The practical cell as printed: the number, the token, or blank.</summary>
    public string PracticalText => CellText(Practical, PracticalStatus);

    private static string CellText(float? value, MarkStatus status) =>
        status != MarkStatus.Normal
            ? Domain.Constants.MarkStatusRules.Token(status) ?? ""
            : value.HasValue ? value.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "";

    public string? Grade { get; set; }

    /// <summary>The grade point of <see cref="Grade"/> under the exam's grading scheme; 0 for F and the mark tokens.</summary>
    public decimal? GradePoint { get; set; }

    /// <summary>
    /// The grade point FWUEMIS recorded on a row carried over from it (its table grades
    /// by the mark, so it is finer than the letter's point); null on rows made here.
    /// </summary>
    public decimal? LegacyGradePoint { get; set; }

    /// <summary>The subject's credit hours, from its catalogue entry.</summary>
    public float? CreditHours { get; set; }

    /// <summary>Credit × grade point (FWUEMIS GV), two places; null until both are known.</summary>
    public decimal? GradeValue => GradePoint.HasValue && CreditHours.HasValue
        ? Math.Round(GradePoint.Value * (decimal)CreditHours.Value, 2, MidpointRounding.AwayFromZero)
        : null;

    /// <summary>The stored subject result (Pass/Fail), used for the student's remark.</summary>
    public string? Remark { get; set; }

    /// <summary>A number or a status token was entered for at least one component.</summary>
    public bool HasAnyMarks => Theory.HasValue || Internal.HasValue || Practical.HasValue
        || TheoryStatus != MarkStatus.Normal || InternalStatus != MarkStatus.Normal || PracticalStatus != MarkStatus.Normal;

    /// <summary>PR + IR + TH, as the import checks it; null while no mark has been entered.</summary>
    public float? Total => HasAnyMarks
        ? (Practical ?? 0f) + (Internal ?? 0f) + (Theory ?? 0f)
        : null;
}
