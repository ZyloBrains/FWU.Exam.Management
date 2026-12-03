using FWU.Exam.Management.Domain.Entities.Payments;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure.Services;

namespace FWU.Exam.Management.Web.Authorization;

/// <summary>
/// Who may manage an exam office's online payment gateway configuration (eSewa, Khalti).
/// A super admin manages any office's. A tenant admin manages only the Standard tenant they
/// work in: in a Central office the tenant filter shows every office's configuration, and the
/// Central office's own merchant account is not theirs, so the screens refuse them there.
/// A faculty admin only ends up in a Central office when their faculty has no active tenant.
/// </summary>
public static class PaymentGatewayAccess
{
    public static bool CanManage(IUserContext user, ITenantContext tenant) =>
        user.IsSuperAdmin || (!tenant.IsCentralTenant && tenant.TenantId > 0);

    /// <summary>
    /// What saving a configuration means for students, appended to the success message.
    /// </summary>
    public static string OfferNote(string provider, PaymentType paymentType, bool added)
    {
        var gateway = PaymentTypeProvisioning.DisplayName(provider);
        if (added)
            return $" The payment type \"{paymentType.PaymentTypeName}\" was added, so students can now pay by {gateway}.";
        return paymentType.IsActive
            ? $" Students can pay by {gateway}."
            : $" The payment type \"{paymentType.PaymentTypeName}\" is switched off, so students are not offered {gateway} until it is switched on under Payment Types.";
    }
}
