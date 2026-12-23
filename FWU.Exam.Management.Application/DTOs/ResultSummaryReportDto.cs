namespace FWU.Exam.Management.Application.DTOs;

/// <summary>Filters of the result summary report (FWUEMIS VwResultSummary). Every filter is optional.</summary>
public class ResultSummaryFilterDto
{
    public int? AcademicYearId { get; set; }
    public int? LevelId { get; set; }
    public int? FacultyId { get; set; }
    public int? ProgramId { get; set; }
    public int? ExamTypeId { get; set; }
    public int? CollegeId { get; set; }
    public int? SemesterId { get; set; }
}

/// <summary>
/// One line of the result summary: an exam schedule at one college. Appeared, passed and
/// failed count the published result records; pending counts cleared exam forms that have
/// no published result yet.
/// </summary>
public class ResultSummaryRowDto
{
    public int ExamScheduleId { get; set; }
    public string ExamScheduleName { get; set; } = string.Empty;
    public string AcademicYearName { get; set; } = string.Empty;
    public string LevelName { get; set; } = string.Empty;
    public string FacultyName { get; set; } = string.Empty;
    public string ProgramName { get; set; } = string.Empty;
    public string SemesterName { get; set; } = string.Empty;
    public int SemesterNumber { get; set; }
    public string ExamTypeName { get; set; } = string.Empty;
    public int CollegeId { get; set; }
    public string CollegeCode { get; set; } = string.Empty;
    public string CollegeName { get; set; } = string.Empty;

    /// <summary>Cleared exam forms (verified, not withheld or rejected).</summary>
    public int Forms { get; set; }

    /// <summary>Published result records.</summary>
    public int Appeared { get; set; }
    public int Passed { get; set; }
    public int Failed { get; set; }

    /// <summary>Cleared forms without a published result.</summary>
    public int Pending => Math.Max(0, Forms - Appeared);

    public decimal? PassPercent => Appeared > 0 ? Math.Round(Passed * 100m / Appeared, 2) : null;
}

/// <summary>The whole report: the rows and their totals.</summary>
public class ResultSummaryReportDto
{
    public ResultSummaryFilterDto Filter { get; set; } = new();
    public List<ResultSummaryRowDto> Rows { get; set; } = [];
    public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;

    public int TotalForms => Rows.Sum(r => r.Forms);
    public int TotalAppeared => Rows.Sum(r => r.Appeared);
    public int TotalPassed => Rows.Sum(r => r.Passed);
    public int TotalFailed => Rows.Sum(r => r.Failed);
    public int TotalPending => Rows.Sum(r => r.Pending);
    public decimal? TotalPassPercent => TotalAppeared > 0 ? Math.Round(TotalPassed * 100m / TotalAppeared, 2) : null;
}
