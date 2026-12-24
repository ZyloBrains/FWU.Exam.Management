using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Enums;

namespace FWU.Exam.Management.Web.ViewModels;

/// <summary>The Issue page: a student lookup, the chosen student's summary, and the issue form.</summary>
public class CertificateIssuePageViewModel
{
    public string? Query { get; set; }
    public List<CertificateStudentSummaryDto> Matches { get; set; } = [];
    public CertificateStudentSummaryDto? Student { get; set; }
    public IssueCertificateDto Form { get; set; } = new();

    /// <summary>The issue number the chosen document type would get, shown next to the type list.</summary>
    public int? NextIssueNumber { get; set; }
    public bool CanIssue { get; set; }

    /// <summary>The fee of each document type for this student (null when no certificate bill title is set up), shown under the type list.</summary>
    public Dictionary<IssuedDocumentType, ResolvedFee?> FeesByType { get; set; } = [];

    /// <summary>"Rs. 1,000 (Transcript Fee (Undergraduate))", or a note that no bill title prices the type.</summary>
    public string FeeText(IssuedDocumentType type) =>
        FeesByType.TryGetValue(type, out var fee) && fee != null
            ? $"Rs. {fee.Amount.ToString("#,##0.##", System.Globalization.CultureInfo.InvariantCulture)} ({fee.BillTitleName})"
            : "no bill title set up";
}

/// <summary>The Details page: the register row, what the document prints, and what the user may do with it.</summary>
public class CertificateDetailsViewModel
{
    public CertificateRegisterRowDto Row { get; set; } = new();
    public CertificatePrintDto Print { get; set; } = new();
    public bool CanIssue { get; set; }
    public bool CanReprint { get; set; }
    public bool CanReturn { get; set; }
    public bool CanCancel { get; set; }
}

public static class IssuedDocumentTypeDisplay
{
    public static string Name(IssuedDocumentType type) => type switch
    {
        IssuedDocumentType.Transcript => "Transcript",
        IssuedDocumentType.Provisional => "Provisional Certificate",
        IssuedDocumentType.Migration => "Migration Certificate",
        IssuedDocumentType.Original => "Original Certificate",
        _ => type.ToString()
    };

    /// <summary>Tailwind classes of the type badge.</summary>
    public static string Badge(IssuedDocumentType type) => type switch
    {
        IssuedDocumentType.Transcript => "bg-indigo-100 text-indigo-700",
        IssuedDocumentType.Provisional => "bg-sky-100 text-sky-700",
        IssuedDocumentType.Migration => "bg-amber-100 text-amber-700",
        IssuedDocumentType.Original => "bg-emerald-100 text-emerald-700",
        _ => "bg-gray-100 text-gray-700"
    };
}
