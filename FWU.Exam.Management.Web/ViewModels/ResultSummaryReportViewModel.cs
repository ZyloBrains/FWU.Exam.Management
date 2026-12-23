using FWU.Exam.Management.Application.DTOs;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace FWU.Exam.Management.Web.ViewModels;

/// <summary>The Result Summary report page: the filters, their options and the report.</summary>
public class ResultSummaryReportViewModel
{
    public ResultSummaryFilterDto Filter { get; set; } = new();
    public ResultSummaryReportDto Report { get; set; } = new();

    public SelectList AcademicYears { get; set; } = new(Array.Empty<object>());
    public SelectList Levels { get; set; } = new(Array.Empty<object>());
    public SelectList Faculties { get; set; } = new(Array.Empty<object>());
    public SelectList Programs { get; set; } = new(Array.Empty<object>());
    public SelectList ExamTypes { get; set; } = new(Array.Empty<object>());
    public SelectList Colleges { get; set; } = new(Array.Empty<object>());
    public SelectList Semesters { get; set; } = new(Array.Empty<object>());

    /// <summary>A college admin sees only their college, so the college filter is hidden for them.</summary>
    public bool ShowCollegeFilter { get; set; }

    /// <summary>The filters chosen, in words, for the page header and the export.</summary>
    public string FilterDescription { get; set; } = string.Empty;
}
