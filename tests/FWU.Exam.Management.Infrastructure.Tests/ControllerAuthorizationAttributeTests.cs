using System.Reflection;
using FWU.Exam.Management.Web.Authorization;
using FWU.Exam.Management.Web.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

// Readiness audit (SEC-4): new tests.
/// <summary>
/// ASP.NET Core evaluates authorization attributes only on controller classes and on
/// public action methods. An attribute left on a private helper compiles, reads as
/// though it protects something, and does nothing.
/// </summary>
public class ControllerAuthorizationAttributeTests
{
    [Fact]
    public void DeletingAUser_ThroughTheConfirmationForm_NeedsTheDeletePermission()
    {
        var action = typeof(UserController).GetMethod("DeleteConfirmed", BindingFlags.Instance | BindingFlags.Public);

        Assert.NotNull(action);
        Assert.Contains(action!.GetCustomAttributes<RequirePermissionAttribute>(), a => a.Permission == "users.delete");
    }

    [Fact]
    public void NoAuthorizationAttribute_SitsOnAMethodTheFrameworkNeverChecks()
    {
        var offenders = typeof(UserController).Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract)
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(method => method.GetCustomAttributes<AuthorizeAttribute>(inherit: false).Any())
                .Select(method => $"{type.Name}.{method.Name}"))
            .ToList();

        Assert.True(offenders.Count == 0,
            "Authorization attributes on non-public methods are ignored: " + string.Join(", ", offenders));
    }
}
