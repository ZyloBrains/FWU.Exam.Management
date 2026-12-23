using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Web.ViewModels;

namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// Builds a student's program summary from their marksheets: the FWUEMIS CGPA (credit-
/// weighted mean of grade points over the latest attempt of every subject) and the
/// division the program's grading scheme gives that CGPA. Only published marksheets
/// count, as nothing from unpublished marks entry reaches the student (see
/// <see cref="StudentMarksheets"/>).
/// </summary>
public static class StudentProgramSummary
{
    public static ProgramSummaryViewModel Build(IReadOnlyList<MarksheetViewModel> marksheets, GradingScheme? scheme)
    {
        var published = marksheets.Where(m => m.IsPublished).ToList();
        var summary = new ProgramSummaryViewModel
        {
            PublishedExams = published.Count,
            HasDivisionRules = scheme?.DivisionRules is { Count: > 0 }
        };

        // Latest attempt per subject: the published marksheet with the highest exam
        // schedule id that holds the subject with a grade. A re-sat subject therefore
        // counts once, with its newest grade, as on a FWUEMIS transcript.
        var latest = new Dictionary<string, (int ScheduleId, MarksheetSubjectViewModel Subject)>(StringComparer.OrdinalIgnoreCase);
        foreach (var marksheet in published)
        {
            foreach (var subject in marksheet.Subjects)
            {
                if (string.IsNullOrWhiteSpace(subject.Grade)) continue;

                var key = !string.IsNullOrWhiteSpace(subject.SubjectCode) ? subject.SubjectCode.Trim()
                    : !string.IsNullOrWhiteSpace(subject.SubjectName) ? subject.SubjectName.Trim()
                    : null;
                if (key == null) continue;

                if (!latest.TryGetValue(key, out var current) || marksheet.ExamScheduleId > current.ScheduleId)
                    latest[key] = (marksheet.ExamScheduleId, subject);
            }
        }

        var counted = new List<(decimal GradePoint, decimal Credits)>();
        foreach (var (_, subject) in latest.Values)
        {
            var isToken = MarkStatusRules.IsToken(subject.Grade);
            var isFail = isToken || string.Equals(subject.Grade?.Trim(), "F", StringComparison.OrdinalIgnoreCase);

            // The grade point of the letter under the scheme. A failed subject or a status
            // token carries 0, as FWUEMIS wrote GradePoint 0.00; a letter the scheme does
            // not know cannot be counted.
            decimal gradePoint;
            if (subject.GradeValue.HasValue) gradePoint = subject.GradeValue.Value;
            else if (isFail) gradePoint = 0m;
            else continue;

            var credits = subject.CreditHours.HasValue ? (decimal)subject.CreditHours.Value : 0m;
            if (credits <= 0) continue;

            counted.Add((gradePoint, credits));
            if (!subject.IsPassed) summary.HasFailedSubject = true;
        }

        summary.SubjectsCounted = counted.Count;
        summary.CreditsCounted = counted.Sum(c => c.Credits);
        summary.Cgpa = DivisionRules.Cgpa(counted);

        if (summary.Cgpa.HasValue && summary.HasDivisionRules)
        {
            var division = DivisionRules.Resolve(summary.Cgpa.Value, scheme!.DivisionRules);
            summary.DivisionName = division?.Name;
            summary.DivisionNameNepali = division?.NameNepali;
        }

        return summary;
    }
}
