using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace FWU.Exam.Management.Web.Helpers;

/// <summary>
/// Entrance applicants have no account. The only proof that a visitor owns a payment
/// voucher is that they entered its code, name and phone on the Verify Payment page.
/// This remembers that proof for the browser that gave it, so the application form and
/// confirmation pages can refuse everyone else.
/// </summary>
public interface IEntranceVoucherAccess
{
    /// <summary>Records that this browser has verified the voucher.</summary>
    void Grant(HttpContext httpContext, int voucherId);

    /// <summary>True only when this browser verified the voucher recently.</summary>
    bool IsGranted(HttpContext httpContext, int voucherId);
}

/// <summary>
/// Keeps the verified voucher ids in a signed, encrypted, time-limited cookie. Nothing is
/// stored on the server, so it survives an app restart and works across instances as long
/// as the Data Protection key ring does. The key ring is not yet persisted or shared
/// (audit H21); until it is, a restart or a second instance makes the cookie unreadable.
/// </summary>
public sealed class EntranceVoucherAccess(IDataProtectionProvider dataProtectionProvider) : IEntranceVoucherAccess
{
    public const string CookieName = ".FWU.EntranceAccess";
    public const string ProtectorPurpose = "FWU.Exam.Management.EntranceVoucherAccess.v1";

    // Long enough to fill in the form with its uploads; short enough for a shared computer.
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(2);

    // One browser may fill in forms for several applicants (a help desk, a family).
    private const int MaxVouchers = 20;

    private static readonly object ItemsKey = new();

    private readonly ITimeLimitedDataProtector protector = dataProtectionProvider
        .CreateProtector(ProtectorPurpose)
        .ToTimeLimitedDataProtector();

    public void Grant(HttpContext httpContext, int voucherId)
    {
        if (voucherId <= 0) return;

        var voucherIds = Read(httpContext);
        voucherIds.Remove(voucherId);
        voucherIds.Add(voucherId);
        if (voucherIds.Count > MaxVouchers)
            voucherIds.RemoveRange(0, voucherIds.Count - MaxVouchers);

        var payload = string.Join(',', voucherIds.Select(id => id.ToString(CultureInfo.InvariantCulture)));

        // A session cookie: it ends when the browser closes, or after Lifetime if it stays open.
        httpContext.Response.Cookies.Append(CookieName, protector.Protect(payload, Lifetime), new CookieOptions
        {
            HttpOnly = true,
            Secure = httpContext.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            Path = "/"
        });
    }

    public bool IsGranted(HttpContext httpContext, int voucherId) =>
        voucherId > 0 && Read(httpContext).Contains(voucherId);

    private List<int> Read(HttpContext httpContext)
    {
        if (httpContext.Items[ItemsKey] is List<int> alreadyRead)
            return alreadyRead;

        var voucherIds = new List<int>();
        if (httpContext.Request.Cookies.TryGetValue(CookieName, out var cookie) && !string.IsNullOrEmpty(cookie))
        {
            try
            {
                foreach (var part in protector.Unprotect(cookie).Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
                        voucherIds.Add(id);
                }
            }
            catch (CryptographicException)
            {
                // Forged, altered or expired: treat as no access.
                voucherIds.Clear();
            }
        }

        httpContext.Items[ItemsKey] = voucherIds;
        return voucherIds;
    }
}
