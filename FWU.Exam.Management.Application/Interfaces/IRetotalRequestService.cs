using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Entities.Exams;

namespace FWU.Exam.Management.Application.Interfaces;

public interface IRetotalRequestService
{
    Task<(List<RetotalRequest> Items, int TotalCount)> GetRetotalRequestsAsync(int page, int pageSize, string? search, string sort, string sortDir);
    Task<List<RetotalRequest>> GetFilteredItemsAsync(string? search);
    Task<RetotalRequest?> GetRetotalRequestByIdAsync(int id);
    Task CreateRetotalRequestAsync(RetotalRequest retotalRequest);
    Task UpdateRetotalRequestAsync(RetotalRequest retotalRequest);
    /// <summary>False when the request does not exist or is outside the signed-in admin's college or faculty.</summary>
    Task<bool> DeleteRetotalRequestAsync(int id);
    Task<bool> RetotalRequestExistsAsync(int id);
    /// <summary>
    /// Approves the request and applies it: the retotalled marks go onto the subject result,
    /// which is regraded, and the student's published result record is recomputed when one
    /// exists. The confirmation lock does not stop a retotal; it is the official correction
    /// path and is audited. A request whose subject result is gone is recorded but changes
    /// nothing; the returned message says what happened.
    /// </summary>
    Task<RetotalApplyResultDto> ApproveRetotalRequestAsync(int id, string? retotalledGradeLetter, float? retotalledMarks, string? adminRemarks, string reviewedBy);
    Task RejectRetotalRequestAsync(int id, string? adminRemarks, string reviewedBy);
    Task MarkUnderReviewAsync(int id, string reviewedBy);
    Task<RetotalRequestSelectListsDto> GetSelectListDataAsync(RetotalRequest? retotalRequest = null);
}
