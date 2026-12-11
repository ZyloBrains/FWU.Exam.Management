namespace FWU.Exam.Management.Application.Interfaces;

/// <summary>
/// Makes a change to a user's access take effect on that user's next request, instead of
/// when their sign-in is next re-checked or their cached details next expire.
/// </summary>
public interface IUserAccessChangeTracker
{
    /// <summary>
    /// Call after changing a user's roles, status, password, faculty or college, and
    /// after deleting the account.
    /// </summary>
    Task RecordChangeAsync(string userId);

    /// <summary>
    /// True when a change was recorded for the user at or after the given time, which
    /// is when their sign-in cookie was issued.
    /// </summary>
    bool ChangedSince(string userId, DateTimeOffset issuedUtc);
}
