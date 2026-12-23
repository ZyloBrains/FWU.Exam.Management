using FWU.Exam.Management.Application.DTOs;

namespace FWU.Exam.Management.Application.Interfaces;

/// <summary>
/// Lists the rows that exist more than once under a key that is unique for new rows
/// (see <see cref="DuplicateRecordsReportDto"/>). Read-only, within the caller's scope.
/// </summary>
public interface IDuplicateRecordsReportService
{
    Task<DuplicateRecordsReportDto> BuildAsync(CancellationToken cancellationToken = default);
}
