using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Entities.Subjects;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

public class PublishResultsService(
    AppDbContext context,
    IGradeCalculationService gradeCalculationService,
    ITenantSettingsService tenantSettingsService) : IPublishResultsService
{
    /// <summary>
    /// Every result this service publishes carries this master id. Results that reached the
    /// database another way, such as an import from the old system, carry their master's id
    /// or none.
    /// </summary>
    private const int PublishedHereMasterId = 0;

    public async Task<PublishResultsPreviewDto?> GetPreviewAsync(int examScheduleId, int collegeId)
    {
        var schedule = await context.ExamSchedules
            .AsNoTracking()
            .Include(s => s.Program)
            .ThenInclude(p => p!.Faculty)
            .Include(s => s.Program)
            .ThenInclude(p => p!.Level)
            .Include(s => s.SemesterInstance)
            .ThenInclude(x => x!.AcademicYear)
            .Include(s => s.SemesterInstance)
            .ThenInclude(x => x!.Semester)
            .Include(s => s.ExamType)
            .Include(s => s.Level)
            .FirstOrDefaultAsync(s => s.Id == examScheduleId);

        if (schedule == null) return null;

        // Office settings (FWUEMIS GlobalSetting): double entry before publishing.
        var settings = await tenantSettingsService.GetAsync(schedule.TenantId);

        var college = await context.Colleges
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == collegeId);

        var registrations = await LoadRegistrationsWithResults(examScheduleId, collegeId);
        var notClearedCount = await context.ExamRegistrations
            .AsNoTracking()
            .CountAsync(r => r.ExamScheduleId == examScheduleId && r.CollegeId == collegeId && r.IsActive)
            - registrations.Count;

        // Publishing deletes every result of the schedule and college before it writes new
        // ones, so it must not run over results this service did not write.
        var notPublishedHereCount = await context.ResultRecords
            .AsNoTracking()
            .CountAsync(r => r.ExamScheduleId == examScheduleId && r.CollegeId == collegeId
                          && (r.ResultRecordMasterId == null || r.ResultRecordMasterId != PublishedHereMasterId));

        var gradingScheme = gradeCalculationService.ResolveSchemeForProgram(
            schedule.ProgramId,
            schedule.SemesterInstance?.AcademicYearId);

        var subjectOfferings = await context.SubjectOfferings
            .AsNoTracking()
            .Include(so => so.SubjectCatalog)
            .Where(so => so.ProgramId == schedule.ProgramId && so.SemesterId == schedule.SemesterInstance!.SemesterId)
            .ToListAsync();

        var subjectOfferingMap = subjectOfferings.ToDictionary(so => so.Id);

        // Pre-load lookup data once instead of issuing per-registration queries.
        // The registrations the forms and their vouchers name; see GetRegistrationNumber.
        var studentRegistrationIds = registrations
            .SelectMany(r => new[] { r.StudentRegistrationId, r.ApplicationVoucher?.StudentRegistrationId })
            .OfType<int>()
            .Distinct()
            .ToList();

        var ownStudents = studentRegistrationIds.Count > 0
            ? await context.StudentRegistrations
                .AsNoTracking()
                .Where(sr => studentRegistrationIds.Contains(sr.Id))
                .Select(sr => new OwnStudent(
                    sr.Id, sr.RegistrationNumber ?? "", sr.FirstName, sr.MiddleName, sr.LastName,
                    sr.DateOfBirthBS, sr.GenderId))
                .ToDictionaryAsync(x => x.Id)
            : new Dictionary<int, OwnStudent>();

        var regNumberByStudentRegistration = ownStudents.ToDictionary(x => x.Key, x => x.Value.RegistrationNumber);

        var genderIds = registrations
            .Select(r => r.SemesterEnrollment?.StudentAdmission?.GenderId)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Concat(ownStudents.Values.Select(s => s.GenderId))
            .Distinct()
            .ToList();

        var genderMap = genderIds.Count > 0
            ? await context.Genders
                .AsNoTracking()
                .Where(g => genderIds.Contains(g.Id))
                .ToDictionaryAsync(g => g.Id, g => g.GenderName)
            : new Dictionary<int, string>();

        var admissionIds = registrations
            .Select(r => r.SemesterEnrollment?.StudentAdmissionId)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        var regNumberByAdmission = admissionIds.Count > 0
            ? await context.StudentRegistrations
                .AsNoTracking()
                .Where(sr => sr.StudentAdmissionId != null && admissionIds.Contains(sr.StudentAdmissionId.Value))
                .Select(sr => new { sr.StudentAdmissionId, sr.RegistrationNumber })
                .GroupBy(x => x.StudentAdmissionId!.Value)
                .ToDictionaryAsync(g => g.Key, g => g.First().RegistrationNumber ?? "")
            : new Dictionary<int, string>();

        var fallbackUserIds = registrations
            .Where(r => r.SemesterEnrollment?.StudentAdmission == null)
            .Select(r => r.SemesterEnrollment?.StudentAdmission?.AppUserId)
            .Where(id => !string.IsNullOrEmpty(id))
            .Select(id => id!)
            .Distinct()
            .ToList();

        var userFullNameMap = fallbackUserIds.Count > 0
            ? await context.Users
                .AsNoTracking()
                .Where(u => fallbackUserIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.FullName ?? "")
            : new Dictionary<string, string>();

        var students = new List<PublishResultsStudentDto>();

        foreach (var reg in registrations)
        {
            var studentName = GetStudentName(reg, userFullNameMap);
            var dob = GetStudentDobAsync(reg);
            var sex = GetStudentSex(reg, genderMap);

            // A form with no semester enrolment, such as one created for a past exam
            // by the result import, still names its student: take what is missing
            // from that registration. Nothing found above is replaced.
            var ownStudentId = reg.StudentRegistrationId ?? reg.ApplicationVoucher?.StudentRegistrationId;
            if (ownStudentId.HasValue && ownStudents.TryGetValue(ownStudentId.Value, out var ownStudent))
            {
                if (string.IsNullOrWhiteSpace(studentName))
                    studentName = ownStudent.FirstName.GetFullName(ownStudent.MiddleName, ownStudent.LastName);

                if (string.IsNullOrWhiteSpace(dob) && !string.IsNullOrWhiteSpace(ownStudent.DateOfBirthBs))
                    dob = ownStudent.DateOfBirthBs;

                if (string.IsNullOrWhiteSpace(sex) && genderMap.TryGetValue(ownStudent.GenderId, out var ownSex))
                    sex = ownSex;
            }

            var subjectDtos = new List<PublishResultsSubjectDto>();
            decimal totalWeightedPoints = 0;
            int totalCreditHours = 0;
            bool hasFail = false;

            var results = reg.ExamSubjectResults?
                .Where(r => r.IsActive)
                .ToList() ?? [];

            foreach (var result in results)
            {
                if (!subjectOfferingMap.TryGetValue(result.SubjectOfferingId, out var offering))
                    continue;

                var creditHours = offering.SubjectCatalog?.CreditHours ?? 0;

                var theory = result.ObtainedMarksTheory;
                var practical = result.ObtainedMarksPractical;
                var theoryInternal = result.ObtainedMarksTheoryInternal;
                var practicalInternal = result.ObtainedMarksPracticalInternal;

                var totalMarks = gradeCalculationService.CalculateTotalMarks(
                    theory, practical, theoryInternal, practicalInternal);

                // FWUEMIS: a subject with a mark status (absent, expelled, not qualified,
                // withheld) is graded with its token, carries grade point 0 into the
                // SGPA like an F, and fails the student.
                var markStatus = MarkStatusRules.Combine(result.TheoryMarkStatus, result.PracticalMarkStatus, result.InternalMarkStatus);

                GradeResult overall;
                decimal? gradePoint;
                if (markStatus != MarkStatus.Normal)
                {
                    overall = new GradeResult
                    {
                        GradeLetter = MarkStatusRules.Token(markStatus)!,
                        GradePoint = 0m,
                        IsPass = false,
                        Remark = "Fail"
                    };
                    gradePoint = 0m;
                }
                else if (!gradeCalculationService.IsStudentPassing(result, offering, reg.IsSupplementary))
                {
                    // FWUEMIS: a component below its own pass mark fails the subject
                    // whatever the total says. The fail grade carries 0 points.
                    overall = gradeCalculationService.FailingGrade(gradingScheme);
                    gradePoint = gradingScheme == null ? 0m : overall.GradePoint;
                }
                else
                {
                    overall = gradeCalculationService.CalculateGrade(totalMarks, offering, gradingScheme);

                    gradePoint = null;
                    if (gradingScheme != null && !string.IsNullOrEmpty(overall.GradeLetter))
                    {
                        gradePoint = gradeCalculationService.GetGradePointValue(overall.GradeLetter, gradingScheme);
                    }
                }

                if (gradePoint.HasValue && creditHours > 0)
                {
                    totalWeightedPoints += gradePoint.Value * creditHours;
                    totalCreditHours += creditHours;
                }

                if (!overall.IsPass) hasFail = true;

                // The grade stored with the result is the one the student's marksheet shows.
                var storedLetter = result.GradeLetter?.Trim().ToUpperInvariant();
                var storedIsToken = MarkStatusRules.IsToken(storedLetter);
                var storedDefinition = string.IsNullOrEmpty(storedLetter) || storedIsToken
                    ? null
                    : gradingScheme?.GradeDefinitions?
                        .FirstOrDefault(gd => string.Equals(gd.GradeLetter?.Trim(), storedLetter, StringComparison.OrdinalIgnoreCase));

                subjectDtos.Add(new PublishResultsSubjectDto
                {
                    ExamSubjectResultId = result.Id,
                    SubjectOfferingId = offering.Id,
                    SubjectCode = offering.SubjectCatalog?.SubjectCode,
                    SubjectName = offering.SubjectCatalog?.SubjectName,
                    CreditHours = creditHours,
                    TheoryMarks = theory,
                    InternalMarks = theoryInternal,
                    PracticalMarks = practical,
                    TotalMarks = totalMarks,
                    TheoryStatus = result.TheoryMarkStatus,
                    PracticalStatus = result.PracticalMarkStatus,
                    InternalStatus = result.InternalMarkStatus,
                    MarkStatus = markStatus,
                    GradeLetter = overall.GradeLetter,
                    GradePoint = gradePoint,
                    // A stored token is shown as the token itself, in FWUEMIS casing.
                    StoredGradeLetter = string.IsNullOrEmpty(storedLetter) ? null
                        : storedIsToken && MarkStatusRules.TryParse(storedLetter, out var storedStatus) ? MarkStatusRules.Token(storedStatus)
                        : storedLetter,
                    StoredGradePoint = storedIsToken ? 0m : storedDefinition?.GradePoint,
                    StoredGradeIsPass = storedIsToken ? false : storedDefinition?.IsPass,
                    IsDoubleEntered = SameEntry(theory, result.ObtainedMarksTheoryConfirm)
                                      && SameEntry(practical, result.ObtainedMarksPracticalConfirm)
                });
            }

            decimal? gpa = totalCreditHours > 0 ? Math.Round(totalWeightedPoints / totalCreditHours, 2) : null;

            students.Add(new PublishResultsStudentDto
            {
                ExamRegistrationId = reg.Id,
                StudentName = studentName,
                SymbolNumber = reg.SymbolNumber,
                RegistrationNumber = GetRegistrationNumber(reg, regNumberByStudentRegistration, regNumberByAdmission),
                DateOfBirthBs = dob,
                Sex = sex,
                Subjects = subjectDtos,
                GPA = gpa,
                Result = hasFail ? "Fail" : "Pass",
                IsResultConfirmed = reg.IsResultConfirmed,
                ResultConfirmedDate = reg.ResultConfirmedDate
            });
        }

        students = students.OrderBy(s => s.SymbolNumber).ThenBy(s => s.StudentName).ToList();

        await MarkPublishedAsync(examScheduleId, students);

        return new PublishResultsPreviewDto
        {
            ExamScheduleId = examScheduleId,
            ExamScheduleName = schedule.ExamScheduleName,
            CollegeId = collegeId,
            CollegeName = college?.Name,
            ProgramName = schedule.Program?.ProgramName,
            FacultyName = schedule.Program?.Faculty?.Name,
            LevelName = schedule.Level?.LevelName ?? schedule.Program?.Level?.LevelName,
            ExamTypeName = schedule.ExamType?.Name,
            SemesterName = schedule.SemesterInstance?.Semester?.Name,
            AcademicYearName = schedule.SemesterInstance?.AcademicYear?.AcademicYearName,
            Students = students,
            TotalStudents = students.Count,
            NotClearedCount = notClearedCount,
            NotPublishedHereCount = notPublishedHereCount,
            SubjectsCount = subjectOfferings.Count,
            ConfirmedCount = students.Count(s => s.IsResultConfirmed),
            RequiresDoubleEntry = settings.RequireDoubleEntryBeforePublish,
            NotDoubleEnteredCount = students.Sum(s => s.Subjects.Count(x => !x.IsDoubleEntered))
        };
    }

    /// <summary>FWUEMIS double entry: a mark that was entered must have a second entry equal to it.</summary>
    private static bool SameEntry(float? mark, float? confirm) =>
        !mark.HasValue || (confirm.HasValue && Math.Abs(confirm.Value - mark.Value) < 0.001f);

    public async Task<PublishResultsResultDto> ConfirmResultsAsync(int examScheduleId, int collegeId, string confirmedBy)
    {
        var forms = await ClearedFormsAsync(examScheduleId, collegeId);
        if (forms.Count == 0)
            return new PublishResultsResultDto { Success = false, Message = "No cleared exam forms found for this schedule and college." };

        var now = DateTime.UtcNow;
        var locked = 0;
        foreach (var form in forms.Where(f => !f.IsResultConfirmed))
        {
            form.IsResultConfirmed = true;
            form.ResultConfirmedDate = now;
            form.ResultConfirmedByUsername = confirmedBy;
            locked++;
        }

        if (locked > 0)
            await context.SaveChangesAsync();

        return new PublishResultsResultDto
        {
            Success = true,
            RecordsCreated = locked,
            Message = locked == 0
                ? "Every result of this schedule and college was already confirmed."
                : $"Confirmed {locked} result(s). Their marks are locked until they are unlocked."
        };
    }

    public async Task<PublishResultsResultDto> UnconfirmResultsAsync(int examScheduleId, int collegeId, string unconfirmedBy)
    {
        var forms = await context.ExamRegistrations
            .Where(er => er.ExamScheduleId == examScheduleId
                      && er.CollegeId == collegeId
                      && er.IsActive
                      && er.IsResultConfirmed)
            .ToListAsync();

        if (forms.Count == 0)
            return new PublishResultsResultDto { Success = false, Message = "No confirmed results found for this schedule and college." };

        foreach (var form in forms)
        {
            form.IsResultConfirmed = false;
            form.ResultConfirmedDate = null;
            form.ResultConfirmedByUsername = null;
        }

        await context.SaveChangesAsync();

        return new PublishResultsResultDto
        {
            Success = true,
            RecordsCreated = forms.Count,
            Message = $"Unlocked {forms.Count} result(s). The published result records are kept; correct the marks and publish again to lock them."
        };
    }

    private Task<List<Domain.Entities.Exams.ExamRegistration>> ClearedFormsAsync(int examScheduleId, int collegeId) =>
        context.ExamRegistrations
            .Where(er => er.ExamScheduleId == examScheduleId
                      && er.CollegeId == collegeId
                      && er.IsActive)
            .Where(RegistrationStatusRules.Cleared)
            .ToListAsync();

    public async Task<PublishResultsResultDto> PublishResultsAsync(int examScheduleId, int collegeId, string publishedBy)
    {
        var preview = await GetPreviewAsync(examScheduleId, collegeId);
        if (preview == null)
            return new PublishResultsResultDto { Success = false, Message = "Exam schedule or college not found." };

        if (preview.RequiresDoubleEntry && preview.NotDoubleEnteredCount > 0)
            return new PublishResultsResultDto
            {
                Success = false,
                Message = $"Not published: {preview.NotDoubleEnteredCount} subject mark(s) of {preview.ExamScheduleName} - {preview.CollegeName} " +
                          "have no agreeing second entry. This office requires double entry before publishing (Office Settings)."
            };

        if (preview.ConfirmedCount > 0)
            return new PublishResultsResultDto
            {
                Success = false,
                Message = $"Not published: {preview.ConfirmedCount} result(s) of {preview.ExamScheduleName} - {preview.CollegeName} " +
                          "are confirmed. Unlock them first (permission results.unconfirm), then publish again."
            };

        if (preview.NotPublishedHereCount > 0)
            return new PublishResultsResultDto
            {
                Success = false,
                Message = $"Not published: {preview.ExamScheduleName} - {preview.CollegeName} already has " +
                          $"{preview.NotPublishedHereCount} result(s) that were not published in this system, " +
                          "such as results imported from the old system. Publishing would delete them, so nothing was changed."
            };

        if (preview.Students.Count == 0)
            return new PublishResultsResultDto { Success = false, Message = "No students found for this schedule and college." };

        var schedule = await context.ExamSchedules
            .AsNoTracking()
            .Include(s => s.SemesterInstance)
            .ThenInclude(x => x!.AcademicYear)
            .Include(s => s.ExamType)
            .Include(s => s.Level)
            .FirstOrDefaultAsync(s => s.Id == examScheduleId);

        if (schedule == null)
            return new PublishResultsResultDto { Success = false, Message = "Exam schedule not found." };

        if (schedule.SemesterInstance == null)
            return new PublishResultsResultDto { Success = false, Message = "Exam schedule semester data is missing." };

        var existingRecords = await context.ResultRecords
            .Where(r => r.ExamScheduleId == examScheduleId && r.CollegeId == collegeId)
            .ToListAsync();

        if (existingRecords.Count > 0)
            context.ResultRecords.RemoveRange(existingRecords);

        var records = new List<ResultRecord>();

        foreach (var student in preview.Students)
        {
            float? theoryObtained = null;
            float? internalObtained = null;
            float? practicalObtained = null;
            float? totalObtained = null;
            decimal? totalGradePoints = null;

            foreach (var subject in student.Subjects)
            {
                if (subject.TheoryMarks.HasValue)
                    theoryObtained = (theoryObtained ?? 0) + subject.TheoryMarks.Value;
                if (subject.InternalMarks.HasValue)
                    internalObtained = (internalObtained ?? 0) + subject.InternalMarks.Value;
                if (subject.PracticalMarks.HasValue)
                    practicalObtained = (practicalObtained ?? 0) + subject.PracticalMarks.Value;
                if (subject.TotalMarks.HasValue)
                    totalObtained = (totalObtained ?? 0) + subject.TotalMarks.Value;
            }

            if (student.GPA.HasValue)
            {
                totalGradePoints = student.GPA;
            }

            var record = new ResultRecord
            {
                TenantId = schedule.TenantId,
                AcademicYearId = schedule.SemesterInstance.AcademicYearId,
                LevelId = schedule.LevelId,
                ProgramsId = schedule.ProgramId,
                ExamTypeId = schedule.ExamTypeId,
                CollegeId = collegeId,
                Year = "0",
                Part = "0",
                RegistrationNumber = student.RegistrationNumber,
                SymbolNumber = student.SymbolNumber ?? "",
                DateOfBirthBs = student.DateOfBirthBs ?? "",
                Sex = student.Sex,
                StudentName = student.StudentName,
                TheoryObtainedMarks = FormatMarks(theoryObtained),
                InternalObtainedMarks = FormatMarks(internalObtained),
                PracticalObtainedMarks = FormatMarks(practicalObtained),
                TotalObtainedMarks = FormatMarks(totalObtained),
                TotalGradePoints = totalGradePoints?.ToString("F2"),
                Gpa = student.GPA?.ToString("F2"),
                Result = student.Result,
                ResultRecordMasterId = PublishedHereMasterId,
                ExamScheduleId = examScheduleId,
                CreatedDate = DateTime.UtcNow
            };

            records.Add(record);
        }

        context.ResultRecords.AddRange(records);

        // Publishing confirms the forms it publishes (FWUEMIS IsResultConfirm): from now
        // on their marks are locked until an unlock.
        var publishedFormIds = preview.Students.Select(s => s.ExamRegistrationId).ToHashSet();
        var publishedForms = await context.ExamRegistrations
            .Where(er => publishedFormIds.Contains(er.Id))
            .ToListAsync();
        var now = DateTime.UtcNow;
        foreach (var form in publishedForms)
        {
            form.IsResultConfirmed = true;
            form.ResultConfirmedDate = now;
            form.ResultConfirmedByUsername = publishedBy;
        }

        await context.SaveChangesAsync();

        return new PublishResultsResultDto
        {
            Success = true,
            RecordsCreated = records.Count,
            Message = $"Successfully published {records.Count} result records for {preview.ExamScheduleName} - {preview.CollegeName}. " +
                      "The results are now confirmed and their marks are locked."
        };
    }

    /// <summary>
    /// Marks the students whose result for this exam is published, and copies its GPA and
    /// result. A student's marksheet finds the published result by the exam and the
    /// student's registration number, so the same match is used here.
    /// </summary>
    private async Task MarkPublishedAsync(int examScheduleId, List<PublishResultsStudentDto> students)
    {
        var numbers = students
            .Select(s => s.RegistrationNumber)
            .Where(number => !string.IsNullOrEmpty(number))
            .Select(number => number!)
            .Distinct()
            .ToList();

        if (numbers.Count == 0) return;

        var published = await context.ResultRecords
            .AsNoTracking()
            .Where(r => r.ExamScheduleId == examScheduleId
                     && r.RegistrationNumber != null
                     && numbers.Contains(r.RegistrationNumber))
            .OrderBy(r => r.Id)
            .Select(r => new { r.RegistrationNumber, r.Gpa, r.Result })
            .ToListAsync();

        var byNumber = published
            .GroupBy(r => r.RegistrationNumber!)
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var student in students)
        {
            if (string.IsNullOrEmpty(student.RegistrationNumber)
                || !byNumber.TryGetValue(student.RegistrationNumber, out var record))
                continue;

            student.IsPublished = true;
            student.PublishedGpa = record.Gpa;
            student.PublishedResult = record.Result;
        }
    }

    private async Task<List<Domain.Entities.Exams.ExamRegistration>> LoadRegistrationsWithResults(int examScheduleId, int collegeId)
    {
        return await context.ExamRegistrations
            .AsNoTracking()
            .Include(r => r.ExamSubjectResults!)
                .ThenInclude(esr => esr.SubjectOffering!)
                    .ThenInclude(so => so!.SubjectCatalog)
            .Include(r => r.ExamSubjectResults!)
                .ThenInclude(esr => esr.ExamType)
            .Include(r => r.SemesterEnrollment!)
                .ThenInclude(se => se!.StudentAdmission)
            .Include(r => r.ApplicationVoucher)
            .Where(r => r.ExamScheduleId == examScheduleId && r.CollegeId == collegeId && r.IsActive)
            // Only a cleared form is published. Pending, withheld and rejected forms are
            // left out, and publishing again removes any result published for them before.
            .Where(Domain.Constants.RegistrationStatusRules.Cleared)
            .ToListAsync();
    }

    /// <summary>The student an exam form names, as far as a published result needs it.</summary>
    private sealed record OwnStudent(
        int Id,
        string RegistrationNumber,
        string FirstName,
        string? MiddleName,
        string LastName,
        string? DateOfBirthBs,
        int GenderId);

    private static string GetStudentName(Domain.Entities.Exams.ExamRegistration reg, IReadOnlyDictionary<string, string> userFullNameMap)
    {
        var admission = reg.SemesterEnrollment?.StudentAdmission;
        if (admission != null)
            return admission.FirstName.GetFullName(admission.MiddleName, admission.LastName);

        if (reg.ApplicationVoucher?.StudentName is { Length: > 0 } voucherName)
            return voucherName;

        if (reg.SemesterEnrollment?.StudentAdmission?.AppUserId is { Length: > 0 } userId
            && userFullNameMap.TryGetValue(userId, out var userFullName)
            && !string.IsNullOrEmpty(userFullName))
            return userFullName;

        return "";
    }

    private static string? GetStudentDobAsync(Domain.Entities.Exams.ExamRegistration reg)
    {
        var admission = reg.SemesterEnrollment?.StudentAdmission;
        if (admission?.DateOfBirthBS is { Length: > 0 } dob)
            return dob;

        return null;
    }

    private static string? GetStudentSex(Domain.Entities.Exams.ExamRegistration reg, IReadOnlyDictionary<int, string> genderMap)
    {
        var genderId = reg.SemesterEnrollment?.StudentAdmission?.GenderId;
        if (genderId.HasValue && genderMap.TryGetValue(genderId.Value, out var gender))
            return gender;

        return null;
    }

    /// <summary>
    /// The registration number a result is stored under. The Marksheet and re-total requests
    /// find a student's results by the number of the student's own registration, so it comes
    /// from the registration the form names, else the one its voucher names; a form the
    /// student applied for online names both. Only a form that names neither falls back to
    /// the registration reached through its semester enrolment, which an online form has
    /// only when the student has an admission and an active enrolment for that semester.
    /// </summary>
    private static string? GetRegistrationNumber(
        Domain.Entities.Exams.ExamRegistration reg,
        IReadOnlyDictionary<int, string> regNumberByStudentRegistration,
        IReadOnlyDictionary<int, string> regNumberByAdmission)
    {
        foreach (var studentRegistrationId in new[] { reg.StudentRegistrationId, reg.ApplicationVoucher?.StudentRegistrationId })
        {
            if (studentRegistrationId.HasValue
                && regNumberByStudentRegistration.TryGetValue(studentRegistrationId.Value, out var own)
                && !string.IsNullOrEmpty(own))
                return own;
        }

        var admissionId = reg.SemesterEnrollment?.StudentAdmissionId;
        if (admissionId.HasValue && regNumberByAdmission.TryGetValue(admissionId.Value, out var regNum)
            && !string.IsNullOrEmpty(regNum))
            return regNum;

        return null;
    }

    private static string FormatMarks(float? marks)
    {
        if (!marks.HasValue) return "";
        return marks.Value % 1 == 0 ? ((int)marks.Value).ToString() : marks.Value.ToString("F1");
    }

    private static string RomanNumeral(int value)
    {
        return value switch
        {
            1 => "I",
            2 => "II",
            3 => "III",
            4 => "IV",
            5 => "V",
            6 => "VI",
            7 => "VII",
            8 => "VIII",
            _ => value.ToString()
        };
    }
}
