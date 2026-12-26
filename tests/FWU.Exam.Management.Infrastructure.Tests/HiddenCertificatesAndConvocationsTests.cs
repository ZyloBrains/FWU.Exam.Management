using System.Reflection;
using FWU.Exam.Management.Domain.Entities.Permissions;
using FWU.Exam.Management.Web.Areas.Exams.Controllers;
using FWU.Exam.Management.Web.Authorization;
using FWU.Exam.Management.Web.Navigation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Scope decision of 26 December 2026: the application publishes semester examination results only.
/// The certificate register and the convocation lists stay in the code but are hidden: no menu entry,
/// no permission seeded to any role, and the controllers answer 404 unless the feature is switched on.
/// </summary>
public class HiddenCertificatesAndConvocationsTests
{
    private static readonly string[] RetiredNames =
    [
        Permissions.CertificatesView, Permissions.CertificatesIssue, Permissions.CertificatesReprint,
        Permissions.CertificatesReturn, Permissions.CertificatesCancel,
        Permissions.ConvocationsView, Permissions.ConvocationsManage,
    ];

    [Fact]
    public void Menu_HasNoCertificateOrConvocationEntry()
    {
        var items = AppMenu.Sections.SelectMany(s => s.Items).ToList();

        Assert.DoesNotContain(items, i => i.Target.Controller is "Certificates" or "Convocations");
        Assert.DoesNotContain(items, i => i.Permissions.Intersect(RetiredNames).Any());
        Assert.DoesNotContain(AppMenu.Sections.SelectMany(s => s.SectionActiveOns ?? []),
            r => r.Controller is "Certificates" or "Convocations");
    }

    [Fact]
    public void RetiredPermissions_AreNotSeeded_AndGrantedToNoRole()
    {
        Assert.Equal(RetiredNames.OrderBy(n => n), Permissions.Retired.Select(p => p.Name).OrderBy(n => n));
        Assert.DoesNotContain(Permissions.All, p => RetiredNames.Contains(p.Name));
        foreach (var (role, granted) in Permissions.RolePermissions)
            Assert.Empty(granted.Intersect(RetiredNames));
    }

    [Theory]
    [InlineData(typeof(CertificatesController))]
    [InlineData(typeof(ConvocationsController))]
    public void Controllers_CarryTheHiddenFeatureFilter(Type controller)
    {
        var attribute = controller.GetCustomAttribute<HiddenFeatureAttribute>();

        Assert.NotNull(attribute);
        Assert.Equal(HiddenFeatures.CertificatesAndConvocations, attribute.Feature);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("false", true)]
    [InlineData("true", false)]
    public void HiddenFeature_Answers404_UnlessTheFeatureIsOn(string? setting, bool expectNotFound)
    {
        var settings = new Dictionary<string, string?>();
        if (setting is not null)
            settings[$"Features:{HiddenFeatures.CertificatesAndConvocations}"] = setting;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration).BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = services };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        var context = new ResourceExecutingContext(actionContext, [], []);

        new HiddenFeatureAttribute(HiddenFeatures.CertificatesAndConvocations).OnResourceExecuting(context);

        if (expectNotFound)
            Assert.IsType<NotFoundResult>(context.Result);
        else
            Assert.Null(context.Result);
    }
}
