namespace FWU.Exam.Management.Application.DTOs;

/// <summary>
/// A fee the resolver priced: the amount and, when a bill title priced it, which one.
/// A fee read from an exam schedule column has no bill title.
/// </summary>
public sealed record ResolvedFee(decimal Amount, int? BillTitleId, string? BillTitleName)
{
    public bool FromBillTitle => BillTitleId.HasValue;
}

/// <summary>
/// The three fees of an exam schedule. A null fee means it is not set up at all: no bill title
/// in force and no amount on the schedule.
/// </summary>
public sealed record ScheduleFees(ResolvedFee? ExamFee, ResolvedFee? PracticalSubjectFee, ResolvedFee? LateFee)
{
    public static readonly ScheduleFees None = new(null, null, null);
}
