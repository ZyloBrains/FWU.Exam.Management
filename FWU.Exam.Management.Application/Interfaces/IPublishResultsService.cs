using FWU.Exam.Management.Application.DTOs;

namespace FWU.Exam.Management.Application.Interfaces;

public interface IPublishResultsService
{
    Task<PublishResultsPreviewDto?> GetPreviewAsync(int examScheduleId, int collegeId);
    Task<PublishResultsResultDto> PublishResultsAsync(int examScheduleId, int collegeId, string publishedBy);

    /// <summary>
    /// Locks the results of the schedule and college without publishing: every cleared
    /// exam form is marked confirmed. For results that came from outside this system.
    /// </summary>
    Task<PublishResultsResultDto> ConfirmResultsAsync(int examScheduleId, int collegeId, string confirmedBy);

    /// <summary>
    /// Clears the confirmation of every exam form of the schedule and college so marks
    /// can be corrected and the results republished. Published result records are kept.
    /// </summary>
    Task<PublishResultsResultDto> UnconfirmResultsAsync(int examScheduleId, int collegeId, string unconfirmedBy);
}
