using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Web.Helpers;
using FWU.Exam.Management.Web.ViewModels;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// FWUEMIS parity P4: the student's program summary. The CGPA is the credit-weighted
/// mean of grade points over the latest attempt of every subject on the published
/// marksheets, and the division is the grading scheme's CGPA band that contains it.
/// </summary>
public class StudentProgramSummaryTests
{
    private static MarksheetSubjectViewModel Subject(string code, string grade, decimal? gradeValue, float credits = 3, bool? passed = null) => new()
    {
        SubjectCode = code,
        SubjectName = code + " name",
        Grade = grade,
        GradeValue = gradeValue,
        CreditHours = credits,
        IsPassed = passed ?? (grade != "F" && grade != "Abs")
    };

    private static MarksheetViewModel Sheet(int scheduleId, bool published, params MarksheetSubjectViewModel[] subjects) => new()
    {
        ExamScheduleId = scheduleId,
        IsPublished = published,
        Subjects = subjects.ToList()
    };

    private static GradingScheme SchemeWithDivisions() => new()
    {
        Id = 1,
        Name = "UG",
        DivisionRules =
        [
            new DivisionRule { Id = 1, GradingSchemeId = 1, MinCgpa = 3.60m, MaxCgpa = 4.00m, Name = "Distinction", NameNepali = "विशिष्ट", DisplayOrder = 1 },
            new DivisionRule { Id = 2, GradingSchemeId = 1, MinCgpa = 3.00m, MaxCgpa = 3.59m, Name = "First", NameNepali = "प्रथम", DisplayOrder = 2 },
            new DivisionRule { Id = 3, GradingSchemeId = 1, MinCgpa = 2.40m, MaxCgpa = 2.99m, Name = "Second", NameNepali = "द्वितीय", DisplayOrder = 3 },
            new DivisionRule { Id = 4, GradingSchemeId = 1, MinCgpa = 2.00m, MaxCgpa = 2.39m, Name = "Pass", NameNepali = "पास", DisplayOrder = 4 }
        ]
    };

    [Fact]
    public void UnpublishedMarksheets_AreIgnored()
    {
        var sheets = new List<MarksheetViewModel>
        {
            Sheet(10, published: true, Subject("MTH", "A", 4.0m)),
            Sheet(20, published: false, Subject("PHY", "F", 0m))
        };

        var summary = StudentProgramSummary.Build(sheets, SchemeWithDivisions());

        Assert.Equal(1, summary.PublishedExams);
        Assert.Equal(1, summary.SubjectsCounted);
        Assert.Equal(4.00m, summary.Cgpa);
        Assert.False(summary.HasFailedSubject);
    }

    [Fact]
    public void LatestAttemptPerSubject_Wins()
    {
        var sheets = new List<MarksheetViewModel>
        {
            Sheet(10, published: true, Subject("MTH", "F", 0m), Subject("ENG", "B", 3.0m)),
            // The re-sit of MTH on a later schedule replaces the F.
            Sheet(30, published: true, Subject("mth", "A", 4.0m))
        };

        var summary = StudentProgramSummary.Build(sheets, SchemeWithDivisions());

        Assert.Equal(2, summary.SubjectsCounted);
        Assert.Equal(6m, summary.CreditsCounted);
        Assert.Equal(3.50m, summary.Cgpa);
        Assert.False(summary.HasFailedSubject);
        Assert.Equal("First", summary.DivisionName);
    }

    [Fact]
    public void Cgpa_IsCreditWeighted_AndRoundedToTwoPlaces()
    {
        var sheets = new List<MarksheetViewModel>
        {
            Sheet(10, published: true, Subject("A1", "A", 4.0m, credits: 3), Subject("B1", "B", 3.0m, credits: 1), Subject("C1", "C", 2.0m, credits: 2))
        };

        var summary = StudentProgramSummary.Build(sheets, SchemeWithDivisions());

        // (12 + 3 + 4) / 6 = 3.1666... -> 3.17
        Assert.Equal(6m, summary.CreditsCounted);
        Assert.Equal(3.17m, summary.Cgpa);
        Assert.Equal("First", summary.DivisionName);
        Assert.Equal("प्रथम", summary.DivisionNameNepali);
    }

    [Fact]
    public void FailedSubject_CountsWithZeroPoints_AndFlagsTheSummary()
    {
        var sheets = new List<MarksheetViewModel>
        {
            Sheet(10, published: true, Subject("MTH", "A", 4.0m), Subject("PHY", "F", null))
        };

        var summary = StudentProgramSummary.Build(sheets, SchemeWithDivisions());

        Assert.Equal(2, summary.SubjectsCounted);
        Assert.Equal(2.00m, summary.Cgpa);
        Assert.True(summary.HasFailedSubject);
        Assert.Equal("Pass", summary.DivisionName);
    }

    [Fact]
    public void TokenGrade_CountsWithZeroPoints()
    {
        var sheets = new List<MarksheetViewModel>
        {
            Sheet(10, published: true, Subject("MTH", "A", 4.0m), Subject("PHY", "Abs", null, passed: false))
        };

        var summary = StudentProgramSummary.Build(sheets, SchemeWithDivisions());

        Assert.Equal(2.00m, summary.Cgpa);
        Assert.True(summary.HasFailedSubject);
    }

    [Fact]
    public void UnknownLetterOrNoCredits_IsSkipped()
    {
        var sheets = new List<MarksheetViewModel>
        {
            Sheet(10, published: true, Subject("MTH", "A", 4.0m), Subject("XYZ", "Q", null, passed: true), Subject("ZER", "B", 3.0m, credits: 0))
        };

        var summary = StudentProgramSummary.Build(sheets, SchemeWithDivisions());

        Assert.Equal(1, summary.SubjectsCounted);
        Assert.Equal(4.00m, summary.Cgpa);
    }

    [Fact]
    public void Division_ComesFromTheSchemesBands()
    {
        var sheets = new List<MarksheetViewModel>
        {
            Sheet(10, published: true, Subject("A1", "A", 3.7m), Subject("B1", "A", 3.6m))
        };

        var summary = StudentProgramSummary.Build(sheets, SchemeWithDivisions());

        Assert.Equal(3.65m, summary.Cgpa);
        Assert.True(summary.HasDivisionRules);
        Assert.Equal("Distinction", summary.DivisionName);
        Assert.Equal("विशिष्ट", summary.DivisionNameNepali);
    }

    [Fact]
    public void SchemeWithoutBands_GivesNoDivision()
    {
        var sheets = new List<MarksheetViewModel> { Sheet(10, published: true, Subject("A1", "A", 4.0m)) };

        var summary = StudentProgramSummary.Build(sheets, new GradingScheme { Id = 2, Name = "No bands" });

        Assert.False(summary.HasDivisionRules);
        Assert.Equal(4.00m, summary.Cgpa);
        Assert.Null(summary.DivisionName);

        var noScheme = StudentProgramSummary.Build(sheets, null);
        Assert.False(noScheme.HasDivisionRules);
        Assert.Null(noScheme.DivisionName);
    }

    [Fact]
    public void NoPublishedExams_GivesNoCgpa()
    {
        var sheets = new List<MarksheetViewModel> { Sheet(10, published: false, Subject("A1", "A", 4.0m)) };

        var summary = StudentProgramSummary.Build(sheets, SchemeWithDivisions());

        Assert.Equal(0, summary.PublishedExams);
        Assert.Equal(0, summary.SubjectsCounted);
        Assert.Null(summary.Cgpa);
        Assert.Null(summary.DivisionName);
    }
}
