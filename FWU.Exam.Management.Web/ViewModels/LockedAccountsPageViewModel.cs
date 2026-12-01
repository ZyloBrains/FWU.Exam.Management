namespace FWU.Exam.Management.Web.ViewModels;

public class LockedAccountsPageViewModel
{
    public string? Search { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public int TotalCount { get; set; }
    public int TotalPages { get; set; }
    public List<LockedAccountViewModel> Accounts { get; set; } = [];
}

public class LockedAccountViewModel
{
    public string Id { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public string? FacultyName { get; set; }
    public string? CollegeName { get; set; }
    public DateTimeOffset? LockoutEnd { get; set; }
    public int FailedAttemptCount { get; set; }
}
