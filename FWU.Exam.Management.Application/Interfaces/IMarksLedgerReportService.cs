using FWU.Exam.Management.Application.DTOs;

namespace FWU.Exam.Management.Application.Interfaces;

/// <summary>
/// The marks ledger report (FWUEMIS VwLedgerDetail): every student of an exam at one
/// college with each subject's marks, grade, grade point, credits and grade value, the
/// totals, SGPA and result. Scoped to the signed-in user's colleges and faculty; unlike
/// the exam marks export it needs no import permission.
/// </summary>
public interface IMarksLedgerReportService
{
    /// <summary>The ledger, or null when the exam or college is outside the user's scope or unknown.</summary>
    Task<ExamMarksLedgerDto?> BuildAsync(int examScheduleId, int collegeId, CancellationToken ct = default);

    /// <summary>Colleges with active exam forms on the exam, within the user's scope.</summary>
    Task<List<SelectOption>> GetCollegesAsync(int examScheduleId);
}
