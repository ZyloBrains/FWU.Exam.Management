using System.Reflection;
using FWU.Exam.Management.Web.Areas.Subjects.Controllers;
using FWU.Exam.Management.Web.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

// Readiness audit (SEC-5): new tests.
/// <summary>
/// The application has no global antiforgery filter, so each action that changes data
/// has to ask for the request token itself. These tests fail when a new one forgets.
/// </summary>
public class AntiforgeryCoverageTests
{
    private static readonly string[] StateChangingVerbs = ["POST", "PUT", "PATCH", "DELETE"];

    [Fact]
    public void EveryActionThatChangesData_ChecksTheRequestToken()
    {
        var unprotected = ControllerActions()
            .Where(action => ChangesData(action.Method) && !ChecksToken(action.Controller, action.Method))
            .Select(action => $"{action.Controller.Name}.{action.Method.Name}")
            .OrderBy(name => name)
            .ToList();

        Assert.True(unprotected.Count == 0,
            "These actions accept a state-changing request without [ValidateAntiForgeryToken]: " + string.Join(", ", unprotected));
    }

    [Fact]
    public void NoAction_OptsOutOfTheRequestToken()
    {
        var optedOut = ControllerActions()
            .Where(action => action.Method.GetCustomAttributes<IgnoreAntiforgeryTokenAttribute>().Any()
                             || action.Controller.GetCustomAttributes<IgnoreAntiforgeryTokenAttribute>().Any())
            .Select(action => $"{action.Controller.Name}.{action.Method.Name}")
            .ToList();

        Assert.True(optedOut.Count == 0,
            "These actions carry [IgnoreAntiforgeryToken]: " + string.Join(", ", optedOut));
    }

    [Fact]
    public void ArchivingASubjectOffering_CannotBeDoneByFollowingALink()
    {
        var action = typeof(SubjectOfferingsController).GetMethod("Archive", BindingFlags.Instance | BindingFlags.Public);

        Assert.NotNull(action);
        var verbs = action!.GetCustomAttributes<HttpMethodAttribute>().SelectMany(a => a.HttpMethods).ToList();
        Assert.Equal(["POST"], verbs);
        Assert.True(ChecksToken(typeof(SubjectOfferingsController), action));
    }

    private static IEnumerable<(Type Controller, MethodInfo Method)> ControllerActions() =>
        typeof(UserController).Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract)
            .SelectMany(type => type
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(method => !method.IsSpecialName && !method.GetCustomAttributes<NonActionAttribute>().Any())
                .Select(method => (type, method)));

    private static bool ChangesData(MethodInfo method) =>
        method.GetCustomAttributes<HttpMethodAttribute>()
            .SelectMany(attribute => attribute.HttpMethods)
            .Any(verb => StateChangingVerbs.Contains(verb, StringComparer.OrdinalIgnoreCase));

    private static bool ChecksToken(Type controller, MethodInfo method) =>
        method.GetCustomAttributes<ValidateAntiForgeryTokenAttribute>().Any()
        || controller.GetCustomAttributes<ValidateAntiForgeryTokenAttribute>().Any()
        || controller.GetCustomAttributes<AutoValidateAntiforgeryTokenAttribute>().Any();
}
