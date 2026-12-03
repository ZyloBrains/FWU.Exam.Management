using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Entities.Subjects;
using FWU.Exam.Management.Web.Helpers;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Product review R1: a student sees marks, grades, GPA and pass/fail only for a
/// published result, that is, one with a ResultRecord for the exam schedule. Marks
/// that are entered, even submitted, but not published stay off the marksheet.
/// </summary>
public class StudentMarksheetsTests
{
    private const int PublishedScheduleId = 10;
    private const int UnpublishedScheduleId = 20;

    private static readonly IReadOnlyDictionary<string, decimal> GradePoints =
        new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase) { ["A"] = 3.7m, ["F"] = 0m };

    private static StudentRegistration Student() => new()
    {
        Id = 1,
        RegistrationNumber = "2081-01-0001",
        FirstName = "Sita",
        LastName = "Bhatta"
    };

    /// <summary>An exam form with one passed and one failed subject, both submitted.</summary>
    private static ExamRegistration FormWithSubmittedMarks(int id, int examScheduleId) => new()
    {
        Id = id,
        ExamScheduleId = examScheduleId,
        IsActive = true,
        SymbolNumber = $"S-{id}",
        ExamSchedule = new ExamSchedule { Id = examScheduleId, ExamScheduleName = $"Schedule {examScheduleId}" },
        ExamSubjectResults =
        [
            Result(id * 100 + 1, id, subjectOfferingId: 1, "Mathematics", "A", theory: 80),
            Result(id * 100 + 2, id, subjectOfferingId: 2, "Physics", "F", theory: 12)
        ]
    };

    private static ExamSubjectResult Result(int id, int examRegistrationId, int subjectOfferingId, string subject, string grade, float theory) => new()
    {
        Id = id,
        ExamRegistrationId = examRegistrationId,
        SubjectOfferingId = subjectOfferingId,
        IsActive = true,
        IsSubmitted = true,
        GradeLetter = grade,
        GradeLetterTheory = grade,
        ObtainedMarksTheory = theory,
        ObtainedMarks = theory,
        SubjectOffering = new SubjectOffering
        {
            Id = subjectOfferingId,
            SubjectCatalog = new SubjectCatalog { SubjectName = subject, SubjectCode = subject[..3].ToUpperInvariant(), CreditHours = 3 }
        }
    };

    private static ResultRecord Published(int examScheduleId) => new()
    {
        RegistrationNumber = "2081-01-0001",
        ExamScheduleId = examScheduleId,
        StudentName = "Sita Bhatta",
        SymbolNumber = "S-PUB",
        Gpa = "1.85",
        Result = "Fail"
    };

    [Fact]
    public void UnpublishedExam_IsListedWithoutMarksGradesOrOutcome()
    {
        var forms = new List<ExamRegistration> { FormWithSubmittedMarks(1, UnpublishedScheduleId) };

        var marksheet = Assert.Single(StudentMarksheets.Build(Student(), [], forms, GradePoints));

        Assert.False(marksheet.IsPublished);
        Assert.Equal(UnpublishedScheduleId, marksheet.ExamScheduleId);
        Assert.Equal("Schedule 20", marksheet.ExamSchedule);
        Assert.Empty(marksheet.Subjects);
        Assert.Null(marksheet.TotalGpa);
        Assert.Null(marksheet.TheoryGrade);
        Assert.Null(marksheet.PracticalGrade);
        Assert.Equal(StudentMarksheets.NotPublished, marksheet.Result);
        Assert.Equal(0, marksheet.TotalPassed);
        Assert.Equal(0, marksheet.TotalFailed);
    }

    [Fact]
    public void PublishedExam_ShowsSubjectsAndThePublishedOutcome()
    {
        var forms = new List<ExamRegistration> { FormWithSubmittedMarks(1, PublishedScheduleId) };

        var marksheet = Assert.Single(
            StudentMarksheets.Build(Student(), [Published(PublishedScheduleId)], forms, GradePoints));

        Assert.True(marksheet.IsPublished);
        Assert.Equal("Fail", marksheet.Result);
        Assert.Equal("1.85", marksheet.TotalGpa);
        Assert.Equal(2, marksheet.Subjects.Count);

        var maths = Assert.Single(marksheet.Subjects, s => s.SubjectName == "Mathematics");
        Assert.Equal("A", maths.Grade);
        Assert.Equal("Pass", maths.Status);
        Assert.Equal(80f, maths.TheoryMarks);

        var physics = Assert.Single(marksheet.Subjects, s => s.SubjectName == "Physics");
        Assert.Equal("F", physics.Grade);
        Assert.Equal("Fail", physics.Status);
    }

    [Fact]
    public void OnlyThePublishedExamCarriesMarks_WhenAStudentHasBoth()
    {
        var forms = new List<ExamRegistration>
        {
            FormWithSubmittedMarks(1, PublishedScheduleId),
            FormWithSubmittedMarks(2, UnpublishedScheduleId)
        };

        var marksheets = StudentMarksheets.Build(Student(), [Published(PublishedScheduleId)], forms, GradePoints);

        Assert.Equal(2, marksheets.Count);
        Assert.NotEmpty(Assert.Single(marksheets, m => m.ExamScheduleId == PublishedScheduleId).Subjects);

        var unpublished = Assert.Single(marksheets, m => m.ExamScheduleId == UnpublishedScheduleId);
        Assert.False(unpublished.IsPublished);
        Assert.Empty(unpublished.Subjects);
    }

    [Fact]
    public void SeveralFormsForOneUnpublishedExam_GiveOneEntry()
    {
        var forms = new List<ExamRegistration>
        {
            FormWithSubmittedMarks(1, UnpublishedScheduleId),
            FormWithSubmittedMarks(2, UnpublishedScheduleId)
        };

        var marksheet = Assert.Single(StudentMarksheets.Build(Student(), [], forms, GradePoints));

        Assert.Empty(marksheet.Subjects);
    }

    [Fact]
    public void ScheduleFilter_KeepsOnlyThatExam_PublishedOrNot()
    {
        var forms = new List<ExamRegistration>
        {
            FormWithSubmittedMarks(1, PublishedScheduleId),
            FormWithSubmittedMarks(2, UnpublishedScheduleId)
        };
        var records = new[] { Published(PublishedScheduleId) };

        var published = Assert.Single(
            StudentMarksheets.Build(Student(), records, forms, GradePoints, PublishedScheduleId));
        Assert.True(published.IsPublished);

        var unpublished = Assert.Single(
            StudentMarksheets.Build(Student(), records, forms, GradePoints, UnpublishedScheduleId));
        Assert.False(unpublished.IsPublished);
        Assert.Empty(unpublished.Subjects);
    }
}
