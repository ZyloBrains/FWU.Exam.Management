using System.ComponentModel.DataAnnotations;
using System.Reflection;
using FWU.Exam.Management.Domain.Enums;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// The statuses the exam office may pick for an exam form on the create and edit pages.
/// </summary>
/// <remarks>
/// The admin approval step was removed: nothing sets AdminVerified any more, so it is not
/// offered. A form that already has it (two in production, December 2026) still gets the
/// option, otherwise editing that form would quietly change its status to the first one
/// in the list.
/// </remarks>
public static class RegistrationStatusOptions
{
    public static IReadOnlyList<RegistrationStatus> Allowed(RegistrationStatus? current) =>
        Enum.GetValues<RegistrationStatus>()
            .Where(s => s != RegistrationStatus.AdminVerified || current == RegistrationStatus.AdminVerified)
            .ToList();

    /// <summary>
    /// The name the screens and exports show for a status, e.g. "Approved" for
    /// CollegeVerified. Taken from the enum's Display names, as the dropdown is.
    /// </summary>
    public static string Label(RegistrationStatus status) =>
        typeof(RegistrationStatus).GetField(status.ToString())?
            .GetCustomAttribute<DisplayAttribute>()?.GetName()
        ?? status.ToString();

    public static IEnumerable<SelectListItem> For(IHtmlHelper html, RegistrationStatus? current)
    {
        var allowed = Allowed(current).Select(s => ((int)s).ToString()).ToHashSet();
        return html.GetEnumSelectList<RegistrationStatus>().Where(item => allowed.Contains(item.Value));
    }
}
