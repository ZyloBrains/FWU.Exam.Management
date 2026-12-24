namespace FWU.Exam.Management.Application.DTOs;

/// <summary>One exam schedule and college that holds forms carried from FWUEMIS.</summary>
public class LegacyResultTargetDto
{
    public int ExamScheduleId { get; set; }
    public int CollegeId { get; set; }
    /// <summary>Active forms of the pair that carry a FWUEMIS form id.</summary>
    public int LegacyForms { get; set; }
}

/// <summary>
/// What the application's publishing computes for one schedule and college, set against what
/// FWUEMIS recorded on the same forms (Phase 5 step 4 of the FWUEMIS import).
/// </summary>
public class LegacyResultComparisonSummaryDto
{
    public int ExamScheduleId { get; set; }
    public int CollegeId { get; set; }
    public string? ExamScheduleName { get; set; }
    public string? CollegeName { get; set; }
    /// <summary>Legacy forms that publishing lists for the pair (cleared and active).</summary>
    public int FormsCompared { get; set; }
    public int SgpaEqual { get; set; }
    public int SgpaDiffers { get; set; }
    public int ResultEqual { get; set; }
    public int ResultDiffers { get; set; }
    /// <summary>Legacy forms with neither a FWUEMIS result status nor a numeric SGPA.</summary>
    public int WithoutLegacyValues { get; set; }
    /// <summary>Active legacy forms of the pair that publishing would leave out (not cleared).</summary>
    public int NotInPreview { get; set; }
    /// <summary>Legacy forms in the preview with no subject rows yet: publishing would call them Pass with no marks, so they are not compared.</summary>
    public int WithoutMarks { get; set; }
    public int ConfirmedCount { get; set; }
    /// <summary>Published records of the pair that this system did not write; publishing refuses to run over them.</summary>
    public int NotPublishedHereCount { get; set; }
    public bool HasPublishedRecords { get; set; }
    public bool PublishAttempted { get; set; }
    public bool Published { get; set; }
    public int RecordsCreated { get; set; }
    public string? PublishMessage { get; set; }
    public string? Error { get; set; }
}

/// <summary>A legacy form whose computed result disagrees with the FWUEMIS one. No student name.</summary>
public class LegacyResultDifferenceDto
{
    public int ExamRegistrationId { get; set; }
    public int? LegacyExamRegistrationId { get; set; }
    public int ExamScheduleId { get; set; }
    public int CollegeId { get; set; }
    public string? SymbolNumber { get; set; }
    public string? LegacySgpa { get; set; }
    public decimal? ComputedGpa { get; set; }
    public string? LegacyResultStatus { get; set; }
    public string? ComputedResult { get; set; }
    public string Reason { get; set; } = string.Empty;
}

/// <summary>The result of one call to PublishMissingAsync.</summary>
public class LegacyResultPublishOutcomeDto
{
    public int ExamScheduleId { get; set; }
    public int CollegeId { get; set; }
    /// <summary>True when PublishResultsAsync ran; false when records already existed.</summary>
    public bool Attempted { get; set; }
    public bool Published { get; set; }
    public int RecordsCreated { get; set; }
    public string? Message { get; set; }
}

/// <summary>Everything one RunAllAsync produced.</summary>
public class LegacyResultComparisonRunDto
{
    public List<LegacyResultComparisonSummaryDto> Summaries { get; set; } = [];
    public List<LegacyResultDifferenceDto> Differences { get; set; } = [];
    public int Targets { get; set; }
    public int FormsCompared => Summaries.Sum(s => s.FormsCompared);
    public int SgpaEqual => Summaries.Sum(s => s.SgpaEqual);
    public int SgpaDiffers => Summaries.Sum(s => s.SgpaDiffers);
    public int ResultEqual => Summaries.Sum(s => s.ResultEqual);
    public int ResultDiffers => Summaries.Sum(s => s.ResultDiffers);
    public int WithoutLegacyValues => Summaries.Sum(s => s.WithoutLegacyValues);
    public int NotInPreview => Summaries.Sum(s => s.NotInPreview);
    public int WithoutMarks => Summaries.Sum(s => s.WithoutMarks);
    public int Published => Summaries.Count(s => s.Published);
    public int PublishRefused => Summaries.Count(s => s.PublishAttempted && !s.Published);
    public int RecordsCreated => Summaries.Sum(s => s.RecordsCreated);
    public int Errors => Summaries.Count(s => s.Error != null);
}
