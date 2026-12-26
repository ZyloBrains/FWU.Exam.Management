using FWU.Exam.Management.Application.DTOs;

namespace FWU.Exam.Management.Application.Interfaces;

/// <summary>
/// The convocation (grace) lists (FWUEMIS GraceList, prGraceList): the office creates a
/// convocation, builds its graduate list from the transcripts it issued in a date window, each
/// graduate getting the next grace number, and prints or exports the list. Convocations are
/// tenant-scoped; the exam office that runs the ceremony owns the list, whichever office the
/// graduates' students belong to.
/// </summary>
public interface IConvocationService
{
    Task<List<ConvocationRowDto>> ListAsync(bool includeInactive = false);
    Task<ConvocationRowDto?> GetAsync(int convocationId);

    /// <summary>The number the next convocation would get: one above the highest in the office.</summary>
    Task<int> GetNextNumberAsync();

    Task<ConvocationActionResultDto> CreateAsync(ConvocationEditDto dto, string createdBy);
    Task<ConvocationActionResultDto> UpdateAsync(ConvocationEditDto dto, string updatedBy);

    Task<(List<ConvocationGraduateRowDto> Items, int TotalCount)> SearchGraduatesAsync(ConvocationGraduateSearchDto filter);

    /// <summary>Every graduate of the convocation in grace-number order, for export and print.</summary>
    Task<List<ConvocationGraduateRowDto>> AllGraduatesAsync(int convocationId);

    /// <summary>The programs that have a graduate on the list, by name, for the list's filter.</summary>
    Task<List<KeyValuePair<int, string>>> ProgramsOnListAsync(int convocationId);

    /// <summary>What <see cref="BuildAsync"/> would add for the window, without adding it.</summary>
    Task<ConvocationBuildPreviewDto?> PreviewBuildAsync(int convocationId, DateTime from, DateTime to);

    /// <summary>
    /// Adds a graduate for every active, not returned transcript issued in the window whose student is
    /// on no convocation list yet for that program (a second degree gets its own entry), in issue
    /// order, with the next grace numbers. Records the window on the convocation.
    /// </summary>
    Task<ConvocationActionResultDto> BuildAsync(int convocationId, DateTime from, DateTime to, string addedBy);

    /// <summary>Adds one graduate from one transcript, for a student who is on no convocation list yet for its program.</summary>
    Task<ConvocationActionResultDto> AddGraduateAsync(int convocationId, int issuedDocumentId, string addedBy);

    /// <summary>Removes a graduate from the list. The grace number is not reused.</summary>
    Task<ConvocationActionResultDto> RemoveGraduateAsync(int graduateId, string removedBy);
}
