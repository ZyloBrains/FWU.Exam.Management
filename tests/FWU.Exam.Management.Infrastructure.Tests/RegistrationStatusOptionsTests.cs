using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Web.Helpers;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// The admin approval step (CollegeVerified to AdminVerified) was removed. The exam
/// office's status dropdown no longer offers AdminVerified, except on a form that already
/// has it, and such a form still counts as cleared for the exam.
/// </summary>
public class RegistrationStatusOptionsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(RegistrationStatus.Pending)]
    [InlineData(RegistrationStatus.CollegeVerified)]
    [InlineData(RegistrationStatus.Registered)]
    public void AdminVerified_IsNotOffered_ForANewOrOtherForm(RegistrationStatus? current)
    {
        var allowed = RegistrationStatusOptions.Allowed(current);

        Assert.DoesNotContain(RegistrationStatus.AdminVerified, allowed);
        Assert.Equal(Enum.GetValues<RegistrationStatus>().Length - 1, allowed.Count);
    }

    [Fact]
    public void AdminVerified_IsKept_ForAFormThatAlreadyHasIt()
    {
        var allowed = RegistrationStatusOptions.Allowed(RegistrationStatus.AdminVerified);

        Assert.Contains(RegistrationStatus.AdminVerified, allowed);
        Assert.Equal(Enum.GetValues<RegistrationStatus>().Length, allowed.Count);
    }

    [Theory]
    [InlineData(RegistrationStatus.Pending, "Pending")]
    [InlineData(RegistrationStatus.CollegeVerified, "Approved")]
    [InlineData(RegistrationStatus.AdminVerified, "Admin Verified")]
    [InlineData(RegistrationStatus.Registered, "Registered")]
    [InlineData(RegistrationStatus.Withheld, "Withheld")]
    [InlineData(RegistrationStatus.Rejected, "Rejected")]
    public void Label_ShowsTheCollegesApprovalAsApproved(RegistrationStatus status, string label)
    {
        Assert.Equal(label, RegistrationStatusOptions.Label(status));
    }

    [Fact]
    public void Label_FallsBackToTheValue_ForAStatusWithNoName()
    {
        Assert.Equal("0", RegistrationStatusOptions.Label((RegistrationStatus)0));
    }

    [Fact]
    public void AnExistingAdminVerifiedForm_IsStillCleared()
    {
        Assert.True(RegistrationStatusRules.IsCleared(RegistrationStatus.AdminVerified));
    }
}
