using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Subjects;
using FWU.Exam.Management.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

public class GradeCalculationService(AppDbContext context) : IGradeCalculationService
{
    // Bulk marks entry calls AssignGrades once per student. Both lookups below used
    // to hit the database for every row; the service is scoped to one request, so
    // memoizing the scheme graph here removes hundreds of synchronous queries.
    private readonly Dictionary<int, Domain.Entities.GradingScheme?> _schemeByIdCache = [];
    private readonly Dictionary<(int ProgramId, int? AcademicYearId), Domain.Entities.GradingScheme?> _schemeByProgramCache = [];

    public Domain.Entities.GradingScheme? ResolveSchemeForProgram(int programId, int? academicYearId = null)
    {
        var cacheKey = (programId, academicYearId);
        if (_schemeByProgramCache.TryGetValue(cacheKey, out var cached))
            return cached;

        var schemeId = context.GradingSchemePrograms
            .AsNoTracking()
            .Where(gsp => gsp.ProgramId == programId && gsp.IsActive)
            .Where(gsp => gsp.AcademicYearId == null || gsp.AcademicYearId == academicYearId)
            .OrderByDescending(gsp => gsp.AcademicYearId.HasValue)
            .ThenByDescending(gsp => gsp.GradingSchemeId)
            .Select(gsp => gsp.GradingSchemeId)
            .FirstOrDefault();

        if (schemeId == 0)
        {
            _schemeByProgramCache[cacheKey] = null;
            return null;
        }

        var scheme = ResolveSchemeById(schemeId);
        _schemeByProgramCache[cacheKey] = scheme;
        return scheme;
    }

    private Domain.Entities.GradingScheme? ResolveSchemeById(int schemeId)
    {
        if (_schemeByIdCache.TryGetValue(schemeId, out var cached))
            return cached;

        var scheme = context.GradingSchemes
            .AsNoTracking()
            .Include(s => s.GradeDefinitions)
            .Include(s => s.DivisionRules)
            .FirstOrDefault(s => s.Id == schemeId);

        _schemeByIdCache[schemeId] = scheme;
        return scheme;
    }

    public GradeResult CalculateGrade(float totalMarks, SubjectOffering subjectOffering, Domain.Entities.GradingScheme? gradingScheme = null)
    {
        if (gradingScheme == null)
            gradingScheme = ResolveSchemeForProgram(subjectOffering.ProgramId);

        var theoryFull = subjectOffering.TheoryFullMarks ?? 0f;
        var practicalFull = subjectOffering.PracticalFullMarks ?? 0f;
        var internalTheoryFull = subjectOffering.InternalTheoryFullMarks ?? 0f;
        var totalFullMarks = theoryFull + practicalFull + internalTheoryFull;

        if (totalFullMarks == 0) totalFullMarks = 1;

        return ResolvePercentage(ToPercentage(totalMarks, totalFullMarks), gradingScheme);
    }

    public GradeResult CalculateTheoryGrade(float? theoryMarks, float? theoryInternalMarks, SubjectOffering offering, Domain.Entities.GradingScheme? gradingScheme = null)
    {
        if (!offering.HasTheory || !theoryMarks.HasValue)
            return NoPart();

        var full = (offering.TheoryFullMarks ?? 0f) + (offering.InternalTheoryFullMarks ?? 0f);
        if (full <= 0) return NoPart();

        var obtained = theoryMarks.Value + (offering.HasInternal ? (theoryInternalMarks ?? 0f) : 0f);

        if (gradingScheme == null)
            gradingScheme = ResolveSchemeForProgram(offering.ProgramId);

        return ResolvePercentage(ToPercentage(obtained, full), gradingScheme);
    }

    public GradeResult CalculatePracticalGrade(float? practicalMarks, SubjectOffering offering, Domain.Entities.GradingScheme? gradingScheme = null)
    {
        if (!offering.HasPractical || !practicalMarks.HasValue)
            return NoPart();

        var full = offering.PracticalFullMarks ?? 0f;
        if (full <= 0) return NoPart();

        if (gradingScheme == null)
            gradingScheme = ResolveSchemeForProgram(offering.ProgramId);

        return ResolvePercentage(ToPercentage(practicalMarks.Value, full), gradingScheme);
    }

    public void AssignGrades(ExamSubjectResult result, SubjectOffering offering, bool isSupplementary = false)
    {
        // A stored scheme (persisted from the student's batch academic year)
        // wins; without one the newest program-wide scheme still applies.
        Domain.Entities.GradingScheme? gradingScheme = null;
        if (result.GradingSchemeId.HasValue)
            gradingScheme = ResolveSchemeById(result.GradingSchemeId.Value);

        AssignGradesWithScheme(result, offering, gradingScheme, isSupplementary);
    }

    private void AssignGradesWithScheme(ExamSubjectResult result, SubjectOffering offering, Domain.Entities.GradingScheme? gradingScheme, bool isSupplementary)
    {
        result.GradeLetterTheory = null;
        result.GradeLetterPractical = null;
        result.GradeLetter = null;
        result.ObtainedMarks = null;
        result.Remarks = null;

        // A component with a status (absent, expelled, not qualified, withheld) has no
        // number: whatever was typed with it is dropped, as FWUEMIS kept the token in
        // the mark column itself.
        if (result.TheoryMarkStatus != MarkStatus.Normal)
        {
            result.ObtainedMarksTheory = null;
            result.ObtainedMarksTheoryConfirm = null;
        }

        if (result.PracticalMarkStatus != MarkStatus.Normal)
        {
            result.ObtainedMarksPractical = null;
            result.ObtainedMarksPracticalConfirm = null;
        }

        if (result.InternalMarkStatus != MarkStatus.Normal)
        {
            result.ObtainedMarksTheoryInternal = null;
            result.ObtainedMarksPracticalInternal = null;
        }

        result.MarkStatus = MarkStatusRules.Combine(result.TheoryMarkStatus, result.PracticalMarkStatus, result.InternalMarkStatus);

        if (result.TheoryMarkStatus != MarkStatus.Normal)
        {
            result.GradeLetterTheory = MarkStatusRules.Token(result.TheoryMarkStatus);
        }
        else if (offering.HasTheory && result.ObtainedMarksTheory.HasValue)
        {
            var theoryGrade = CalculateTheoryGrade(result.ObtainedMarksTheory, result.ObtainedMarksTheoryInternal, offering, gradingScheme);
            result.GradeLetterTheory = theoryGrade.GradeLetter;
        }

        if (result.PracticalMarkStatus != MarkStatus.Normal)
        {
            result.GradeLetterPractical = MarkStatusRules.Token(result.PracticalMarkStatus);
        }
        else if (offering.HasPractical && result.ObtainedMarksPractical.HasValue)
        {
            var practicalGrade = CalculatePracticalGrade(result.ObtainedMarksPractical, offering, gradingScheme);
            result.GradeLetterPractical = practicalGrade.GradeLetter;
        }

        if (result.MarkStatus != MarkStatus.Normal)
        {
            // FWUEMIS: the token is the grade letter, the grade point is 0 and the
            // subject is failed. The total keeps whatever numbers the other
            // components still have, as the legacy ledger did.
            if (result.ObtainedMarksTheory.HasValue
                || result.ObtainedMarksPractical.HasValue
                || result.ObtainedMarksTheoryInternal.HasValue
                || result.ObtainedMarksPracticalInternal.HasValue)
            {
                result.ObtainedMarks = CalculateTotalMarks(
                    result.ObtainedMarksTheory,
                    result.ObtainedMarksPractical,
                    result.ObtainedMarksTheoryInternal,
                    result.ObtainedMarksPracticalInternal);
            }

            result.GradeLetter = MarkStatusRules.Token(result.MarkStatus);
            result.Remarks = "Fail";
            return;
        }

        if (result.ObtainedMarksTheory.HasValue
            || result.ObtainedMarksPractical.HasValue
            || result.ObtainedMarksTheoryInternal.HasValue
            || result.ObtainedMarksPracticalInternal.HasValue)
        {
            var totalMarks = CalculateTotalMarks(
                result.ObtainedMarksTheory,
                result.ObtainedMarksPractical,
                result.ObtainedMarksTheoryInternal,
                result.ObtainedMarksPracticalInternal);

            result.ObtainedMarks = totalMarks;

            var overall = CalculateGrade(totalMarks, offering, gradingScheme);

            // FWUEMIS: every component must reach its own pass mark. A subject whose
            // theory, practical or internal marks fall short is failed whatever the
            // total percentage says: the fail grade, grade point 0.
            if (!IsStudentPassing(result, offering, isSupplementary))
            {
                var failing = FailingGrade(gradingScheme ?? ResolveSchemeForProgram(offering.ProgramId));
                result.GradeLetter = failing.GradeLetter;
                result.Remarks = "Fail";
                return;
            }

            result.GradeLetter = overall.GradeLetter;
            result.Remarks = isSupplementary ? "Pass" : overall.Remark;
        }
    }

    public GradeResult FailingGrade(Domain.Entities.GradingScheme? gradingScheme)
    {
        // The scheme's lowest failing band, which is what a total below the lowest
        // pass band would also have got; "F" with 0 points when the scheme has none.
        var band = gradingScheme?.GradeDefinitions?
            .Where(gd => !gd.IsPass)
            .OrderBy(gd => gd.MinPercentage)
            .ThenBy(gd => gd.DisplayOrder)
            .FirstOrDefault();

        return band == null
            ? new GradeResult { GradeLetter = "F", GradePoint = 0m, IsPass = false, Remark = "Fail" }
            : new GradeResult { GradeLetter = band.GradeLetter, GradePoint = band.GradePoint, IsPass = false, Remark = band.Remark ?? "Fail" };
    }

    /// <summary>
    /// The percentage a grade is decided on: worked out in decimal and rounded once, to
    /// two places, half away from zero. 67 out of 75 is 89.33, not 89.33333206176758.
    /// </summary>
    private static decimal ToPercentage(float obtained, float fullMarks)
    {
        const float limit = 1_000_000f;
        if (!float.IsFinite(obtained) || !float.IsFinite(fullMarks) || fullMarks <= 0
            || Math.Abs(obtained) > limit || fullMarks > limit)
            throw new InvalidOperationException(
                $"Marks {obtained} out of {fullMarks} cannot be graded: both must be ordinary numbers and full marks must be above zero.");

        return Math.Round((decimal)obtained / (decimal)fullMarks * 100m, 2, MidpointRounding.AwayFromZero);
    }

    private GradeResult ResolvePercentage(decimal percentage, Domain.Entities.GradingScheme? gradingScheme)
    {
        if (gradingScheme?.GradeDefinitions != null && gradingScheme.GradeDefinitions.Count != 0)
        {
            // The grade is the highest band whose floor the percentage reaches. Bands are
            // stored with whole-number ceilings (80-89, 90-100), so also requiring
            // "percentage <= ceiling" left 89.33% in no band at all, and the old fallback
            // then graded it C. A scheme that has no band for a percentage is a setup
            // error to fix, never something to guess around.
            var matched = gradingScheme.GradeDefinitions
                .Where(gd => percentage >= gd.MinPercentage)
                .OrderByDescending(gd => gd.MinPercentage)
                .ThenBy(gd => gd.DisplayOrder)
                .FirstOrDefault()
                ?? throw new InvalidOperationException(
                    $"No grade band covers {percentage}% in grading scheme {gradingScheme.Id} ('{gradingScheme.Name}'). Check the marks and the scheme's lowest band.");

            return new GradeResult
            {
                GradeLetter = matched.GradeLetter,
                GradePoint = matched.GradePoint,
                IsPass = matched.IsPass,
                Remark = matched.Remark
            };
        }

        // No grading scheme is mapped to the program at all: the built-in pass/fail scale.
        return new GradeResult
        {
            GradeLetter = percentage >= 40 ? "C" : "F",
            GradePoint = percentage >= 40 ? 2.0m : 0.0m,
            IsPass = percentage >= 40,
            Remark = percentage >= 40 ? "Pass" : "Fail"
        };
    }

    private static GradeResult NoPart()
    {
        return new GradeResult { GradeLetter = "", GradePoint = 0m, IsPass = true, Remark = "N/A" };
    }

    public decimal? GetGradePointValue(string gradeLetter, Domain.Entities.GradingScheme gradingScheme)
    {
        if (string.IsNullOrWhiteSpace(gradeLetter) || gradingScheme?.GradeDefinitions == null)
            return null;

        // Read from the scheme already in memory. Never cache this across requests: an
        // edited grade point would then keep its old value until the app restarts.
        return gradingScheme.GradeDefinitions
            .Where(gd => gd.GradeLetter == gradeLetter)
            .Select(gd => (decimal?)gd.GradePoint)
            .FirstOrDefault();
    }

    public bool IsStudentPassing(ExamSubjectResult result, SubjectOffering offering, bool isSupplementary = false)
    {
        var status = MarkStatusRules.Combine(result.TheoryMarkStatus, result.PracticalMarkStatus, result.InternalMarkStatus);
        if (status != MarkStatus.Normal)
            return false;

        return IsStudentPassing(result.ObtainedMarksTheory, result.ObtainedMarksPractical, result.ObtainedMarksTheoryInternal, offering, isSupplementary);
    }

    public bool IsStudentPassing(float? theoryMarks, float? practicalMarks, SubjectOffering offering, bool isSupplementary = false) =>
        IsStudentPassing(theoryMarks, practicalMarks, null, offering, isSupplementary);

    public bool IsStudentPassing(float? theoryMarks, float? practicalMarks, float? theoryInternalMarks, SubjectOffering offering, bool isSupplementary = false)
    {
        // Each component is judged against its own pass mark, as FWUEMIS did, and only
        // once it has been entered: a mark still missing neither passes nor fails.
        if (offering.HasTheory && theoryMarks.HasValue && offering.TheoryPassMarks.HasValue
            && theoryMarks.Value < offering.TheoryPassMarks.Value)
            return false;

        if (offering.HasPractical && practicalMarks.HasValue && offering.PracticalPassMarks.HasValue
            && practicalMarks.Value < offering.PracticalPassMarks.Value)
            return false;

        if (offering.HasInternal && theoryInternalMarks.HasValue && offering.InternalTheoryPassMarks.HasValue
            && theoryInternalMarks.Value < offering.InternalTheoryPassMarks.Value)
            return false;

        return true;
    }

    public float CalculateTotalMarks(float? theory, float? practical, float? theoryInternal, float? practicalInternal)
    {
        float total = 0;
        if (theory.HasValue) total += theory.Value;
        if (practical.HasValue) total += practical.Value;
        if (theoryInternal.HasValue) total += theoryInternal.Value;
        if (practicalInternal.HasValue) total += practicalInternal.Value;
        return total;
    }
}
