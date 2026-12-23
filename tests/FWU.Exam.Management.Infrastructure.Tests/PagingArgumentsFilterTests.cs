using System.Reflection;
using FWU.Exam.Management.Web.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

public class PagingArgumentsFilterTests
{
    [Theory]
    [InlineData(0, 25)]
    [InlineData(-5, 25)]
    [InlineData(1, 1)]
    [InlineData(100, 100)]
    [InlineData(101, 100)]
    [InlineData(int.MaxValue, 100)]
    public void PageSize_StaysBetweenOneAndOneHundred(int requested, int expected) =>
        Assert.Equal(expected, Run(requested, page: 2).PageSize);

    [Theory]
    [InlineData(9999, 9999)]
    [InlineData(400000, 9999)]
    [InlineData(0, 25)]
    public void PageSize_MayReachTheDeclaredLimit(int requested, int expected) =>
        Assert.Equal(expected, Run(requested, page: 2, new MaxPageSizeAttribute(MaxPageSizeAttribute.ShowAll)).PageSize);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(5000, 5000)]
    public void Page_IsOnlyRaisedToOne(int requested, int expected) =>
        Assert.Equal(expected, Run(10, requested).Page);

    private static void ListAction(int page = 1, int pageSize = 25)
    {
    }

    private static (int Page, int PageSize) Run(int pageSize, int page, params object[] metadata)
    {
        var method = typeof(PagingArgumentsFilterTests).GetMethod(nameof(ListAction), BindingFlags.NonPublic | BindingFlags.Static)!;
        var descriptor = new ControllerActionDescriptor
        {
            EndpointMetadata = [.. metadata],
            Parameters = [.. method.GetParameters().Select(p => new ControllerParameterDescriptor
            {
                Name = p.Name!,
                ParameterType = p.ParameterType,
                ParameterInfo = p
            })]
        };
        var arguments = new Dictionary<string, object?> { ["page"] = page, ["pageSize"] = pageSize };
        var context = new ActionExecutingContext(
            new ActionContext(new DefaultHttpContext(), new RouteData(), descriptor), [], arguments, new object());

        new PagingArgumentsFilter().OnActionExecuting(context);

        return ((int)arguments["page"]!, (int)arguments["pageSize"]!);
    }
}
