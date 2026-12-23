using FWU.Exam.Management.Application.DTOs;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace FWU.Exam.Management.Web.ViewModels;

/// <summary>The marks ledger report page: its cascading filters and, once an exam and college are chosen, the ledger.</summary>
public class MarksLedgerReportViewModel
{
    public int? AcademicYearId { get; set; }
    public int? ProgramId { get; set; }
    public int? ExamScheduleId { get; set; }
    public int? CollegeId { get; set; }

    public List<SelectListItem> AcademicYears { get; set; } = [];
    public List<SelectListItem> Programs { get; set; } = [];
    public List<SelectListItem> ExamSchedules { get; set; } = [];
    public List<SelectListItem> Colleges { get; set; } = [];

    public ExamMarksLedgerDto? Ledger { get; set; }

    public bool HasLedger => Ledger != null;

    /// <summary>True when an exam and college were chosen but the ledger could not be built (out of scope or unknown).</summary>
    public bool NotFound { get; set; }
}
