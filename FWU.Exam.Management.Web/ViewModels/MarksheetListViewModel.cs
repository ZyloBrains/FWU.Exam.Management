using FWU.Exam.Management.Application.DTOs;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace FWU.Exam.Management.Web.ViewModels;

/// <summary>Results → Marksheets: the college and exam choices, and the students once both are chosen.</summary>
public class MarksheetListViewModel
{
    public int? CollegeId { get; set; }
    public int? ExamScheduleId { get; set; }

    /// <summary>Colleges in the user's scope that have exam forms.</summary>
    public List<SelectListItem> Colleges { get; set; } = [];

    /// <summary>Exams the chosen college has exam forms for, newest academic year first.</summary>
    public List<SelectListItem> Exams { get; set; } = [];

    /// <summary>The students of the chosen exam and college, with their marksheet data.</summary>
    public PublishResultsPreviewDto? Preview { get; set; }
}
