using FWU.Exam.Management.Domain.Enums;

namespace FWU.Exam.Management.Application.DTOs;

public class ExamFormAdminDto
{
    public int ExamRegistrationId { get; set; }
    public string? StudentName { get; set; }
    public string? RegistrationNumber { get; set; }
    public string? CollegeName { get; set; }
    public int? ExamScheduleId { get; set; }
    public string? ExamScheduleName { get; set; }
    public string? ProgramName { get; set; }
    public string? AcademicYearName { get; set; }
    public string? LevelName { get; set; }

    /// <summary>
    /// The form's own academic year and the exam program's level: with the exam, the key the
    /// "waiting for approval" counts are grouped by (SchedulePendingCountDto).
    /// </summary>
    public int AcademicYearId { get; set; }
    public int? LevelId { get; set; }

    public string? SemesterName { get; set; }
    public string? ExamTypeName { get; set; }
    public string? DateOfBirthAD { get; set; }
    public string? ContactNumber { get; set; }
    public decimal? FeeEnclosed { get; set; }
    public decimal? PaidAmount { get; set; }
    public string? PhotoPath { get; set; }
    public string? SignaturePath { get; set; }
    public List<ExamFormSubjectDto> Subjects { get; set; } = [];
    public RegistrationStatus Status { get; set; }
    public bool PaymentConfirmed { get; set; }
    public string? InvoiceNumber { get; set; }
    public bool HasAdmitCard { get; set; }
    public DateTime? RegistrationDate { get; set; }
    public string? VerifiedByUsername { get; set; }
    public DateTime? VerifiedDate { get; set; }
    public bool CanApprove { get; set; }
    public bool CanEditSubjects { get; set; }

    /// <summary>The form's remarks. A rejected form carries who rejected it, when and why.</summary>
    public string? Remarks { get; set; }
}

public class ExamFormSubjectDto
{
    public int SubjectOfferingId { get; set; }
    public string? Code { get; set; }
    public string? Name { get; set; }
    public bool Theory { get; set; }
    public bool Practical { get; set; }

    // Papers actually registered (may be a subset of the offering's papers on
    // leg-aware re-exam forms).
    public bool RegisteredTheory { get; set; }
    public bool RegisteredPractical { get; set; }
}

public class ExamFormEditableSubjectsDto
{
    public int ExamRegistrationId { get; set; }
    public string? StudentName { get; set; }
    public string? RegistrationNumber { get; set; }
    public string? ExamScheduleName { get; set; }
    public string? AcademicYearName { get; set; }
    public string? ExamTypeName { get; set; }

    // Re-exam/partial forms let the admin pick individual theory/practical
    // papers instead of whole subjects only.
    public bool IsReExamForm { get; set; }

    public bool CanEdit { get; set; }
    public string? NotEditableReason { get; set; }
    public List<ExamFormSelectableSubjectDto> AvailableSubjects { get; set; } = [];
}

public class ExamFormSelectableSubjectDto
{
    public int SubjectOfferingId { get; set; }
    public string? Code { get; set; }
    public string? Name { get; set; }
    public bool Theory { get; set; }
    public bool Practical { get; set; }
    public bool IsSelected { get; set; }

    // Papers pre-ticked when editing a leg-aware re-exam form.
    public bool SelectedTheory { get; set; }
    public bool SelectedPractical { get; set; }
}

public class ExamFormsAdminResult
{
    /// <summary>One page of the forms that match the exam, the search and the status.</summary>
    public List<ExamFormAdminDto> Forms { get; set; } = new();

    /// <summary>How many forms match the exam, the search and the status (all pages).</summary>
    public int TotalCount { get; set; }

    /// <summary>The page shown: the one asked for, moved back to the last page when it no longer exists.</summary>
    public int Page { get; set; } = 1;

    /// <summary>
    /// Forms per status that match the exam and the search, before the status is applied.
    /// These are the numbers on the status tabs; a status with no forms has no entry.
    /// </summary>
    public Dictionary<RegistrationStatus, int> StatusCounts { get; set; } = new();

    /// <summary>Of the forms that match the exam and the search (any status), how many have a confirmed payment.</summary>
    public int PaymentConfirmedCount { get; set; }

    /// <summary>Of the forms that match the exam and the search (any status), how many have an admit card.</summary>
    public int AdmitCardGeneratedCount { get; set; }

    public int PendingAdmitCardCount { get; set; }

    /// <summary>Pending forms in everything the user can see, whatever is chosen on the page.</summary>
    public int PendingApprovalCount { get; set; }
    public List<SchedulePendingCountDto> PendingBySchedule { get; set; } = new();
}

/// <summary>An exam that has forms waiting for approval, with what the page needs to open it.</summary>
public class SchedulePendingCountDto
{
    public int ExamScheduleId { get; set; }
    public string ScheduleName { get; set; } = string.Empty;
    public int AcademicYearId { get; set; }
    public string? AcademicYearName { get; set; }
    public int LevelId { get; set; }
    public string? LevelName { get; set; }
    public int PendingCount { get; set; }
}

/// <summary>Everything the Student Exam Forms page shows.</summary>
public class StudentFormsPageViewModel
{
    /// <summary>The value of the <c>status</c> query parameter that means the All tab.</summary>
    public const string AllStatuses = "all";

    /// <summary>
    /// The status the list is narrowed to, from the <c>status</c> query parameter: "all" is
    /// the All tab, a status name (or number) is that tab. With no tab chosen the page shows
    /// the forms waiting for approval, unless a search is typed: someone looking a student
    /// up wants them whatever the state of their form.
    /// </summary>
    public static RegistrationStatus? ResolveStatus(string? status, bool hasSearch)
    {
        if (string.Equals(status?.Trim(), AllStatuses, StringComparison.OrdinalIgnoreCase))
            return null;
        if (Enum.TryParse<RegistrationStatus>(status?.Trim(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
            return parsed;
        return hasSearch ? null : RegistrationStatus.Pending;
    }

    /// <summary>The list: the forms that match the exam, the search and the status.</summary>
    public ExamFormsAdminResult Result { get; set; } = new();

    public int? AcademicYearId { get; set; }
    public int? LevelId { get; set; }
    public int? ExamScheduleId { get; set; }
    public string? Search { get; set; }
    public RegistrationStatus? Status { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;

    public List<SelectOption> AcademicYearOptions { get; set; } = new();
    public List<SelectOption> LevelOptions { get; set; } = new();
    public List<SelectOption> ExamScheduleOptions { get; set; } = new();

    /// <summary>May approve and reject forms (examregistration.verify).</summary>
    public bool CanVerify { get; set; }
    public bool CanGenerateAdmitCards { get; set; }

    /// <summary>False for a college admin, who only ever sees one college.</summary>
    public bool ShowCollege { get; set; } = true;

    /// <summary>An academic year, level, exam or search is chosen.</summary>
    public bool HasFilters => AcademicYearId.HasValue || LevelId.HasValue || ExamScheduleId.HasValue || !string.IsNullOrEmpty(Search);

    public int TotalPages => (int)Math.Ceiling(Result.TotalCount / (double)PageSize);
}
