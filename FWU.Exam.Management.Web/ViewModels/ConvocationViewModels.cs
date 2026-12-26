using FWU.Exam.Management.Application.DTOs;

namespace FWU.Exam.Management.Web.ViewModels;

/// <summary>The convocation's page: its row, the graduates (paged), the build panel and what the user may do.</summary>
public class ConvocationDetailsViewModel
{
    public ConvocationRowDto Row { get; set; } = new();
    public List<ConvocationGraduateRowDto> Graduates { get; set; } = [];
    public ConvocationGraduateSearchDto Filter { get; set; } = new();
    public int TotalCount { get; set; }
    public int TotalPages { get; set; }
    public List<KeyValuePair<int, string>> Programs { get; set; } = [];

    /// <summary>What the build form would add for the window typed into it; null until a preview is asked for.</summary>
    public ConvocationBuildPreviewDto? Preview { get; set; }
    public DateTime? BuildFrom { get; set; }
    public DateTime? BuildTo { get; set; }

    public bool CanManage { get; set; }
}

/// <summary>The printable list of one convocation.</summary>
public class ConvocationPrintViewModel
{
    public ConvocationRowDto Row { get; set; } = new();
    public List<ConvocationGraduateRowDto> Graduates { get; set; } = [];
    public string? OfficeName { get; set; }
}
