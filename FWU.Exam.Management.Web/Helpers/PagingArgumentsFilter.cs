using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// Keeps the paging arguments of every list action in range. The "Previous" link on
/// the first page of a list points at page 0, and a page below 1 reaches SQL Server as
/// a negative OFFSET, which fails the whole request. A page below 1 becomes page 1; a
/// page size below 1 becomes the action's own default. A page size above the limit, which
/// could read a whole table in one request, becomes the limit: 100 unless the controller
/// or action declares its own with <see cref="MaxPageSizeAttribute"/>.
/// </summary>
public sealed class PagingArgumentsFilter : IActionFilter
{
    private const int FallbackPageSize = 10;
    private const int DefaultMaxPageSize = 100;

    public void OnActionExecuting(ActionExecutingContext context)
    {
        foreach (var parameter in context.ActionDescriptor.Parameters)
        {
            if (!context.ActionArguments.TryGetValue(parameter.Name, out var value) || value is not int number)
                continue;

            if (string.Equals(parameter.Name, "page", StringComparison.OrdinalIgnoreCase))
            {
                if (number < 1)
                    context.ActionArguments[parameter.Name] = 1;
            }
            else if (string.Equals(parameter.Name, "pageSize", StringComparison.OrdinalIgnoreCase))
            {
                if (number < 1)
                {
                    var declaredDefault = (parameter as ControllerParameterDescriptor)?.ParameterInfo.DefaultValue;
                    context.ActionArguments[parameter.Name] = declaredDefault is int size and >= 1 ? size : FallbackPageSize;
                    continue;
                }

                // An attribute on the action comes after its controller's, so the last one wins.
                var max = context.ActionDescriptor.EndpointMetadata
                    .OfType<MaxPageSizeAttribute>()
                    .LastOrDefault()?.Value ?? DefaultMaxPageSize;
                if (number > max)
                    context.ActionArguments[parameter.Name] = max;
            }
        }
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }
}

/// <summary>
/// The largest page size a controller or action accepts, for lists that offer "All".
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class MaxPageSizeAttribute(int value) : Attribute
{
    /// <summary>The value the "All" choice of a page size list sends.</summary>
    public const int ShowAll = 9999;

    public int Value { get; } = value;
}
