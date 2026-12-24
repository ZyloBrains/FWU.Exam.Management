using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Permissions;
using FWU.Exam.Management.Web.Navigation;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// The Student Portal section of the menu: the links a student sees and the permissions behind them.
/// The Marksheet and Re-evaluation items were hidden until Dec 2026 while the marksheet could show
/// unpublished marks; the marksheet now shows only published results (R1), so they are back.
/// </summary>
public class StudentPortalMenuTests
{
    private static MenuSection StudentPortal() =>
        Assert.Single(AppMenu.Sections, s => s.RoleGate == Role.Student);

    [Fact]
    public void StudentPortal_ShowsMarksheetAndReEvaluation()
    {
        var items = StudentPortal().Items;

        var marksheet = Assert.Single(items, i => i.Label == "Marksheet");
        Assert.Equal(new[] { Permissions.StudentPortalMarksheet }, marksheet.Permissions);
        Assert.Equal("Students", marksheet.Target.Area);
        Assert.Equal("StudentDashboard", marksheet.Target.Controller);
        Assert.Equal("Marksheet", marksheet.Target.Action);

        var retotal = Assert.Single(items, i => i.Label == "Re-evaluation");
        Assert.Equal(new[] { Permissions.RetotalingView }, retotal.Permissions);
        Assert.Equal("RetotalRequests", retotal.Target.Action);
    }

    [Fact]
    public void StudentPortal_ShowsNotices_BehindTheNoticesPermission()
    {
        var notices = Assert.Single(StudentPortal().Items, i => i.Label == "Notices");

        Assert.Equal(new[] { Permissions.StudentPortalNotices }, notices.Permissions);
        Assert.Equal("Students", notices.Target.Area);
        Assert.Equal("StudentDashboard", notices.Target.Controller);
        Assert.Equal("Notices", notices.Target.Action);
        Assert.Contains("notice", notices.Aliases);
    }

    [Fact]
    public void StudentPortal_MenuPermissions_AreAllGrantedToTheStudentRole()
    {
        var granted = Permissions.RolePermissions[Role.Student];

        foreach (var item in StudentPortal().Items)
            Assert.Contains(item.Permissions, p => granted.Contains(p));
    }

    [Fact]
    public void StudentPortalNotices_IsCatalogued_InTheStudentPortalGroup()
    {
        Assert.Equal("student.portal.notices", Permissions.StudentPortalNotices);

        var entry = Assert.Single(Permissions.All, p => p.Name == Permissions.StudentPortalNotices);
        Assert.Equal("Notices", entry.DisplayName);
        Assert.Equal("student.portal", entry.Group);
    }
}
