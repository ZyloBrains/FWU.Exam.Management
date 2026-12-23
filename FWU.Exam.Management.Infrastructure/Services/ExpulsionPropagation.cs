using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// FWUEMIS voided every subject of an exam form once one theory paper was marked
/// expelled (<c>Exp</c>). This applies the same rule when a theory mark is saved as
/// expelled: every other active row of the same exam form on the same exam schedule
/// is marked expelled too and regraded.
/// </summary>
internal static class ExpulsionPropagation
{
    /// <param name="expelled">The row that was just saved as expelled.</param>
    /// <param name="formRows">The rows already loaded for the same exam form; the expelled row may be among them.</param>
    public static async Task ApplyAsync(
        AppDbContext context,
        IGradeCalculationService gradeCalculationService,
        ExamSubjectResult expelled,
        IEnumerable<ExamSubjectResult> formRows)
    {
        var others = formRows
            .Where(row => !ReferenceEquals(row, expelled)
                       && row.IsActive
                       && row.ExamRegistrationId == expelled.ExamRegistrationId
                       && row.ExamScheduleId == expelled.ExamScheduleId
                       && row.TheoryMarkStatus != MarkStatus.Expelled)
            .ToList();

        if (others.Count == 0) return;

        var missingOfferingIds = others
            .Where(row => row.SubjectOffering == null)
            .Select(row => row.SubjectOfferingId)
            .Distinct()
            .ToList();

        var offerings = missingOfferingIds.Count == 0
            ? []
            : await context.SubjectOfferings
                .AsNoTracking()
                .Where(so => missingOfferingIds.Contains(so.Id))
                .ToDictionaryAsync(so => so.Id);

        foreach (var row in others)
        {
            row.TheoryMarkStatus = MarkStatus.Expelled;

            var offering = row.SubjectOffering ?? offerings.GetValueOrDefault(row.SubjectOfferingId);
            if (offering != null)
            {
                gradeCalculationService.AssignGrades(row, offering, row.IsSupplementary);
                continue;
            }

            // No offering to grade against: write what the grading would have written.
            row.ObtainedMarksTheory = null;
            row.ObtainedMarksTheoryConfirm = null;
            row.MarkStatus = MarkStatusRules.Combine(row.TheoryMarkStatus, row.PracticalMarkStatus, row.InternalMarkStatus);
            row.GradeLetterTheory = MarkStatusRules.Token(MarkStatus.Expelled);
            row.GradeLetter = MarkStatusRules.Token(row.MarkStatus);
            row.Remarks = "Fail";
        }
    }
}
