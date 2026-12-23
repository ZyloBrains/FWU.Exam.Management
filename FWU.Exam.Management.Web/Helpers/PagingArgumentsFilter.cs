using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// Keeps the paging arguments of every list action in range. The "Previous" link on
/// the first page of a list points at page 0, and a page below 1 reaches SQL Server as
/// a negative OFFSET, which fails the whole request. A page below 1 becomes page 1; a
/// page size below 1 becomes the action's own default.
/// </summary>
public sealed class PagingArgumentsFilter : IActionFilter
{
    private const int FallbackPageSize = 10;

    public void OnActionExecuting(ActionExecutingContext context)
    {
        foreach (var parameter in context.ActionDescriptor.Parameters)
        {
            if (!context.ActionArguments.TryGetValue(parameter.Name, out var value) || value is not int number || number >= 1)
                continue;

            if (string.Equals(parameter.Name, "page", StringComparison.OrdinalIgnoreCase))
            {
                context.ActionArguments[parameter.Name] = 1;
            }
            else if (string.Equals(parameter.Name, "pageSize", StringComparison.OrdinalIgnoreCase))
            {
                var declaredDefault = (parameter as ControllerParameterDescriptor)?.ParameterInfo.DefaultValue;
                context.ActionArguments[parameter.Name] = declaredDefault is int size and >= 1 ? size : FallbackPageSize;
            }
        }
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }
}
