namespace FWU.Exam.Management.Application.DTOs;

/// <summary>One convocation on the list page, with how many graduates it holds.</summary>
public class ConvocationRowDto
{
    public int Id { get; set; }
    public int Number { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime? ConvocationDate { get; set; }
    public string? ConvocationDateBs { get; set; }
    public DateTime? TranscriptsFrom { get; set; }
    public DateTime? TranscriptsTo { get; set; }
    public string? Remarks { get; set; }
    public bool IsActive { get; set; }
    public string? CreatedByUsername { get; set; }
    public DateTime CreatedDate { get; set; }
    /// <summary>True when the Phase 6 import made it (FWUEMIS GraceList).</summary>
    public bool IsImported { get; set; }
    public int GraduateCount { get; set; }
    public int WithoutTranscriptCount { get; set; }
    public int NextGraceNumber { get; set; }
}

/// <summary>The create and edit form of a convocation.</summary>
public class ConvocationEditDto
{
    public int Id { get; set; }
    public int Number { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime? ConvocationDate { get; set; }
    public string? ConvocationDateBs { get; set; }
    public DateTime? TranscriptsFrom { get; set; }
    public DateTime? TranscriptsTo { get; set; }
    public string? Remarks { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Filters of a convocation's graduate list.</summary>
public class ConvocationGraduateSearchDto
{
    public int ConvocationId { get; set; }
    public string? Search { get; set; }
    public int? ProgramId { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

/// <summary>One graduate on a convocation list, as the list printed them.</summary>
public class ConvocationGraduateRowDto
{
    public int Id { get; set; }
    public int ConvocationId { get; set; }
    public int ConvocationNumber { get; set; }
    public int GraceNumber { get; set; }
    /// <summary>The grace number as printed: "1234/9".</summary>
    public string GraceNumberText => $"{GraceNumber}/{ConvocationNumber}";
    public int StudentRegistrationId { get; set; }
    public int? StudentAdmissionId { get; set; }
    public string? RegistrationNumber { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public string? StudentNameNepali { get; set; }
    public int? ProgramId { get; set; }
    public string? ProgramName { get; set; }
    public string? PassYear { get; set; }
    public string? PassSymbolNumber { get; set; }
    public decimal? Cgpa { get; set; }
    public string? Division { get; set; }
    public string? DivisionNepali { get; set; }
    public string? ThesisSubject { get; set; }
    public string? ThesisSubjectNepali { get; set; }
    public int? IssuedDocumentId { get; set; }
    public int? TranscriptIssueNumber { get; set; }
    public DateTime AddedDate { get; set; }
    public string? AddedByUsername { get; set; }
    public string? Remarks { get; set; }
    public bool IsImported { get; set; }
}

/// <summary>What building a list from a transcript window would do, before it is done.</summary>
public class ConvocationBuildPreviewDto
{
    public int ConvocationId { get; set; }
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    /// <summary>Active, not returned transcripts issued in the window.</summary>
    public int TranscriptsInWindow { get; set; }
    /// <summary>Of those, students already on this or another convocation list for the transcript's program.</summary>
    public int AlreadyListed { get; set; }
    /// <summary>Of those, transcripts of students who have a later transcript of the same program in the window (only the latest is taken).</summary>
    public int Superseded { get; set; }
    /// <summary>Graduates that Build would add.</summary>
    public int Candidates { get; set; }
    public int NextGraceNumber { get; set; }
    /// <summary>The first few candidates, "registration number, name, program".</summary>
    public List<string> Sample { get; set; } = [];
}

public class ConvocationActionResultDto
{
    public bool Success { get; set; }
    public string? Message { get; set; }
    public int? ConvocationId { get; set; }
    public int Added { get; set; }
}
