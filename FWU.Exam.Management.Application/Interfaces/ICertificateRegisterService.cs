using FWU.Exam.Management.Application.DTOs;

namespace FWU.Exam.Management.Application.Interfaces;

/// <summary>
/// The certificate issue register (FWUEMIS PrintedDocument): issue a transcript, provisional,
/// migration or original certificate to a student, number it, print it, reprint it, record its
/// return, cancel it. Every method is scoped to the signed-in user's colleges and faculty.
/// </summary>
public interface ICertificateRegisterService
{
    Task<(List<CertificateRegisterRowDto> Items, int TotalCount)> SearchAsync(CertificateSearchDto filter);

    /// <summary>Students matching a registration number or name, for the issue page's lookup. At most 20.</summary>
    Task<List<CertificateStudentSummaryDto>> FindStudentsAsync(string query);

    /// <summary>The student's identity, published-results summary and documents already issued; null when out of scope or unknown.</summary>
    Task<CertificateStudentSummaryDto?> GetStudentSummaryAsync(int studentRegistrationId);

    /// <summary>The issue number the next document of this type gets in the signed-in user's tenant.</summary>
    Task<int> GetNextIssueNumberAsync(Domain.Enums.IssuedDocumentType documentType);

    Task<CertificateActionResultDto> IssueAsync(IssueCertificateDto dto, string issuedBy);

    /// <summary>Marks the document printed (first print) or counts a reprint; returns what to print.</summary>
    Task<CertificatePrintDto?> GetForPrintAsync(int issuedDocumentId, bool recordPrint);

    Task<CertificateActionResultDto> ReprintAsync(int issuedDocumentId, string reprintedBy);
    Task<CertificateActionResultDto> ReturnAsync(int issuedDocumentId, string returnedBy, string? remarks);
    Task<CertificateActionResultDto> CancelAsync(int issuedDocumentId, string cancelledBy, string reason);
    Task<CertificateRegisterRowDto?> GetAsync(int issuedDocumentId);
}
