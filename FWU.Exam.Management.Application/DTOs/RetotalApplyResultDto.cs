namespace FWU.Exam.Management.Application.DTOs;

/// <summary>What approving a retotal request did.</summary>
public class RetotalApplyResultDto
{
    /// <summary>False when the request was not found, is out of scope, or was not under review.</summary>
    public bool Success { get; set; }

    public string Message { get; set; } = string.Empty;

    /// <summary>True when the subject result's marks and grade were changed.</summary>
    public bool ResultUpdated { get; set; }

    /// <summary>True when the student's published result record was recomputed.</summary>
    public bool PublishedRecordUpdated { get; set; }
}
