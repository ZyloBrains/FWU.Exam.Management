using System.Globalization;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Entities.Subjects;
using FWU.Exam.Management.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// The part of the result import that ties every row to a student.
/// <para>
/// A row names its student by registration number (or admission id). The import
/// finds that student, finds the student's exam form for the exam, and records
/// the student on a form that names none. When the student has no form for a
/// finished exam and the upload asked for it, the import plans a new form with
/// the student attached; the commit creates it.
/// </para>
/// </summary>
public partial class ExamResultImportService
{
    /// <summary>
    /// Creating exam forms skips the application and the fee, so only the people
    /// who run an exam office may ask for it.
    /// </summary>
    private bool CanCreateExamForms => userContext.IsSuperAdmin || userContext.IsFacultyAdmin;

    /// <summary>What one validation run learned about students and their exam forms.</summary>
    private sealed class StudentLinkContext
    {
        public bool CreateMissingForms { get; init; }

        public Dictionary<string, StudentRegistration> ByNumber { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<int, StudentRegistration> ByAdmission { get; } = [];

        /// <summary>Forms to create, by student and exam.</summary>
        public Dictionary<(int StudentId, int ScheduleId), ExamRegistration> PendingForms { get; } = [];

        /// <summary>Existing form id to the student it gets attached to.</summary>
        public Dictionary<int, int> Links { get; } = [];

        public HashSet<int> AlreadyLinked { get; } = [];
        public HashSet<int> WithoutStudent { get; } = [];

        /// <summary>Exam roll number to the new form that uses it.</summary>
        public Dictionary<string, (int StudentId, int ScheduleId)> NewRolls { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<ExamSchedule>? Schedules { get; set; }
        public HashSet<string>? TakenSymbolNumbers { get; set; }
        public Dictionary<(int AdmissionId, int SemesterInstanceId), int>? Enrollments { get; set; }

        public int NextTemporaryId { get; set; } = -1;
    }

    private sealed record NewFormPlan(
        ExamRegistration? Registration,
        SubjectOffering? Offering,
        string? Column,
        string? Error)
    {
        /// <summary>No form can be planned and the caller's own error says why.</summary>
        public static readonly NewFormPlan NotApplicable = new(null, null, null, null);

        public static NewFormPlan Planned(ExamRegistration registration, SubjectOffering offering) =>
            new(registration, offering, null, null);

        public static NewFormPlan Failed(string column, string error) =>
            new(null, null, column, error);
    }

    /// <summary>Loads the students the workbook names, by registration number and by admission id.</summary>
    private async Task<StudentLinkContext> LoadStudentLinkContextAsync(
        IReadOnlyCollection<ResultImportRowDto> rows,
        bool createMissingForms,
        CancellationToken cancellationToken)
    {
        var link = new StudentLinkContext { CreateMissingForms = createMissingForms };

        foreach (var row in rows)
        {
            row.StudentRegistrationId = null;
            row.CreatesExamForm = false;
            row.LinksStudent = false;
        }

        var numbers = rows
            .Select(r => r.RegistrationNo?.Trim())
            .Where(number => !string.IsNullOrEmpty(number))
            .Select(number => number!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (numbers.Count > 0)
        {
            var students = await context.StudentRegistrations
                .AsNoTracking()
                .Where(sr => sr.RegistrationNumber != null && numbers.Contains(sr.RegistrationNumber))
                .ToListAsync(cancellationToken);

            foreach (var student in students)
                link.ByNumber.TryAdd(student.RegistrationNumber!.Trim(), student);
        }

        var admissionIds = rows
            .Where(r => r.StudentAdmissionId > 0)
            .Select(r => r.StudentAdmissionId)
            .Distinct()
            .ToList();

        if (admissionIds.Count > 0)
        {
            var students = await context.StudentRegistrations
                .AsNoTracking()
                .Where(sr => sr.StudentAdmissionId != null && admissionIds.Contains(sr.StudentAdmissionId.Value))
                .ToListAsync(cancellationToken);

            foreach (var student in students)
                link.ByAdmission.TryAdd(student.StudentAdmissionId!.Value, student);
        }

        return link;
    }

    /// <summary>
    /// The student a row belongs to: the one holding the row's registration
    /// number, else the one registered from the row's admission.
    /// </summary>
    private static StudentRegistration? ResolveStudent(ResultImportRowDto row, StudentLinkContext link)
    {
        StudentRegistration? student = null;

        var number = row.RegistrationNo?.Trim();
        if (!string.IsNullOrEmpty(number))
            link.ByNumber.TryGetValue(number, out student);

        if (student == null && row.StudentAdmissionId > 0)
            link.ByAdmission.TryGetValue(row.StudentAdmissionId, out student);

        row.StudentRegistrationId = student?.Id;
        return student;
    }

    /// <summary>The student an existing exam form is known to belong to, by any of its links.</summary>
    private static int? KnownStudentId(ExamRegistration registration) =>
        registration.StudentRegistrationId
        ?? registration.ApplicationVoucher?.StudentRegistrationId
        ?? registration.SemesterEnrollment?.StudentAdmission?.StudentRegistration?.Id;

    /// <summary>Maps a student to every loaded exam form known to be theirs.</summary>
    private static Dictionary<int, List<ExamRegistration>> BuildStudentMap(
        IEnumerable<ExamRegistration> registrations)
    {
        var map = new Dictionary<int, List<ExamRegistration>>();
        foreach (var registration in registrations)
        {
            var studentId = KnownStudentId(registration);
            if (!studentId.HasValue) continue;

            if (!map.TryGetValue(studentId.Value, out var list))
                map[studentId.Value] = list = [];

            if (list.All(existing => existing.Id != registration.Id))
                list.Add(registration);
        }

        return map;
    }

    /// <summary>
    /// Decides what happens to the student link of an existing exam form: it is
    /// already there, it gets added by the commit, or the form stays without one
    /// because the student is unknown or registered elsewhere.
    /// </summary>
    private static void NoteStudentLink(
        ResultImportRowDto row,
        ExamRegistration registration,
        ExamSchedule schedule,
        StudentRegistration? student,
        StudentLinkContext link,
        List<ResultImportRowErrorDto> errors)
    {
        // A form this upload creates is created with its student.
        if (registration.Id < 0)
            return;

        if (registration.StudentRegistrationId.HasValue)
        {
            link.AlreadyLinked.Add(registration.Id);

            if (student != null && student.Id != registration.StudentRegistrationId.Value)
            {
                var owner = registration.StudentRegistration?.RegistrationNumber;
                AddRowError(errors, row.ExcelRow, ResultImportHeaders.RegistrationNo,
                    string.IsNullOrWhiteSpace(owner)
                        ? "The exam form found for this row belongs to another student."
                        : $"The exam form found for this row belongs to another student ('{owner}').");
            }

            return;
        }

        if (student == null)
        {
            link.WithoutStudent.Add(registration.Id);
            return;
        }

        var known = KnownStudentId(registration);
        if (known.HasValue && known.Value != student.Id)
        {
            // The registration number check reports the mismatch.
            link.WithoutStudent.Add(registration.Id);
            return;
        }

        // A form found only by its roll number is attached only to a student of
        // the same college and program; anything else needs a person to decide.
        if (!known.HasValue
            && (student.CollegeId != registration.CollegeId
                || (student.ProgramId.HasValue && student.ProgramId.Value != schedule.ProgramId)))
        {
            link.WithoutStudent.Add(registration.Id);
            return;
        }

        if (link.Links.TryGetValue(registration.Id, out var other) && other != student.Id)
        {
            AddRowError(errors, row.ExcelRow, ResultImportHeaders.RegistrationNo,
                "Rows for the same exam form name different students.");
            return;
        }

        link.Links[registration.Id] = student.Id;
        row.LinksStudent = true;
    }

    /// <summary>
    /// Plans a new exam form for a row whose student has none for the exam the
    /// row names. Nothing is written here: the commit creates the form.
    /// </summary>
    private async Task<NewFormPlan> PlanNewFormAsync(
        ResultImportRowDto row,
        StudentRegistration? student,
        IReadOnlyCollection<ExamRegistration> studentForms,
        StudentLinkContext link,
        Dictionary<int, List<SubjectOffering>> offeringCache,
        IReadOnlyCollection<ResultImportRowDto> allRows,
        CancellationToken cancellationToken)
    {
        if (row.IsWide || row.ExamTypeId is null or < 1 || row.AcademicYearId is null or < 1)
            return NewFormPlan.NotApplicable;

        if (student == null)
        {
            return string.IsNullOrWhiteSpace(row.RegistrationNo)
                ? NewFormPlan.Failed(ResultImportHeaders.RegistrationNo,
                    "RegistrationNo is required to create an exam form for the student.")
                : NewFormPlan.Failed(ResultImportHeaders.RegistrationNo,
                    $"No student with registration number '{row.RegistrationNo}' was found, so an exam form cannot be created.");
        }

        var studentNumber = student.RegistrationNumber?.Trim() ?? "";
        if (!string.IsNullOrWhiteSpace(row.RegistrationNo)
            && !string.Equals(studentNumber, row.RegistrationNo.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return NewFormPlan.Failed(ResultImportHeaders.RegistrationNo,
                $"Registration number does not match the database value '{studentNumber}'.");
        }

        if (row.StudentAdmissionId > 0
            && link.ByAdmission.TryGetValue(row.StudentAdmissionId, out var admitted)
            && admitted.Id != student.Id)
        {
            return NewFormPlan.Failed(ResultImportHeaders.StudentAdmissionID,
                $"Student admission {row.StudentAdmissionId} belongs to another student ('{admitted.RegistrationNumber}').");
        }

        if (row.Year < 1 || row.Part is < 1 or > 2)
        {
            return NewFormPlan.Failed(ResultImportHeaders.Year,
                "Year and Part (1 or 2) are required to find the exam an exam form is created for.");
        }

        var semesterNumber = ((row.Year - 1) * 2) + row.Part;

        var programId = row.ProgramId ?? student.ProgramId;
        if (programId is not > 0)
        {
            return NewFormPlan.Failed(ResultImportHeaders.ProgramID,
                "ProgramID is required to create an exam form: the student's registration names no program.");
        }

        if (student.ProgramId.HasValue && student.ProgramId.Value != programId.Value)
        {
            return NewFormPlan.Failed(ResultImportHeaders.ProgramID,
                $"Student '{studentNumber}' is registered in another program, so an exam form cannot be created for this one.");
        }

        var collegeId = row.CollegeId ?? student.CollegeId;
        if (student.CollegeId != collegeId)
        {
            return NewFormPlan.Failed(ResultImportHeaders.CollegeID,
                $"Student '{studentNumber}' is registered at another college, so an exam form cannot be created for this one.");
        }

        if (!CanAccessCollege(collegeId))
        {
            return NewFormPlan.Failed(ResultImportHeaders.CollegeID,
                "The student's college is outside your college scope.");
        }

        link.Schedules ??= await LoadSchedulesForNewFormsAsync(allRows, link, cancellationToken);

        var schedules = link.Schedules
            .Where(es => es.ProgramId == programId.Value
                      && es.ExamTypeId == row.ExamTypeId.Value
                      && es.SemesterInstance?.AcademicYearId == row.AcademicYearId.Value
                      && es.SemesterInstance?.Semester?.Number == semesterNumber
                      && (es.CollegeId == null || es.CollegeId == collegeId)
                      && (!row.LevelId.HasValue
                          || (es.LevelId ?? es.Program?.LevelId) is not int levelId
                          || levelId == row.LevelId.Value))
            .ToList();

        if (schedules.Count > 1 && schedules.Any(es => es.IsActive))
            schedules = schedules.Where(es => es.IsActive).ToList();

        if (schedules.Count == 0)
        {
            return NewFormPlan.Failed(ResultImportHeaders.ExamTypeID,
                $"No exam exists for program {programId}, semester {semesterNumber}, exam type {row.ExamTypeId} in academic year {row.AcademicYearId}. Create the exam schedule first.");
        }

        if (schedules.Count > 1)
        {
            var names = string.Join(", ", schedules.Select(es => es.ExamScheduleName));
            return NewFormPlan.Failed(ResultImportHeaders.ExamTypeID,
                $"More than one exam matches this row ({names}), so the exam form cannot be created.");
        }

        var schedule = schedules[0];

        // The student has a form on this very exam, so the row failed for another
        // reason; a second form for the same exam is never the answer.
        if (studentForms.Any(form => form.ExamScheduleId == schedule.Id))
            return NewFormPlan.NotApplicable;

        if (!HasFinished(schedule))
        {
            return NewFormPlan.Failed(ResultImportHeaders.ExamTypeID,
                $"The exam '{schedule.ExamScheduleName}' has not finished. Students apply for a running exam themselves; exam forms are created here only for a finished exam.");
        }

        var roll = NormalizeRoll(row.ExamRollNo);
        if (roll == null)
        {
            return NewFormPlan.Failed(ResultImportHeaders.ExamRollNo,
                "ExamRollNo is required to create an exam form: it becomes the form's symbol number.");
        }

        var formKey = (student.Id, schedule.Id);
        if (link.NewRolls.TryGetValue(roll, out var rollOwner) && rollOwner != formKey)
        {
            return NewFormPlan.Failed(ResultImportHeaders.ExamRollNo,
                $"Exam roll '{roll}' is used for two different exam forms in this workbook.");
        }

        link.PendingForms.TryGetValue(formKey, out var pending);
        if (pending != null
            && !string.Equals(pending.SymbolNumber, roll, StringComparison.OrdinalIgnoreCase))
        {
            return NewFormPlan.Failed(ResultImportHeaders.ExamRollNo,
                $"Rows of the same student and exam carry different exam roll numbers ('{pending.SymbolNumber}' and '{roll}').");
        }

        if (pending == null)
        {
            link.TakenSymbolNumbers ??= await LoadTakenSymbolNumbersAsync(allRows, cancellationToken);
            if (link.TakenSymbolNumbers.Contains(roll))
            {
                return NewFormPlan.Failed(ResultImportHeaders.ExamRollNo,
                    $"Exam roll '{roll}' is already the symbol number of another exam form.");
            }
        }

        if (!offeringCache.TryGetValue(schedule.Id, out var offerings))
        {
            offerings = await LoadOfferingsForScheduleAsync(schedule, cancellationToken);
            offeringCache[schedule.Id] = offerings;
        }

        var code = row.SubjectCode.Trim();
        var matching = offerings
            .Where(offering => string.Equals(
                (offering.SubjectCatalog?.SubjectCode ?? "").Trim(), code, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (matching.Count == 0)
        {
            return NewFormPlan.Failed(ResultImportHeaders.SubjectCode,
                $"Subject code '{row.SubjectCode}' is not offered for the matched exam schedule(s): {schedule.ExamScheduleName}.");
        }

        if (matching.Count > 1)
        {
            return NewFormPlan.Failed(ResultImportHeaders.SubjectCode,
                $"More than one subject offering matches code '{row.SubjectCode}'.");
        }

        if (pending == null)
        {
            link.Enrollments ??= await LoadEnrollmentsAsync(link, cancellationToken);

            int? enrollmentId = student.StudentAdmissionId.HasValue
                && link.Enrollments.TryGetValue(
                    (student.StudentAdmissionId.Value, schedule.SemesterInstanceId), out var found)
                    ? found
                    : null;

            pending = new ExamRegistration
            {
                Id = link.NextTemporaryId--,
                TenantId = schedule.TenantId,
                ExamScheduleId = schedule.Id,
                ExamSchedule = schedule,
                CollegeId = collegeId,
                AcademicYearId = schedule.SemesterInstance!.AcademicYearId,
                AcademicYear = schedule.SemesterInstance.AcademicYear,
                ProgramsId = schedule.ProgramId,
                StudentRegistrationId = student.Id,
                StudentRegistration = student,
                SemesterEnrollmentId = enrollmentId,
                SymbolNumber = roll,
                ExamRollNumberCoding = row.ExamRollNoCoding,
                Status = RegistrationStatus.Registered,
                IsActive = true,
                IsAppliedByStudent = false,
                IsSupplementary = StudentDashboardService.IsReExamTypeStatic(schedule.ExamType?.Name)
            };

            link.PendingForms[formKey] = pending;
            link.NewRolls[roll] = formKey;
        }

        row.CreatesExamForm = true;
        return NewFormPlan.Planned(pending, matching[0]);
    }

    /// <summary>
    /// Every exam the rows could name by program, exam type and academic year;
    /// the semester and college are matched per row.
    /// </summary>
    private async Task<List<ExamSchedule>> LoadSchedulesForNewFormsAsync(
        IReadOnlyCollection<ResultImportRowDto> rows,
        StudentLinkContext link,
        CancellationToken cancellationToken)
    {
        var programIds = rows
            .Select(r => r.ProgramId)
            .Concat(link.ByNumber.Values.Select(s => s.ProgramId))
            .Concat(link.ByAdmission.Values.Select(s => s.ProgramId))
            .OfType<int>()
            .Distinct()
            .ToList();
        var examTypeIds = rows.Select(r => r.ExamTypeId).OfType<int>().Distinct().ToList();
        var academicYearIds = rows.Select(r => r.AcademicYearId).OfType<int>().Distinct().ToList();

        if (programIds.Count == 0 || examTypeIds.Count == 0 || academicYearIds.Count == 0)
            return [];

        var query = context.ExamSchedules
            .AsNoTracking()
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Include(es => es.Program).ThenInclude(p => p!.Level)
            .Include(es => es.ExamType)
            .Where(es => programIds.Contains(es.ProgramId)
                      && examTypeIds.Contains(es.ExamTypeId)
                      && es.SemesterInstance != null
                      && academicYearIds.Contains(es.SemesterInstance.AcademicYearId));

        if (userContext.IsFacultyAdmin && userContext.FacultyId.HasValue)
        {
            var facultyId = userContext.FacultyId.Value;
            query = query.Where(es => es.Program != null && es.Program.FacultyId == facultyId);
        }

        return await query.ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Which of the workbook's roll numbers are already the symbol number of a
    /// form. A symbol number belongs to one form in the whole system, so the
    /// check looks past the office filter.
    /// </summary>
    private async Task<HashSet<string>> LoadTakenSymbolNumbersAsync(
        IReadOnlyCollection<ResultImportRowDto> rows,
        CancellationToken cancellationToken)
    {
        var rolls = rows
            .Select(r => NormalizeRoll(r.ExamRollNo))
            .Where(roll => roll != null)
            .Select(roll => roll!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (rolls.Count == 0)
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var taken = await context.ExamRegistrations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(er => er.SymbolNumber != null && rolls.Contains(er.SymbolNumber))
            .Select(er => er.SymbolNumber!)
            .ToListAsync(cancellationToken);

        return new HashSet<string>(taken.Select(symbol => symbol.Trim()), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The semester enrolments of the workbook's students, so a new form can name its enrolment.</summary>
    private async Task<Dictionary<(int AdmissionId, int SemesterInstanceId), int>> LoadEnrollmentsAsync(
        StudentLinkContext link,
        CancellationToken cancellationToken)
    {
        var admissionIds = link.ByNumber.Values
            .Concat(link.ByAdmission.Values)
            .Select(student => student.StudentAdmissionId)
            .OfType<int>()
            .Distinct()
            .ToList();

        var map = new Dictionary<(int, int), int>();
        if (admissionIds.Count == 0)
            return map;

        var enrollments = await context.Set<SemesterEnrollment>()
            .AsNoTracking()
            .Where(se => admissionIds.Contains(se.StudentAdmissionId))
            .OrderBy(se => se.Id)
            .Select(se => new { se.Id, se.StudentAdmissionId, se.SemesterInstanceId })
            .ToListAsync(cancellationToken);

        foreach (var enrollment in enrollments)
            map.TryAdd((enrollment.StudentAdmissionId, enrollment.SemesterInstanceId), enrollment.Id);

        return map;
    }

    /// <summary>
    /// True when the exam is over. A form is created here only for a finished
    /// exam; for a running one the student applies and pays.
    /// </summary>
    private static bool HasFinished(ExamSchedule schedule)
    {
        // Nepal time, UTC+05:45: exam dates are entered in it.
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddMinutes(345));

        var lastDay = schedule.EndDate ?? schedule.StartDate;
        if (lastDay.HasValue && lastDay.Value >= today)
            return false;

        if (schedule.ExtendedDate.HasValue && DateOnly.FromDateTime(schedule.ExtendedDate.Value) >= today)
            return false;

        return true;
    }

    /// <summary>Copies what the run learned about students and forms onto the validation result.</summary>
    private static void FillStudentLinkSummary(ResultImportValidationResultDto result, StudentLinkContext link)
    {
        result.CreateMissingForms = link.CreateMissingForms;
        result.StudentsMatched = result.Rows
            .Select(r => r.StudentRegistrationId)
            .OfType<int>()
            .Distinct()
            .Count();
        result.FormsAlreadyLinked = link.AlreadyLinked.Count;
        result.FormsToLink = link.Links.Count;
        result.FormsToCreate = link.PendingForms.Count;
        result.FormsWithoutStudent = link.WithoutStudent.Count(id => !link.Links.ContainsKey(id));
        result.StudentLinks = new Dictionary<int, int>(link.Links);
        result.NewForms = link.PendingForms.Values
            .Select(form => new ResultImportNewFormDto
            {
                TemporaryId = form.Id,
                TenantId = form.TenantId,
                StudentRegistrationId = form.StudentRegistrationId!.Value,
                ExamScheduleId = form.ExamScheduleId,
                CollegeId = form.CollegeId,
                AcademicYearId = form.AcademicYearId,
                ProgramId = form.ProgramsId ?? 0,
                SemesterEnrollmentId = form.SemesterEnrollmentId,
                ExamRollNo = form.SymbolNumber ?? "",
                ExamRollNoCoding = form.ExamRollNumberCoding,
                IsSupplementary = form.IsSupplementary
            })
            .ToList();
    }

    /// <summary>
    /// Creates the planned exam forms and points their rows at the real ids.
    /// Runs inside the commit's transaction.
    /// </summary>
    private async Task<int> CreatePlannedFormsAsync(
        IReadOnlyCollection<ResultImportNewFormDto> newForms,
        IReadOnlyCollection<ResultImportRowDto> rows,
        string batchReference,
        CancellationToken cancellationToken)
    {
        if (newForms.Count == 0)
            return 0;

        var created = new List<(ResultImportNewFormDto Plan, ExamRegistration Form)>(newForms.Count);
        foreach (var plan in newForms)
        {
            var form = new ExamRegistration
            {
                TenantId = plan.TenantId,
                ExamScheduleId = plan.ExamScheduleId,
                CollegeId = plan.CollegeId,
                AcademicYearId = plan.AcademicYearId,
                ProgramsId = plan.ProgramId,
                StudentRegistrationId = plan.StudentRegistrationId,
                SemesterEnrollmentId = plan.SemesterEnrollmentId,
                SymbolNumber = plan.ExamRollNo,
                ExamRollNumberCoding = plan.ExamRollNoCoding,
                RegistrationDate = DateTime.UtcNow,
                Status = RegistrationStatus.Registered,
                IsActive = true,
                IsAppliedByStudent = false,
                IsSupplementary = plan.IsSupplementary,
                Remarks = string.Create(CultureInfo.InvariantCulture, $"Created by result import {batchReference}")
            };

            context.ExamRegistrations.Add(form);
            created.Add((plan, form));
        }

        await context.SaveChangesAsync(cancellationToken);

        var realIds = created.ToDictionary(pair => pair.Plan.TemporaryId, pair => pair.Form.Id);
        foreach (var row in rows)
        {
            if (row.ExamRegistrationId < 0 && realIds.TryGetValue(row.ExamRegistrationId, out var realId))
                row.ExamRegistrationId = realId;
        }

        return created.Count;
    }
}
