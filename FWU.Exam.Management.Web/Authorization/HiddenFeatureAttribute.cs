using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Configuration;

namespace FWU.Exam.Management.Web.Authorization;

/// <summary>
/// Marks a controller whose feature is outside the application's scope and must stay hidden:
/// every request answers 404 unless the configuration key <c>Features:{Feature}</c> is <c>true</c>.
/// It runs before authorization, so SuperAdmin (who bypasses the permission check) is kept out too.
/// Decided 26 December 2026: the application publishes semester examination results only, no
/// transcripts, certificates or convocation lists (see WORKPLAN.md, section 0).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class HiddenFeatureAttribute(string feature) : Attribute, IResourceFilter
{
    public string Feature { get; } = feature;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var configuration = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        if (!configuration.GetValue<bool>($"Features:{Feature}"))
            context.Result = new NotFoundResult();
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}

/// <summary>The feature names <see cref="HiddenFeatureAttribute"/> knows; each is a key under <c>Features</c> in configuration.</summary>
public static class HiddenFeatures
{
    /// <summary>Certificate register (transcripts, provisional, migration, original) and convocation lists.</summary>
    public const string CertificatesAndConvocations = "CertificatesAndConvocations";
}
