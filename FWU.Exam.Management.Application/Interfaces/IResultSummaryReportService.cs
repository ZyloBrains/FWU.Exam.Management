using FWU.Exam.Management.Application.DTOs;

namespace FWU.Exam.Management.Application.Interfaces;

/// <summary>
/// The result summary report (FWUEMIS VwResultSummary): appeared, passed, failed and pending
/// per exam schedule and college, within the signed-in user's colleges and faculty.
/// </summary>
public interface IResultSummaryReportService
{
    Task<ResultSummaryReportDto> BuildAsync(ResultSummaryFilterDto filter, CancellationToken cancellationToken = default);
}
