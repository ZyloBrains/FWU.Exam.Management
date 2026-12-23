namespace FWU.Exam.Management.Domain.Constants;

/// <summary>
/// The result confirmation lock (FWUEMIS <c>IsResultConfirm</c>). Once an exam form's
/// result is confirmed, nothing that would change its marks or its result goes through:
/// marks entry, the marks sheet upload, the result import, the raw result editor and
/// republishing all refuse it with <see cref="LockedMessage"/>. Publishing confirms the
/// forms it publishes; Unlock, which needs the results.unconfirm permission, clears it.
/// </summary>
public static class ResultConfirmationRules
{
    public const string LockedMessage =
        "This student's result is confirmed. Unlock the results of this exam and college first (Publish Results page, permission results.unconfirm).";
}
