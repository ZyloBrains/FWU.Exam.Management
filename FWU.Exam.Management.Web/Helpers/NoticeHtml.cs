using Ganss.Xss;

namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// Notices are written as HTML by tenant admins and read by everyone, SuperAdmins
/// included. Only harmless formatting is kept; script, event handlers, script-bearing
/// links, frames and form controls are dropped.
/// </summary>
public static class NoticeHtml
{
    // A notice has no reason to collect input, and a form in one could post a reader's
    // typing to another site.
    private static readonly string[] FormTags =
    [
        "form", "input", "button", "select", "option", "optgroup", "textarea",
        "fieldset", "legend", "label", "datalist", "output", "keygen", "meter", "progress"
    ];

    /// <summary>One instance is shared by the whole application; sanitizing is thread-safe.</summary>
    public static IHtmlSanitizer CreateSanitizer()
    {
        var sanitizer = new HtmlSanitizer();

        foreach (var tag in FormTags)
            sanitizer.AllowedTags.Remove(tag);

        sanitizer.AllowedSchemes.Add("mailto");
        sanitizer.AllowedSchemes.Add("tel");

        return sanitizer;
    }
}
