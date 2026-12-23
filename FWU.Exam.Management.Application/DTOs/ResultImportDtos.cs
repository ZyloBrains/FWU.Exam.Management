using FWU.Exam.Management.Domain.Enums;

namespace FWU.Exam.Management.Application.DTOs;

/// <summary>
/// Canonical column contract for the result import workbook. The order here is
/// also the order written by the template and export builders.
/// </summary>
public static class ResultImportHeaders
{
    public const string RegistrationNo = "RegistrationNo";
    public const string StudentAdmissionID = "StudentAdmissionID";
    public const string FullName = "FullName";
    public const string AcademicYearID = "AcademicYearID";
    public const string Year = "Year";
    public const string Part = "Part";
    public const string ExamTypeID = "ExamTypeID";
    public const string SubjectCode = "SubjectCode";
    public const string SubjectName = "SubjectName";
    public const string CreditHour = "CreditHour";
    public const string TheoryFullMark = "TheoryFullMark";
    public const string PracticalFullMark = "PracticalFullMark";
    public const string InternalFullMark = "InternalFullMark";
    public const string TheoryPassMark = "TheoryPassMark";
    public const string PracticalPassMark = "PracticalPassMark";
    public const string InternalPassMark = "InternalPassMark";
    public const string TheoryMarks = "TheoryMarks";
    public const string PracticalMarks = "PracticalMarks";
    public const string InternalMarks = "InternalMarks";
    public const string GradeLetter = "GradeLetter";
    public const string GradePoint = "GradePoint";
    public const string Sgpa = "SGPA";
    public const string ResultStatus = "ResultStatus";
    public const string ExamRollNo = "ExamRollNo";
    public const string ExamRollNoCoding = "ExamRollNoCoding";
    public const string CollegeID = "CollegeID";
    public const string ProgramID = "ProgramID";
    public const string LevelID = "LevelID";

    public static readonly string[] All =
    [
        RegistrationNo,
        StudentAdmissionID,
        FullName,
        AcademicYearID,
        Year,
        Part,
        ExamTypeID,
        SubjectCode,
        SubjectName,
        CreditHour,
        TheoryFullMark,
        PracticalFullMark,
        InternalFullMark,
        TheoryPassMark,
        PracticalPassMark,
        InternalPassMark,
        TheoryMarks,
        PracticalMarks,
        InternalMarks,
        GradeLetter,
        GradePoint,
        Sgpa,
        ResultStatus,
        ExamRollNo,
        ExamRollNoCoding,
        CollegeID,
        ProgramID,
        LevelID
    ];
}

/// <summary>
/// Canonical column contract for the wide, per-student result export layout.
/// One row per student; each <c>SUBn</c> block expands into a separate result row.
/// </summary>
public static class ResultImportWideHeaders
{
    /// <summary>Columns that must be present in every wide workbook.</summary>
    public static readonly string[] Required = BuildRequired();

    /// <summary>Columns that may be present and are parsed when supplied, but are not required.</summary>
    public static readonly string[] Optional = new[]
    {
        "Student Admission ID", "Academic Year ID", "Year", "Part",
        "College ID", "Program ID", "Level ID"
    };

    /// <summary>All recognised wide columns (required + optional).</summary>
    public static readonly string[] All = BuildAll();

    private static string[] BuildRequired()
    {
        var list = new List<string>
        {
            "SN", "Code", "Registration No", "Student Name", "Type", "Exam Roll No"
        };

        for (var n = 1; n <= 10; n++)
        {
            list.Add($"SUB{n}");
            list.Add($"PR{n}");
            list.Add($"IR{n}");
            list.Add($"TH{n}");
            list.Add($"T{n}");
            list.Add($"G{n}");
        }

        for (var n = 11; n <= 12; n++)
        {
            list.Add($"SUB{n}");
            list.Add($"PR{n}");
            list.Add($"IR{n}");
            list.Add($"EM{n}");
            list.Add($"TH{n}");
            list.Add($"Diff{n}");
            list.Add($"ID{n}");
            list.Add($"T{n}");
            list.Add($"G{n}");
        }

        list.AddRange(new[] { "Total", "SGPA", "Remark", "IsResultConfirm", "Gender" });
        return list.ToArray();
    }

    private static string[] BuildAll()
    {
        var list = new List<string>(Required);
        list.AddRange(Optional);
        return list.ToArray();
    }
}

/// <summary>Validation stages reported back to the upload UI.</summary>
public static class ResultImportStages
{
    public const string Columns = "Columns";
    public const string Rows = "Rows";
    public const string Data = "Data";
}

public class ResultImportPageViewModel
{
    public bool IsSuperAdmin { get; set; }
    public bool IsFacultyAdmin { get; set; }

    /// <summary>
    /// True when the user may ask the import to create exam forms for students
    /// who have none on a finished exam (super admin and faculty admin only).
    /// </summary>
    public bool CanCreateExamForms { get; set; }

    public List<SelectOption> Faculties { get; set; } = [];
    public List<SelectOption> Colleges { get; set; } = [];
}

/// <summary>A single row/column scoped validation problem.</summary>
public class ResultImportRowErrorDto
{
    public int? Row { get; set; }
    public string? Column { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? Value { get; set; }

    /// <summary>Which validation stage produced this problem (see <see cref="ResultImportStages"/>).</summary>
    public string Stage { get; set; } = ResultImportStages.Data;
}

/// <summary>Progress notification streamed while a workbook is validated.</summary>
public class ResultImportProgressDto
{
    public string Stage { get; set; } = ResultImportStages.Columns;

    /// <summary>Overall completion percentage, 0-100.</summary>
    public int Percent { get; set; }

    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// Parsed and database-validated result row. Identity values are kept for
/// display/audit only; commit uses the resolved <see cref="ExamRegistrationId"/>.
/// </summary>
public class ResultImportRowDto
{
    public int ExcelRow { get; set; }

    public string RegistrationNo { get; set; } = string.Empty;
    public int StudentAdmissionId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public int? AcademicYearId { get; set; }
    public int Year { get; set; }
    public int Part { get; set; }
    public int? ExamTypeId { get; set; }
    public string SubjectCode { get; set; } = string.Empty;
    public string SubjectName { get; set; } = string.Empty;
    public int CreditHour { get; set; }
    public float? TheoryFullMark { get; set; }
    public float? PracticalFullMark { get; set; }
    public float? InternalFullMark { get; set; }
    public float? TheoryPassMark { get; set; }
    public float? PracticalPassMark { get; set; }
    public float? InternalPassMark { get; set; }
    public float? TheoryMarks { get; set; }
    public float? PracticalMarks { get; set; }
    public float? InternalMarks { get; set; }

    /// <summary>The token read in the theory mark cell (Abs, Exp, WH); Normal when the cell is a number or blank.</summary>
    public MarkStatus TheoryStatus { get; set; }

    /// <summary>The token read in the practical mark cell (Abs, NQ, WH); Normal when the cell is a number or blank.</summary>
    public MarkStatus PracticalStatus { get; set; }

    /// <summary>The token read in the internal mark cell (Abs, NQ, WH); Normal when the cell is a number or blank.</summary>
    public MarkStatus InternalStatus { get; set; }

    /// <summary>The subject's status from the three cells, by the FWUEMIS precedence.</summary>
    public MarkStatus CombinedStatus => Domain.Constants.MarkStatusRules.Combine(TheoryStatus, PracticalStatus, InternalStatus);

    public string GradeLetter { get; set; } = string.Empty;
    public decimal? GradePoint { get; set; }
    public decimal? Sgpa { get; set; }
    public string? ResultStatus { get; set; }
    public string? ExamRollNo { get; set; }
    public long? ExamRollNoCoding { get; set; }
    public int? CollegeId { get; set; }
    public int? ProgramId { get; set; }
    public int? LevelId { get; set; }

    /// <summary>
    /// The exam form the row belongs to. Negative while the form does not exist
    /// yet (see <see cref="CreatesExamForm"/>); the commit replaces it with the
    /// id of the form it creates.
    /// </summary>
    public int ExamRegistrationId { get; set; }
    public int ExamScheduleId { get; set; }
    public int SubjectOfferingId { get; set; }
    public bool ExistingResult { get; set; }

    /// <summary>
    /// True when the stored result already holds the marks and the grade of this
    /// row. The commit writes no result for it; it still attaches the student to
    /// the exam form when the form names none.
    /// </summary>
    public bool AlreadyImported { get; set; }

    /// <summary>
    /// The student the row belongs to, found by the registration number or the
    /// admission id in the workbook. Null when the system has no such student.
    /// </summary>
    public int? StudentRegistrationId { get; set; }

    /// <summary>True when the student has no exam form for this exam and the commit creates one.</summary>
    public bool CreatesExamForm { get; set; }

    /// <summary>True when the exam form exists but names no student, and the commit attaches the student to it.</summary>
    public bool LinksStudent { get; set; }

    /// <summary>True when this row came from the wide per-student layout, which does not carry academic year / exam type columns.</summary>
    public bool IsWide { get; set; }

    /// <summary>
    /// True when two or more subject blocks with the same subject code in one
    /// wide student row were merged into this row. The grade is recomputed from
    /// the merged marks instead of being compared with the workbook letter.
    /// </summary>
    public bool MergedDuplicateBlocks { get; set; }

    /// <summary>
    /// The college code of the wide layout's <c>Code</c> column (for example
    /// "SCH016"). On import it picks the student's form at that college when
    /// the same roll matches forms at more than one; a code that matches none
    /// is ignored. On export it is the code of the form's college.
    /// </summary>
    public string? CollegeCode { get; set; }

    /// <summary>The student's gender, for the wide layout's <c>Gender</c> column. Export only.</summary>
    public string? Gender { get; set; }
}

public class ResultImportValidationResultDto
{
    public bool Success { get; set; }
    public string? Token { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }

    /// <summary>
    /// True when no schedule/subject was selected and every row was resolved
    /// from its own student registration and subject code.
    /// </summary>
    public bool AutoResolved { get; set; }

    public int ExamScheduleId { get; set; }
    public int SubjectOfferingId { get; set; }
    public int? CollegeId { get; set; }
    public string ExamScheduleName { get; set; } = string.Empty;
    public string AcademicYearName { get; set; } = string.Empty;
    public string LevelName { get; set; } = string.Empty;
    public string ProgramName { get; set; } = string.Empty;
    public string SemesterName { get; set; } = string.Empty;
    public string ExamTypeName { get; set; } = string.Empty;
    public string SubjectCode { get; set; } = string.Empty;
    public string SubjectName { get; set; } = string.Empty;

    /// <summary>Human-readable scope label for the validation summary.</summary>
    public string ContextSummary { get; set; } = string.Empty;

    public int TotalRows { get; set; }
    public int ValidRows { get; set; }
    public int InvalidRows { get; set; }
    public int ExistingRows { get; set; }

    /// <summary>
    /// Rows whose stored result already holds the same marks and grade. The
    /// commit writes no result for them.
    /// </summary>
    public int AlreadyImportedRows { get; set; }

    public bool AllowUpdate { get; set; }

    /// <summary>True when the upload asked for missing exam forms to be created.</summary>
    public bool CreateMissingForms { get; set; }

    /// <summary>Students in the workbook that were found in the system.</summary>
    public int StudentsMatched { get; set; }

    /// <summary>Exam forms that already name their student.</summary>
    public int FormsAlreadyLinked { get; set; }

    /// <summary>Exam forms that name no student yet; the commit attaches the student.</summary>
    public int FormsToLink { get; set; }

    /// <summary>Exam forms the commit creates, each with its student attached.</summary>
    public int FormsToCreate { get; set; }

    /// <summary>Exam forms whose student could not be found, so they stay without a student.</summary>
    public int FormsWithoutStudent { get; set; }

    public List<ResultImportRowErrorDto> Errors { get; set; } = [];
    public List<ResultImportRowDto> Rows { get; set; } = [];

    /// <summary>
    /// The exam forms the commit will create. Kept on the server; the page gets
    /// the count in <see cref="FormsToCreate"/>.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<ResultImportNewFormDto> NewForms { get; set; } = [];

    /// <summary>
    /// Existing exam forms (by id) and the student each one gets attached to.
    /// Kept on the server; the page gets the count in <see cref="FormsToLink"/>.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Dictionary<int, int> StudentLinks { get; set; } = [];
}

/// <summary>
/// An exam form that does not exist yet and that the commit creates for a
/// student, so the imported results belong to that student.
/// </summary>
public class ResultImportNewFormDto
{
    /// <summary>Negative placeholder used by the rows until the form has a real id.</summary>
    public int TemporaryId { get; set; }

    /// <summary>The office the exam belongs to; the form belongs to the same one.</summary>
    public int TenantId { get; set; }

    public int StudentRegistrationId { get; set; }
    public int ExamScheduleId { get; set; }
    public int CollegeId { get; set; }
    public int AcademicYearId { get; set; }
    public int ProgramId { get; set; }
    public int? SemesterEnrollmentId { get; set; }
    public string ExamRollNo { get; set; } = string.Empty;
    public long? ExamRollNoCoding { get; set; }
    public bool IsSupplementary { get; set; }
}

public class ResultImportCommitResultDto
{
    public bool Success { get; set; }
    public int CreatedCount { get; set; }
    public int UpdatedCount { get; set; }

    /// <summary>Rows left as they were, because the stored result already held the same marks and grade.</summary>
    public int UnchangedCount { get; set; }

    /// <summary>Exam forms created for students who had none.</summary>
    public int FormsCreatedCount { get; set; }

    /// <summary>Existing exam forms that got their student attached.</summary>
    public int FormsLinkedCount { get; set; }

    /// <summary>Id of the dedicated import-history batch that stored this upload.</summary>
    public int? ImportBatchId { get; set; }

    /// <summary>Human-readable reference of the import-history batch.</summary>
    public string? BatchReference { get; set; }

    public string Message { get; set; } = string.Empty;
    public List<ResultImportRowErrorDto> Errors { get; set; } = [];
}
