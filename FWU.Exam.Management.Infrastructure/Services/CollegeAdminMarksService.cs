using System.Globalization;
using ClosedXML.Excel;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Entities.Students;
using FWU.Exam.Management.Domain.Entities.Subjects;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

public class CollegeAdminMarksService(
    AppDbContext context,
    IUserContext userContext,
    ICollegeAdminSubjectAssignmentService assignmentService,
    IGradeCalculationService gradeCalculationService,
    IAuditLogWriter auditLogWriter) : ICollegeAdminMarksService
{
    public async Task<InternalMarksPageViewModel> GetInternalMarksPageAsync()
    {
        var vm = new InternalMarksPageViewModel
        {
            IsSuperAdmin = userContext.IsSuperAdmin,
            IsFacultyAdmin = userContext.IsFacultyAdmin,
            IsCollegeAdmin = userContext.IsCollegeAdmin
        };

        if (userContext.IsSuperAdmin)
        {
            vm.Faculties = await GetFacultiesAsync();
        }
        else if (userContext.IsFacultyAdmin)
        {
            vm.Colleges = await GetCollegesAsync(null);
        }
        else if (userContext.IsCollegeAdmin && userContext.CollegeId.HasValue)
        {
            vm.CollegeId = userContext.CollegeId.Value;
            vm.Colleges = await GetCollegesAsync(null);
            vm.AcademicYears = await GetAcademicYearsAsync(userContext.CollegeId.Value);
        }

        return vm;
    }

    public Task<List<SelectOption>> GetFacultiesAsync()
    {
        if (!userContext.IsSuperAdmin)
            return Task.FromResult(new List<SelectOption>());

        return context.Faculties
            .AsNoTracking()
            .OrderBy(f => f.Name)
            .Select(f => new SelectOption { Id = f.Id, Name = f.Name })
            .ToListAsync();
    }

    public async Task<List<SelectOption>> GetCollegesAsync(int? facultyId)
    {
        if (userContext.IsCollegeAdmin)
        {
            if (!userContext.CollegeId.HasValue) return [];
            return await context.Colleges
                .AsNoTracking()
                .Where(c => c.Id == userContext.CollegeId.Value)
                .Select(c => new SelectOption { Id = c.Id, Name = c.Name })
                .ToListAsync();
        }

        if (userContext.IsFacultyAdmin)
        {
            var collegeIds = userContext.FacultyCollegeIds;
            return await context.Colleges
                .AsNoTracking()
                .Where(c => collegeIds.Contains(c.Id))
                .OrderBy(c => c.Name)
                .Select(c => new SelectOption { Id = c.Id, Name = c.Name })
                .ToListAsync();
        }

        if (userContext.IsSuperAdmin)
        {
            if (!facultyId.HasValue) return [];
            return await context.Colleges
                .AsNoTracking()
                .Where(c => c.CollegeFaculties!.Any(cf => cf.FacultyId == facultyId.Value))
                .OrderBy(c => c.Name)
                .Select(c => new SelectOption { Id = c.Id, Name = c.Name })
                .ToListAsync();
        }

        return [];
    }

    public async Task<List<SelectOption>> GetAcademicYearsAsync(int collegeId)
    {
        var effectiveCollege = GetEffectiveCollegeId(collegeId);

        var yearIds = await ScopedScheduleQuery(effectiveCollege)
            .Select(es => es.SemesterInstance!.AcademicYearId)
            .Distinct()
            .ToListAsync();

        return await context.AcademicYears
            .AsNoTracking()
            .Where(ay => yearIds.Contains(ay.Id))
            .OrderByDescending(ay => ay.IsRunning)
            .ThenByDescending(ay => ay.Id)
            .Select(ay => new SelectOption { Id = ay.Id, Name = ay.AcademicYearName })
            .ToListAsync();
    }

    public async Task<List<SelectOption>> GetLevelsAsync(int collegeId, int academicYearId)
    {
        var effectiveCollege = GetEffectiveCollegeId(collegeId);

        var levelIds = await ScopedScheduleQuery(effectiveCollege)
            .Where(es => es.SemesterInstance != null && es.SemesterInstance.AcademicYearId == academicYearId && es.Program != null)
            .Select(es => es.Program!.LevelId)
            .Distinct()
            .ToListAsync();

        return await context.Levels
            .AsNoTracking()
            .Where(l => levelIds.Contains(l.Id) && l.IsActive)
            .OrderBy(l => l.LevelDisplayOrder)
            .ThenBy(l => l.LevelName)
            .Select(l => new SelectOption { Id = l.Id, Name = l.LevelName })
            .ToListAsync();
    }

    public async Task<List<SelectOption>> GetExamSchedulesAsync(int collegeId, int academicYearId, int levelId)
    {
        var effectiveCollege = GetEffectiveCollegeId(collegeId);

        return await ScopedScheduleQuery(effectiveCollege)
            .Where(es => es.SemesterInstance != null && es.SemesterInstance.AcademicYearId == academicYearId
                && es.Program != null
                && es.Program.LevelId == levelId)
            .OrderBy(es => es.ExamScheduleName)
            .Select(es => new SelectOption { Id = es.Id, Name = es.ExamScheduleName })
            .ToListAsync();
    }

    public async Task<ScheduleDetailDto> GetScheduleDetailAsync(int examScheduleId, int collegeId)
    {
        var effectiveCollege = GetEffectiveCollegeId(collegeId);

        var schedule = await ScopedScheduleQuery(effectiveCollege)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Include(es => es.Program)
                .ThenInclude(p => p!.Level)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(es => es.ExamType)
            .FirstOrDefaultAsync(es => es.Id == examScheduleId)
            ?? throw new KeyNotFoundException("Exam schedule not found.");

        return new ScheduleDetailDto
        {
            ExamScheduleId = schedule.Id,
            AcademicYearName = schedule.SemesterInstance?.AcademicYear?.AcademicYearName ?? "",
            LevelName = schedule.Program?.Level?.LevelName ?? "",
            ProgramName = schedule.Program?.ProgramName ?? "",
            SemesterName = schedule.SemesterInstance?.Semester?.Name ?? "",
            ExamTypeName = schedule.ExamType?.Name ?? ""
        };
    }

    public async Task<List<SubjectOptionDto>> GetSubjectsByScheduleAsync(int examScheduleId, int collegeId)
    {
        var effectiveCollege = GetEffectiveCollegeId(collegeId);

        var schedule = await ScopedScheduleQuery(effectiveCollege)
            .Include(es => es.SemesterInstance)
            .Include(es => es.ExamType)
            .FirstOrDefaultAsync(es => es.Id == examScheduleId)
            ?? throw new KeyNotFoundException("Exam schedule not found.");

        var semesterNumber = await context.Semesters
            .Where(s => s.Id == schedule.SemesterInstance!.SemesterId)
            .Select(s => (int?)s.Number)
            .FirstOrDefaultAsync();

        var curriculumVersionId = await CurriculumVersionResolver.ResolveAsync(
            context, schedule.ProgramId, schedule.SemesterInstance!.AcademicYearId);

        var query = context.SubjectOfferings
            .AsNoTracking()
            .Include(so => so.SubjectCatalog)
            .Include(so => so.CurriculumVersion)
                .ThenInclude(cv => cv!.EffectiveAcademicYear)
            .Where(so => so.ProgramId == schedule.ProgramId
                      && so.Semester != null && so.Semester.Number == semesterNumber
                      && so.HasInternal);

        List<SubjectOffering> offerings;
        if (curriculumVersionId.HasValue)
        {
            offerings = await query.Where(so => so.CurriculumVersionId == curriculumVersionId.Value)
                .OrderBy(so => so.DisplayOrder).ThenBy(so => so.Id)
                .ToListAsync();
            if (offerings.Count == 0)
            {
                offerings = await query.Where(so => so.CurriculumVersionId == null)
                    .OrderBy(so => so.DisplayOrder).ThenBy(so => so.Id)
                    .ToListAsync();
            }
        }
        else
        {
            offerings = await query.Where(so => so.CurriculumVersionId == null)
                .OrderBy(so => so.DisplayOrder).ThenBy(so => so.Id)
                .ToListAsync();
        }

        if (ExamRegistrationBinder.IsReExamSchedule(schedule))
        {
            // Partial/re-exam schedules are sat by older cohorts: surface the
            // offerings actually registered on this schedule (they may belong to
            // an older curriculum) next to the schedule year's resolution.
            var registered = await ExamRegistrationBinder.GetRegisteredSubjectOfferingsAsync(context, examScheduleId);
            foreach (var ro in registered.Where(ro => ro.HasInternal
                                                   && ro.ProgramId == schedule.ProgramId
                                                   && ro.Semester?.Number == semesterNumber))
            {
                if (offerings.All(o => o.Id != ro.Id))
                    offerings.Add(ro);
            }

            // Only subjects a student of this college registered for: the same rows the
            // student list of the next step is drawn from.
            var offeringsWithStudents = await context.ExamSubjectResults
                .AsNoTracking()
                .Where(esr => esr.ExamScheduleId == examScheduleId
                           && esr.IsActive
                           && (esr.IsTheoryRegistered != false || esr.IsPracticalRegistered != false)
                           && esr.ExamRegistration!.ExamScheduleId == examScheduleId
                           && esr.ExamRegistration.CollegeId == effectiveCollege
                           && esr.ExamRegistration.IsActive
                           && esr.ExamRegistration.Status != RegistrationStatus.Withheld
                           && esr.ExamRegistration.Status != RegistrationStatus.Rejected)
                .Select(esr => esr.SubjectOfferingId)
                .Distinct()
                .ToListAsync();

            offerings = offerings
                .Where(o => offeringsWithStudents.Contains(o.Id))
                .OrderByDescending(o => curriculumVersionId.HasValue && o.CurriculumVersionId == curriculumVersionId.Value)
                .ThenBy(o => o.DisplayOrder)
                .ThenBy(o => o.Id)
                .ToList();
        }

        return offerings
            .Select(so => new SubjectOptionDto
            {
                Id = so.Id,
                Name = so.SubjectCatalog != null ? so.SubjectCatalog.SubjectName : "Subject #" + so.Id,
                Code = so.SubjectCatalog != null ? so.SubjectCatalog.SubjectCode : "",
                HasTheory = so.HasTheory,
                HasPractical = so.HasPractical,
                TheoryFullMarks = so.TheoryFullMarks ?? 0f,
                InternalTheoryFullMarks = so.InternalTheoryFullMarks,
                PracticalFullMarks = so.PracticalFullMarks,
                PracticalPassMarks = so.PracticalPassMarks,
                CurriculumVersionId = so.CurriculumVersionId,
                CurriculumVersionName = so.CurriculumVersion?.Name,
                IsStaleCohort = curriculumVersionId.HasValue
                                && so.CurriculumVersionId.HasValue
                                && so.CurriculumVersionId != curriculumVersionId.Value
            })
            .ToList();
    }

    public async Task<SubjectDetailDto> GetSubjectDetailAsync(int subjectOfferingId, int collegeId)
    {
        var effectiveCollege = GetEffectiveCollegeId(collegeId);

        var subjectOffering = await context.SubjectOfferings
            .AsNoTracking()
            .Include(so => so.SubjectCatalog)
            .Where(so => so.Id == subjectOfferingId
                && so.Program != null
                && so.Program.CollegePrograms!.Any(cp => cp.CollegeId == effectiveCollege && cp.IsActive))
            .FirstOrDefaultAsync()
            ?? throw new KeyNotFoundException("Subject offering not found.");

        return new SubjectDetailDto
        {
            SubjectOfferingId = subjectOffering.Id,
            Name = subjectOffering.SubjectCatalog?.SubjectName ?? "Unknown",
            Code = subjectOffering.SubjectCatalog?.SubjectCode ?? "",
            HasTheory = subjectOffering.HasTheory,
            HasPractical = subjectOffering.HasPractical,
            HasInternal = subjectOffering.HasInternal,
            TheoryFullMarks = subjectOffering.TheoryFullMarks ?? 0f,
            TheoryPassMarks = subjectOffering.TheoryPassMarks ?? 0f,
            InternalTheoryFullMarks = subjectOffering.InternalTheoryFullMarks,
            InternalTheoryPassMarks = subjectOffering.InternalTheoryPassMarks
        };
    }

    public async Task<StudentInternalMarksViewModel> GetStudentsForInternalMarksAsync(int examScheduleId, int subjectOfferingId, int collegeId)
    {
        var effectiveCollege = GetEffectiveCollegeId(collegeId);

        var schedule = await ScopedScheduleQuery(effectiveCollege)
            .Include(es => es.SemesterInstance)
            .Include(es => es.ExamType)
            .FirstOrDefaultAsync(es => es.Id == examScheduleId)
            ?? throw new KeyNotFoundException("Exam schedule not found.");

        var isReExam = ExamRegistrationBinder.IsReExamSchedule(schedule);

        var semesterNumber = await context.Semesters
            .Where(s => s.Id == schedule.SemesterInstance!.SemesterId)
            .Select(s => (int?)s.Number)
            .FirstOrDefaultAsync();

        var curriculumVersionId = await CurriculumVersionResolver.ResolveAsync(
            context, schedule.ProgramId, schedule.SemesterInstance!.AcademicYearId);

        var subjectOffering = await context.SubjectOfferings
            .AsNoTracking()
            .FirstOrDefaultAsync(so => so.Id == subjectOfferingId
                && so.ProgramId == schedule.ProgramId
                && so.Semester != null && so.Semester.Number == semesterNumber
                && (isReExam
                    || curriculumVersionId == null
                    || so.CurriculumVersionId == curriculumVersionId.Value
                    || so.CurriculumVersionId == null))
            ?? throw new KeyNotFoundException("Subject offering not found.");

        var examRegistrations = await context.ExamRegistrations
            .AsNoTracking()
            .Where(er => er.ExamScheduleId == examScheduleId
                && er.CollegeId == effectiveCollege
                && er.IsActive
                && er.Status != RegistrationStatus.Withheld
                && er.Status != RegistrationStatus.Rejected)
            .OrderBy(er => er.ExamRollNumber)
            .ThenBy(er => er.Id)
            .ToListAsync();

        var erIds = examRegistrations.Select(er => er.Id).ToList();
        var identities = await StudentIdentityResolver.ResolveAsync(context, erIds);

        var existingResultsQuery = context.ExamSubjectResults
            .AsNoTracking()
            .Where(esr => esr.ExamScheduleId == examScheduleId
                       && esr.SubjectOfferingId == subjectOfferingId);
        if (isReExam)
        {
            // Older cohorts pin their marks rows to a cohort-specific offering,
            // so the student list must be drawn from the rows actually registered
            // on this schedule rather than every registration on it.
            existingResultsQuery = existingResultsQuery
                .Where(esr => erIds.Contains(esr.ExamRegistrationId) && esr.IsActive);
        }

        var existingResults = await existingResultsQuery.ToListAsync();

        // Internal marks are not sat again in a re-exam, so a row still without one offers the
        // student's earlier mark. It is stored only when the college saves the page.
        Dictionary<int, PreviousInternalMarkDto> previousInternals = [];
        if (isReExam)
        {
            var confirmedIds = examRegistrations.Where(er => er.IsResultConfirmed).Select(er => er.Id).ToHashSet();
            var blankIds = existingResults
                .Where(esr => esr.ObtainedMarksTheoryInternal == null
                           && esr.InternalMarkStatus == MarkStatus.Normal
                           && !confirmedIds.Contains(esr.ExamRegistrationId))
                .Select(esr => esr.ExamRegistrationId)
                .Distinct()
                .ToList();
            previousInternals = await ExamRegistrationBinder.FindPreviousInternalMarksAsync(
                context, schedule, subjectOffering, blankIds);
        }

        var rows = examRegistrations
            .Select(er => new { er, existing = existingResults.FirstOrDefault(esr => esr.ExamRegistrationId == er.Id) })
            .Where(x => !isReExam || x.existing != null)
            // Leg-aware re-exam forms may register a student for a single paper;
            // keep the row when either leg is registered (null flags = legacy).
            .Where(x => x.existing == null
                     || x.existing.IsTheoryRegistered != false
                     || x.existing.IsPracticalRegistered != false)
            .Select(x =>
        {
            var existing = x.existing;
            var er = x.er;
            var identity = identities.GetValueOrDefault(er.Id);

            return new StudentInternalMarksRowDto
            {
                ExamRegistrationId = er.Id,
                ExamSubjectResultId = existing?.Id,
                StudentName = identity?.StudentName ?? "",
                RegistrationNumber = identity?.RegistrationNumber ?? "",
                SymbolNumber = er.SymbolNumber ?? er.ExamRollNumber ?? "",
                AcademicYearName = identity?.AcademicYearName ?? "",
                TheoryInternal = existing?.ObtainedMarksTheoryInternal,
                PracticalInternal = existing?.ObtainedMarksPracticalInternal,
                InternalStatus = existing?.InternalMarkStatus ?? MarkStatus.Normal,
                IsSubmitted = existing?.IsSubmitted ?? false,
                PreviousInternal = previousInternals.GetValueOrDefault(er.Id)
            };
        }).ToList();

        rows = rows
            .OrderBy(r => r.StudentName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.RegistrationNumber, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new StudentInternalMarksViewModel
        {
            ExamScheduleId = examScheduleId,
            SubjectOfferingId = subjectOfferingId,
            HasPractical = subjectOffering.HasPractical,
            InternalTheoryFullMarks = subjectOffering.InternalTheoryFullMarks,
            Students = rows
        };
    }

    public async Task<BulkSaveResult> SaveInternalMarksAsync(InternalMarksSaveDto dto)
    {
        var effectiveCollege = GetEffectiveCollegeId(dto.CollegeId);

        var bulkDto = new BulkMarksSaveDto
        {
            SubjectOfferingId = dto.SubjectOfferingId,
            ExamScheduleId = dto.ExamScheduleId,
            SubmitAll = dto.SubmitAll,
            Students = dto.Students
                .Select(s => new StudentMarksRowDto
                {
                    ExamRegistrationId = s.ExamRegistrationId,
                    ExamSubjectResultId = s.ExamSubjectResultId,
                    TheoryInternal = s.TheoryInternal,
                    PracticalInternal = s.PracticalInternal,
                    InternalStatus = s.InternalStatus,
                    IsSubmitted = s.IsSubmitted
                }).ToList()
        };

        return await SaveMarksCoreAsync(bulkDto, effectiveCollege);
    }

    public async Task<List<ExamMarksLedgerDto>> GetInternalMarksForCoreSystemAsync(
        int examScheduleId,
        int? collegeId,
        CancellationToken cancellationToken = default)
    {
        // Only the exam offices may leave the college out; a college admin's is always their own.
        var allColleges = collegeId is null && (userContext.IsSuperAdmin || userContext.IsFacultyAdmin);
        var scheduleQuery = allColleges
            ? OfficeScheduleQuery()
            : ScopedScheduleQuery(GetEffectiveCollegeId(collegeId));

        var schedule = await scheduleQuery
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Include(es => es.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(es => es.Program).ThenInclude(p => p!.Level)
            .Include(es => es.ExamType)
            .FirstOrDefaultAsync(es => es.Id == examScheduleId, cancellationToken)
            ?? throw new KeyNotFoundException("Exam schedule not found.");

        // The same forms the internal marks grid lists.
        var forms = context.ExamRegistrations
            .Where(er => er.ExamScheduleId == schedule.Id
                      && er.IsActive
                      && er.Status != RegistrationStatus.Withheld
                      && er.Status != RegistrationStatus.Rejected);

        List<int> collegeIds;
        if (allColleges)
        {
            collegeIds = await forms.Select(er => er.CollegeId).Distinct().ToListAsync(cancellationToken);
            if (!userContext.IsSuperAdmin)
                collegeIds = collegeIds.Where(id => userContext.FacultyCollegeIds.Contains(id)).ToList();
        }
        else
        {
            collegeIds = [GetEffectiveCollegeId(collegeId)];
        }

        // Grade points are not part of the internal marks file, so no grading scheme is resolved.
        var ledgers = new List<ExamMarksLedgerDto>();
        foreach (var id in collegeIds)
        {
            ledgers.Add(await ExamMarksLedgerBuilder.LoadAsync(
                context, schedule, id, forms.Where(er => er.CollegeId == id), null,
                gradeCalculationService.GetGradePointValue, cancellationToken));
        }

        ledgers = ledgers
            .OrderBy(l => l.CollegeCode, StringComparer.OrdinalIgnoreCase)
            .ThenBy(l => l.CollegeId)
            .ToList();

        await auditLogWriter.LogAsync(ActivityTypes.ResultExported,
            $"Exported the internal marks of exam {schedule.ExamScheduleName} for {(allColleges ? "all colleges" : ledgers[0].CollegeName)} (Core system).",
            new { examScheduleId = schedule.Id, allColleges, collegeIds, format = "Core system internal marks", students = ledgers.Sum(l => l.Students.Count) },
            entityName: nameof(ExamSchedule), entityId: schedule.Id.ToString(CultureInfo.InvariantCulture), actorUserId: userContext.UserId);

        return ledgers;
    }

    private async Task<Dictionary<int, string>> GetRegistrationNumbersForExamRegistrationsAsync(List<int> examRegistrationIds)
    {
        var result = new Dictionary<int, string>();

        var registrations = await context.ExamRegistrations
            .AsNoTracking()
            .Where(er => examRegistrationIds.Contains(er.Id) && er.ApplicationVoucherId != null)
            .Select(er => new { er.Id, er.ApplicationVoucherId })
            .ToListAsync();

        var voucherIds = registrations
            .Where(r => r.ApplicationVoucherId.HasValue)
            .Select(r => r.ApplicationVoucherId!.Value)
            .Distinct()
            .ToList();

        if (voucherIds.Count > 0)
        {
            var vouchers = await context.ApplicationVouchers!
                .AsNoTracking()
                .Where(v => voucherIds.Contains(v.Id) && v.StudentRegistrationId != null)
                .Select(v => new { v.Id, v.StudentRegistrationId })
                .ToListAsync();

            var erIdToSrId = registrations
                .Where(r => r.ApplicationVoucherId.HasValue)
                .Join(vouchers,
                    r => r.ApplicationVoucherId!.Value,
                    v => v.Id,
                    (r, v) => new { r.Id, SrId = v.StudentRegistrationId!.Value })
                .ToDictionary(x => x.Id, x => x.SrId);

            var srIds = erIdToSrId.Values.Distinct().ToList();
            if (srIds.Count > 0)
            {
                var regBySr = await context.StudentRegistrations!
                    .AsNoTracking()
                    .Where(sr => srIds.Contains(sr.Id) && sr.RegistrationNumber != null)
                    .ToDictionaryAsync(sr => sr.Id, sr => sr.RegistrationNumber!);

                foreach (var (erId, srId) in erIdToSrId)
                {
                    if (regBySr.TryGetValue(srId, out var rn))
                        result[erId] = rn;
                }
            }
        }

        var semEnrollments = await context.Set<SemesterEnrollment>()
            .AsNoTracking()
            .Include(se => se.StudentAdmission)
            .Include(se => se.ExamRegistrations)
            .Where(se => se.ExamRegistrations!.Any(er => examRegistrationIds.Contains(er.Id)))
            .ToListAsync();

        var admissionIds = semEnrollments
            .Where(se => se.StudentAdmission != null)
            .Select(se => se.StudentAdmission!.Id)
            .Distinct()
            .ToList();

        if (admissionIds.Count > 0)
        {
            var regByAdmission = await context.StudentRegistrations!
                .AsNoTracking()
                .Where(sr => sr.StudentAdmissionId != null && admissionIds.Contains(sr.StudentAdmissionId!.Value))
                .Select(sr => new { AdmissionId = sr.StudentAdmissionId!.Value, sr.RegistrationNumber })
                .Where(x => x.RegistrationNumber != null)
                .Distinct()
                .ToDictionaryAsync(x => x.AdmissionId, x => x.RegistrationNumber!);

            foreach (var se in semEnrollments)
            {
                if (se.ExamRegistrations == null) continue;
                var regNum = se.StudentAdmission != null && regByAdmission.TryGetValue(se.StudentAdmission.Id, out var rn) ? rn : "";
                foreach (var er in se.ExamRegistrations.Where(er => examRegistrationIds.Contains(er.Id)))
                {
                    result.TryAdd(er.Id, regNum);
                }
            }
        }

        return result;
    }

    public async Task<BulkSaveResult> SaveMarksBulkAsync(BulkMarksSaveDto dto, string collegeAdminUserId)
    {
        if (!await assignmentService.IsCollegeAdminAssignedToSubjectAsync(collegeAdminUserId, dto.SubjectOfferingId))
            throw new UnauthorizedAccessException("You are not assigned to this subject.");

        return await SaveMarksCoreAsync(dto, GetEffectiveCollegeId(null));
    }

    public async Task<BulkSaveResult> SaveCollegeMarksBulkAsync(BulkMarksSaveDto dto, int collegeId, string collegeAdminUserId)
    {
        var subjectOffering = await context.SubjectOfferings
            .AsNoTracking()
            .FirstOrDefaultAsync(so => so.Id == dto.SubjectOfferingId)
            ?? throw new KeyNotFoundException("Subject offering not found.");

        var belongsToCollege = await context.CollegePrograms
            .AnyAsync(cp => cp.CollegeId == collegeId
                         && cp.ProgramId == subjectOffering.ProgramId
                         && cp.IsActive);

        if (!belongsToCollege)
            throw new UnauthorizedAccessException("This subject is not offered at your college.");

        return await SaveMarksCoreAsync(dto, collegeId);
    }

    private async Task<BulkSaveResult> SaveMarksCoreAsync(BulkMarksSaveDto dto, int effectiveCollege)
    {
        var schedule = await ScopedScheduleQuery(effectiveCollege)
            .Include(es => es.SemesterInstance)
            .Include(es => es.ExamType)
            .FirstOrDefaultAsync(es => es.Id == dto.ExamScheduleId)
            ?? throw new KeyNotFoundException("Exam schedule not found.");

        var isReExam = ExamRegistrationBinder.IsReExamSchedule(schedule);

        var semesterNumber = await context.Semesters
            .Where(s => s.Id == schedule.SemesterInstance!.SemesterId)
            .Select(s => (int?)s.Number)
            .FirstOrDefaultAsync();

        var curriculumVersionId = await CurriculumVersionResolver.ResolveAsync(
            context, schedule.ProgramId, schedule.SemesterInstance!.AcademicYearId);

        var subjectOffering = await context.SubjectOfferings
            .FirstOrDefaultAsync(so => so.Id == dto.SubjectOfferingId
                && so.ProgramId == schedule.ProgramId
                && so.Semester != null && so.Semester.Number == semesterNumber
                && (isReExam
                    || curriculumVersionId == null
                    || so.CurriculumVersionId == curriculumVersionId.Value
                    || so.CurriculumVersionId == null))
            ?? throw new KeyNotFoundException("Subject offering not found.");

        var result = new BulkSaveResult { Success = true };

        // Registration id -> the tenant that owns it. A new result row is stored in its
        // registration's tenant, never a fixed one, so the owning faculty can see it.
        var registrationTenants = await context.ExamRegistrations
            .Where(er => er.ExamScheduleId == dto.ExamScheduleId
                && er.CollegeId == effectiveCollege
                && er.IsActive)
            .Where(RegistrationStatusRules.Cleared)
            .Select(er => new { er.Id, er.TenantId, er.IsResultConfirmed })
            .ToDictionaryAsync(er => er.Id, er => (er.TenantId, er.IsResultConfirmed));

        Dictionary<int, int?> batchSchemes = [];
        if (isReExam)
        {
            var regIds = dto.Students.Select(s => s.ExamRegistrationId).Distinct().ToList();
            var batchYears = await ExamRegistrationBinder.ResolveBatchAcademicYearIdsAsync(context, regIds);
            batchSchemes = await ExamRegistrationBinder.ResolveBatchSchemeIdsAsync(context, schedule.ProgramId, batchYears);
        }

        var studentRegIds = dto.Students.Select(s => s.ExamRegistrationId).Distinct().ToList();
        IQueryable<ExamSubjectResult> existingResultsQuery = context.ExamSubjectResults
            .Where(esr => esr.ExamScheduleId == dto.ExamScheduleId
                       && studentRegIds.Contains(esr.ExamRegistrationId));
        if (isReExam)
        {
            existingResultsQuery = existingResultsQuery
                .Where(esr => esr.IsActive)
                .Include(esr => esr.SubjectOffering);
        }
        var existingResults = await existingResultsQuery.ToListAsync();

        var resultsByRegistration = existingResults
            .GroupBy(esr => esr.ExamRegistrationId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var resultsByOfferingKey = existingResults
            .GroupBy(esr => (esr.ExamRegistrationId, esr.SubjectOfferingId))
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var student in dto.Students)
        {
            try
            {
                if (!registrationTenants.TryGetValue(student.ExamRegistrationId, out var registrationInfo)) continue;
                var registrationTenantId = registrationInfo.TenantId;

                // A confirmed result is locked (FWUEMIS IsResultConfirm): the row is
                // reported and left as it is, the other students are still saved.
                if (registrationInfo.IsResultConfirmed)
                {
                    result.Errors.Add($"Student '{student.ExamRegistrationId}': {ResultConfirmationRules.LockedMessage}");
                    continue;
                }

                // A re-exam form holds one row per subject the student re-sits, so the
                // row for this subject is looked up first. Only a row pinned to an
                // older-curriculum offering of the same subject may stand in for it;
                // another subject's row is never overwritten.
                var entity = resultsByOfferingKey.GetValueOrDefault((student.ExamRegistrationId, dto.SubjectOfferingId));
                if (entity == null && isReExam)
                {
                    var formRows = resultsByRegistration.GetValueOrDefault(student.ExamRegistrationId);
                    entity = formRows?.FirstOrDefault(esr =>
                        esr.SubjectOffering?.SubjectCatalogId == subjectOffering.SubjectCatalogId);
                    if (entity == null && formRows is { Count: > 0 }) continue;
                }

                var gradingOffering = subjectOffering;
                if (entity == null)
                {
                    entity = new ExamSubjectResult
                    {
                        TenantId = registrationTenantId,
                        ExamRegistrationId = student.ExamRegistrationId,
                        ExamTypeId = schedule.ExamTypeId,
                        SubjectOfferingId = dto.SubjectOfferingId,
                        ExamScheduleId = dto.ExamScheduleId,
                        IsActive = true,
                        IsSubmitted = false
                    };
                    context.ExamSubjectResults.Add(entity);
                    resultsByOfferingKey[(student.ExamRegistrationId, dto.SubjectOfferingId)] = entity;
                }
                else if (isReExam && entity.SubjectOfferingId != dto.SubjectOfferingId)
                {
                    gradingOffering = entity.SubjectOffering ?? subjectOffering;
                }

                if (!entity.GradingSchemeId.HasValue)
                {
                    if (isReExam && batchSchemes.TryGetValue(student.ExamRegistrationId, out var batchScheme) && batchScheme.HasValue)
                    {
                        entity.GradingSchemeId = batchScheme.Value;
                    }
                    else
                    {
                        var scheduleScheme = gradeCalculationService.ResolveSchemeForProgram(
                            schedule.ProgramId, schedule.SemesterInstance!.AcademicYearId);
                        if (scheduleScheme != null) entity.GradingSchemeId = scheduleScheme.Id;
                    }
                }

                // A status (absent, not qualified, withheld) replaces the numbers; "Marks"
                // with blank boxes keeps the stored numbers, as before.
                MarkStatusRules.EnsureAllowed(MarkComponent.Internal, student.InternalStatus);
                entity.InternalMarkStatus = student.InternalStatus;
                if (student.InternalStatus == MarkStatus.Normal)
                {
                    if (student.TheoryInternal.HasValue)
                        entity.ObtainedMarksTheoryInternal = student.TheoryInternal;
                    if (student.PracticalInternal.HasValue)
                        entity.ObtainedMarksPracticalInternal = student.PracticalInternal;
                }
                gradeCalculationService.AssignGrades(entity, gradingOffering, entity.IsSupplementary);

                if (dto.SubmitAll || student.IsSubmitted)
                {
                    entity.IsSubmitted = true;
                    entity.ExamSubmittedDateTime = DateTime.UtcNow;
                }

                result.SavedCount++;
            }
            catch (Exception ex)
            {
                result.Errors.Add($"Student '{student.ExamRegistrationId}': {ex.Message}");
            }
        }

        await context.SaveChangesAsync();
        result.Success = result.Errors.Count == 0;

        await auditLogWriter.LogAsync(ActivityTypes.MarksSaved,
            $"Marks saved for subject offering {dto.SubjectOfferingId} (schedule {dto.ExamScheduleId}, submitted: {dto.SubmitAll})",
            new { subjectOfferingId = dto.SubjectOfferingId, examScheduleId = dto.ExamScheduleId, submitAll = dto.SubmitAll, savedCount = result.SavedCount, errorCount = result.Errors.Count },
            entityName: "ExamSubjectResult", entityId: dto.SubjectOfferingId.ToString(), actorUserId: userContext.UserId);

        return result;
    }

    public async Task<CollegeAdminDashboardDto> GetCollegeAdminDashboardAsync(string collegeAdminUserId)
    {
        var assignments = await assignmentService.GetAssignmentsAsync(collegeAdminUserId);
        var subjectOfferingIds = assignments.Select(a => a.SubjectOfferingId).Distinct().ToList();

        var subjectOfferings = await context.SubjectOfferings
            .AsNoTracking()
            .Include(so => so.SubjectCatalog)
            .Include(so => so.Program)
            .Include(so => so.Semester)
            .Where(so => subjectOfferingIds.Contains(so.Id))
            .ToListAsync();

        var allExamScheduleIds = assignments
            .Where(a => a.ExamScheduleId != null)
            .Select(a => a.ExamScheduleId!.Value)
            .Distinct()
            .ToList();

        var registrationCounts = await context.ExamRegistrations
            .Where(er => allExamScheduleIds.Contains(er.ExamScheduleId) && er.IsActive)
            .GroupBy(er => new { er.ExamScheduleId, er.ProgramsId })
            .Select(g => new { g.Key.ExamScheduleId, g.Key.ProgramsId, Count = g.Count() })
            .ToListAsync();
        var regCountMap = registrationCounts.ToDictionary(
            x => (x.ExamScheduleId, x.ProgramsId), x => x.Count);

        var marksCounts = await context.ExamSubjectResults
            .Where(esr => allExamScheduleIds.Contains(esr.ExamScheduleId ?? 0)
                       && subjectOfferingIds.Contains(esr.SubjectOfferingId)
                       && esr.IsSubmitted)
            .GroupBy(esr => esr.SubjectOfferingId)
            .Select(g => new { SubjectOfferingId = g.Key, Count = g.Count() })
            .ToListAsync();
        var marksCountMap = marksCounts.ToDictionary(x => x.SubjectOfferingId, x => x.Count);

        return new CollegeAdminDashboardDto
        {
            CollegeAdminUserId = collegeAdminUserId,
            TotalAssignedSubjects = subjectOfferings.Count,
            AssignedSubjects = subjectOfferings.Select(so =>
            {
                var scheduleIds = assignments
                    .Where(a => a.SubjectOfferingId == so.Id && a.ExamScheduleId != null)
                    .Select(a => a.ExamScheduleId!.Value)
                    .Distinct()
                    .ToList();

                var registeredCount = 0;
                foreach (var sid in scheduleIds)
                    if (regCountMap.TryGetValue((sid, so.ProgramId), out var cnt))
                        registeredCount += cnt;

                marksCountMap.TryGetValue(so.Id, out var marksEnteredCount);

                return new CollegeAdminSubjectInfo
                {
                    SubjectOfferingId = so.Id,
                    SubjectName = so.SubjectCatalog?.SubjectName ?? "Unknown",
                    SubjectCode = so.SubjectCatalog?.SubjectCode ?? "",
                    ProgramName = so.Program?.ProgramName ?? "",
                    SemesterName = so.Semester?.Name ?? "",
                    RegisteredStudentCount = registeredCount,
                    MarksEnteredCount = marksEnteredCount
                };
            }).ToList()
        };
    }

    public async Task<MarksEntryViewModel> GetMarksEntryViewAsync(int subjectOfferingId, int examScheduleId, string collegeAdminUserId)
    {
        if (!await assignmentService.IsCollegeAdminAssignedToSubjectAsync(collegeAdminUserId, subjectOfferingId))
            throw new UnauthorizedAccessException("You are not assigned to this subject.");

        var subjectOffering = await context.SubjectOfferings
            .AsNoTracking()
            .Include(so => so.SubjectCatalog)
            .FirstOrDefaultAsync(so => so.Id == subjectOfferingId)
            ?? throw new KeyNotFoundException("Subject offering not found.");

        var isReExam = ExamRegistrationBinder.IsReExamSchedule(await context.ExamSchedules
            .AsNoTracking()
            .FirstOrDefaultAsync(es => es.Id == examScheduleId));

        var registrationsQuery = context.ExamRegistrations
            .AsNoTracking()
            .Where(er => er.ExamScheduleId == examScheduleId
                      && er.ProgramsId == subjectOffering.ProgramId
                      && er.IsActive
                      && er.Status == RegistrationStatus.Registered);

        var examRegistrations = await registrationsQuery.ToListAsync();

        if (isReExam)
        {
            // Older cohorts pin their rows to a cohort-specific offering: only the
            // students actually registered for this offering belong on its sheet.
            var pinnedRegIds = await context.ExamSubjectResults
                .AsNoTracking()
                .Where(esr => esr.ExamScheduleId == examScheduleId
                           && esr.SubjectOfferingId == subjectOfferingId
                           && esr.IsActive)
                .Select(esr => esr.ExamRegistrationId)
                .ToHashSetAsync();
            examRegistrations = examRegistrations.Where(er => pinnedRegIds.Contains(er.Id)).ToList();
        }

        var erIds = examRegistrations.Select(er => er.Id).ToList();

        var studentNames = await StudentNameResolver.ResolveAsync(context, erIds);
        var registrationNumbers = await GetRegistrationNumbersForExamRegistrationsAsync(erIds);

        var existingResults = await context.ExamSubjectResults
            .AsNoTracking()
            .Where(esr => esr.SubjectOfferingId == subjectOfferingId
                       && esr.ExamScheduleId == examScheduleId)
            .ToListAsync();

        var studentRows = examRegistrations.Select(er =>
        {
            var existing = existingResults.FirstOrDefault(esr => esr.ExamRegistrationId == er.Id);
            studentNames.TryGetValue(er.Id, out var name);
            registrationNumbers.TryGetValue(er.Id, out var regNum);

            return new StudentMarksRowDto
            {
                ExamRegistrationId = er.Id,
                ExamSubjectResultId = existing?.Id,
                StudentName = name ?? $"Student #{er.Id}",
                SymbolNumber = er.ExamRollNumber ?? "",
                RegistrationNumber = regNum ?? "",
                TheoryMarks = existing?.ObtainedMarksTheory,
                TheoryConfirm = existing?.ObtainedMarksTheoryConfirm,
                PracticalMarks = existing?.ObtainedMarksPractical,
                PracticalConfirm = existing?.ObtainedMarksPracticalConfirm,
                TheoryInternal = existing?.ObtainedMarksTheoryInternal,
                PracticalInternal = existing?.ObtainedMarksPracticalInternal,
                TotalMarks = existing?.ObtainedMarks,
                GradeLetter = existing?.GradeLetter,
                TheoryStatus = existing?.TheoryMarkStatus ?? MarkStatus.Normal,
                PracticalStatus = existing?.PracticalMarkStatus ?? MarkStatus.Normal,
                InternalStatus = existing?.InternalMarkStatus ?? MarkStatus.Normal,
                MarkStatus = existing?.MarkStatus ?? MarkStatus.Normal,
                IsSubmitted = existing?.IsSubmitted ?? false
            };
        }).ToList();

        return new MarksEntryViewModel
        {
            SubjectOfferingId = subjectOfferingId,
            ExamScheduleId = examScheduleId,
            SubjectName = subjectOffering.SubjectCatalog?.SubjectName ?? "Unknown",
            SubjectCode = subjectOffering.SubjectCatalog?.SubjectCode ?? "",
            TheoryFullMarks = subjectOffering.TheoryFullMarks,
            TheoryPassMarks = subjectOffering.TheoryPassMarks,
            PracticalFullMarks = subjectOffering.PracticalFullMarks,
            PracticalPassMarks = subjectOffering.PracticalPassMarks,
            HasTheory = subjectOffering.HasTheory,
            HasPractical = subjectOffering.HasPractical,
            HasInternal = subjectOffering.HasInternal,
            Students = studentRows
        };
    }

    public async Task<ExcelImportResultDto> ImportMarksFromExcelAsync(Stream excelStream, int subjectOfferingId, int examScheduleId, string collegeAdminUserId)
    {
        if (!await assignmentService.IsCollegeAdminAssignedToSubjectAsync(collegeAdminUserId, subjectOfferingId))
            throw new UnauthorizedAccessException("You are not assigned to this subject.");

        var subjectOffering = await context.SubjectOfferings
            .FirstOrDefaultAsync(so => so.Id == subjectOfferingId)
            ?? throw new KeyNotFoundException("Subject offering not found.");

        var examSchedule = await context.ExamSchedules
            .AsNoTracking()
            .Include(es => es.SemesterInstance)
            .FirstOrDefaultAsync(es => es.Id == examScheduleId);
        var isReExam = ExamRegistrationBinder.IsReExamSchedule(examSchedule);

        HashSet<int>? pinnedRegIds = null;
        if (isReExam)
        {
            pinnedRegIds = (await context.ExamSubjectResults
                .AsNoTracking()
                .Where(esr => esr.ExamScheduleId == examScheduleId
                           && esr.SubjectOfferingId == subjectOfferingId
                           && esr.IsActive)
                .Select(esr => esr.ExamRegistrationId)
                .ToListAsync()).ToHashSet();
        }

        var result = new ExcelImportResultDto();

        using var workbook = new XLWorkbook(excelStream);
        var worksheet = workbook.Worksheet(1);
        var range = worksheet.RangeUsed();
        if (range == null) return result;

        var allRows = range.RowsUsed().ToList();
        if (allRows.Count < 2) return result;

        result.TotalRows = allRows.Count - 1;

        var headerCells = allRows[0].CellsUsed().Select(c => c.GetString().Trim().ToLowerInvariant()).ToList();

        int colSymbolNo = -1, colRegNo = -1, colStudentName = -1;
        int colTheory = -1, colTheoryConfirm = -1;
        int colPractical = -1, colPracticalConfirm = -1;
        int colTheoryInternal = -1, colPracticalInternal = -1;

        for (int i = 0; i < headerCells.Count; i++)
        {
            var h = headerCells[i];
            if (h.Contains("symbol") || h.Contains("roll no") || h.Contains("exam roll")) colSymbolNo = i;
            else if (h.Contains("reg no") || h == "regno" || h.Contains("registration")) colRegNo = i;
            else if (h.Contains("student")) colStudentName = i;
            else if ((h.Contains("theory") || h.Contains("th.")) && h.Contains("confirm")) colTheoryConfirm = i;
            else if ((h.Contains("theory") || h.Contains("th.")) && !h.Contains("internal") && colTheory == -1) colTheory = i;
            else if ((h.Contains("practical") || h.Contains("pr.")) && h.Contains("confirm")) colPracticalConfirm = i;
            else if ((h.Contains("practical") || h.Contains("pr.")) && !h.Contains("internal") && colPractical == -1) colPractical = i;
            else if (h.Contains("theory") && h.Contains("internal")) colTheoryInternal = i;
            else if (h.Contains("practical") && h.Contains("internal")) colPracticalInternal = i;
        }

        if (colSymbolNo == -1 && colRegNo == -1 && colStudentName == -1)
        {
            var foundHeaders = string.Join(", ", headerCells.Select(c => $"\"{c}\""));
            result.Errors.Add($"Could not identify student identifier columns (Symbol No., Reg No., or Student Name). Found headers: {foundHeaders}");
            result.ErrorCount++;
            result.Success = false;
            return result;
        }

        var allExamRegs = await context.ExamRegistrations
            .Where(er => er.ExamScheduleId == examScheduleId && er.IsActive)
            .ToListAsync();

        if (pinnedRegIds != null)
            allExamRegs = allExamRegs.Where(er => pinnedRegIds.Contains(er.Id)).ToList();

        var allRegIds = allExamRegs.Select(er => er.Id).ToList();
        var allNames = await StudentNameResolver.ResolveAsync(context, allRegIds);
        var allRegNos = await GetRegistrationNumbersForExamRegistrationsAsync(allRegIds);

        var existingResultsQuery = context.ExamSubjectResults
            .Where(esr => esr.ExamScheduleId == examScheduleId
                       && allRegIds.Contains(esr.ExamRegistrationId));
        if (isReExam)
        {
            existingResultsQuery = existingResultsQuery
                .Where(esr => esr.IsActive)
                .Include(esr => esr.SubjectOffering);
        }
        else
            existingResultsQuery = existingResultsQuery
                .Where(esr => esr.SubjectOfferingId == subjectOfferingId);
        var existingResults = (await existingResultsQuery.ToListAsync())
            .GroupBy(esr => esr.ExamRegistrationId)
            .ToDictionary(g => g.Key, g => g.First());

        Dictionary<int, int?> importBatchSchemes = [];
        if (isReExam)
        {
            var batchYears = await ExamRegistrationBinder.ResolveBatchAcademicYearIdsAsync(context, allRegIds);
            importBatchSchemes = await ExamRegistrationBinder.ResolveBatchSchemeIdsAsync(context, subjectOffering.ProgramId, batchYears);
        }

        var examTypeId = await context.ExamSchedules
            .Where(es => es.Id == examScheduleId)
            .Select(es => es.ExamTypeId)
            .FirstOrDefaultAsync();

        foreach (var row in allRows.Skip(1))
        {
            try
            {
                var examRollNumber = colSymbolNo >= 0 ? row.Cell(colSymbolNo + 1).GetString().Trim() : "";
                var regNo = colRegNo >= 0 ? row.Cell(colRegNo + 1).GetString().Trim() : "";
                var studentName = colStudentName >= 0 ? row.Cell(colStudentName + 1).GetString().Trim() : "";

                var theoryStr = colTheory >= 0 ? row.Cell(colTheory + 1).GetString().Trim() : "";
                var theoryConfirmStr = colTheoryConfirm >= 0 ? row.Cell(colTheoryConfirm + 1).GetString().Trim() : "";
                var practicalStr = colPractical >= 0 ? row.Cell(colPractical + 1).GetString().Trim() : "";
                var practicalConfirmStr = colPracticalConfirm >= 0 ? row.Cell(colPracticalConfirm + 1).GetString().Trim() : "";
                var theoryInternalStr = colTheoryInternal >= 0 ? row.Cell(colTheoryInternal + 1).GetString().Trim() : "";
                var practicalInternalStr = colPracticalInternal >= 0 ? row.Cell(colPracticalInternal + 1).GetString().Trim() : "";

                var examReg = allExamRegs.FirstOrDefault(er => er.ExamRollNumber == examRollNumber);

                if (examReg == null && !string.IsNullOrEmpty(studentName))
                {
                    examReg = allExamRegs.FirstOrDefault(er =>
                        allNames.TryGetValue(er.Id, out var name) &&
                        string.Equals(name, studentName, StringComparison.OrdinalIgnoreCase));
                }

                if (examReg == null && !string.IsNullOrEmpty(regNo))
                {
                    examReg = allExamRegs.FirstOrDefault(er =>
                        allRegNos.TryGetValue(er.Id, out var rn) &&
                        string.Equals(rn, regNo, StringComparison.OrdinalIgnoreCase));
                }

                if (examReg == null)
                {
                    var identifier = !string.IsNullOrEmpty(examRollNumber) ? examRollNumber
                        : !string.IsNullOrEmpty(regNo) ? regNo
                        : studentName;
                    result.Errors.Add($"Row {row.RowNumber()}: No exam registration found for '{identifier}'.");
                    result.ErrorCount++;
                    continue;
                }

                if (examReg.IsResultConfirmed)
                {
                    result.Errors.Add($"Row {row.RowNumber()}: {ResultConfirmationRules.LockedMessage}");
                    result.ErrorCount++;
                    continue;
                }

                ExamSubjectResult? existing = existingResults.GetValueOrDefault(examReg.Id);
                SubjectOffering? gradingOffering = subjectOffering;
                if (isReExam && existing != null && existing.SubjectOfferingId != subjectOfferingId)
                    gradingOffering = existing.SubjectOffering ?? subjectOffering;

                // A cell may hold a number or a status token (Abs, Exp, NQ, WH), as in
                // FWUEMIS sheets. The token sets the component's status and leaves the
                // mark empty.
                var theoryMarks = ParseMarkCell(theoryStr, MarkComponent.Theory, out var theoryStatus);
                var theoryConfirmMarks = ParseMarkCell(theoryConfirmStr, MarkComponent.Theory, out _);
                var practicalMarks = ParseMarkCell(practicalStr, MarkComponent.Practical, out var practicalStatus);
                var practicalConfirmMarks = ParseMarkCell(practicalConfirmStr, MarkComponent.Practical, out _);
                var theoryInternal = ParseMarkCell(theoryInternalStr, MarkComponent.Internal, out var internalStatus);
                var practicalInternal = ParseMarkCell(practicalInternalStr, MarkComponent.Internal, out var practicalInternalStatus);
                if (internalStatus == MarkStatus.Normal) internalStatus = practicalInternalStatus;

                int? schemeId = isReExam
                    ? importBatchSchemes.GetValueOrDefault(examReg.Id)
                    : gradeCalculationService.ResolveSchemeForProgram(
                        subjectOffering.ProgramId, examSchedule?.SemesterInstance?.AcademicYearId)?.Id;

                if (existing != null)
                {
                    existing.ObtainedMarksTheory = theoryMarks;
                    existing.ObtainedMarksTheoryConfirm = theoryConfirmMarks;
                    existing.ObtainedMarksPractical = practicalMarks;
                    existing.ObtainedMarksPracticalConfirm = practicalConfirmMarks;
                    existing.ObtainedMarksTheoryInternal = theoryInternal;
                    existing.ObtainedMarksPracticalInternal = practicalInternal;
                    existing.TheoryMarkStatus = theoryStatus;
                    existing.PracticalMarkStatus = practicalStatus;
                    existing.InternalMarkStatus = internalStatus;
                    if (!existing.GradingSchemeId.HasValue) existing.GradingSchemeId = schemeId;
                    gradeCalculationService.AssignGrades(existing, gradingOffering, existing.IsSupplementary);
                }
                else
                {
                    var newResult = new ExamSubjectResult
                    {
                        TenantId = examReg.TenantId,
                        ExamRegistrationId = examReg.Id,
                        ExamTypeId = examTypeId,
                        SubjectOfferingId = subjectOfferingId,
                        ExamScheduleId = examScheduleId,
                        GradingSchemeId = schemeId,
                        ObtainedMarksTheory = theoryMarks,
                        ObtainedMarksTheoryConfirm = theoryConfirmMarks,
                        ObtainedMarksPractical = practicalMarks,
                        ObtainedMarksPracticalConfirm = practicalConfirmMarks,
                        ObtainedMarksTheoryInternal = theoryInternal,
                        ObtainedMarksPracticalInternal = practicalInternal,
                        TheoryMarkStatus = theoryStatus,
                        PracticalMarkStatus = practicalStatus,
                        InternalMarkStatus = internalStatus,
                        IsActive = true,
                        IsSubmitted = false
                    };
                    context.ExamSubjectResults.Add(newResult);
                    existingResults[examReg.Id] = newResult;
                    gradeCalculationService.AssignGrades(newResult, subjectOffering);
                }

                result.SuccessCount++;
                result.ImportedCount++;
            }
            catch (Exception ex)
            {
                result.Errors.Add($"Row {row.RowNumber()}: {ex.Message}");
                result.ErrorCount++;
            }
        }

        result.SkippedCount = result.ErrorCount;

        await context.SaveChangesAsync();
        result.Success = result.Errors.Count == 0;
        return result;
    }

    public async Task<byte[]> ExportMarksTemplateAsync(int subjectOfferingId, int examScheduleId)
    {
        var subjectOffering = await context.SubjectOfferings
            .AsNoTracking()
            .Include(so => so.SubjectCatalog)
            .FirstOrDefaultAsync(so => so.Id == subjectOfferingId)
            ?? throw new KeyNotFoundException("Subject offering not found.");

        var isReExam = ExamRegistrationBinder.IsReExamSchedule(await context.ExamSchedules
            .AsNoTracking()
            .FirstOrDefaultAsync(es => es.Id == examScheduleId));

        var examRegistrations = await context.ExamRegistrations
            .AsNoTracking()
            .Where(er => er.ExamScheduleId == examScheduleId
                      && er.ProgramsId == subjectOffering.ProgramId
                      && er.IsActive
                      && er.Status == RegistrationStatus.Registered)
            .ToListAsync();

        if (isReExam)
        {
            var pinnedRegIds = await context.ExamSubjectResults
                .AsNoTracking()
                .Where(esr => esr.ExamScheduleId == examScheduleId
                           && esr.SubjectOfferingId == subjectOfferingId
                           && esr.IsActive)
                .Select(esr => esr.ExamRegistrationId)
                .ToHashSetAsync();
            examRegistrations = examRegistrations.Where(er => pinnedRegIds.Contains(er.Id)).ToList();
        }

        var erIds = examRegistrations.Select(er => er.Id).ToList();
        var studentNames = await StudentNameResolver.ResolveAsync(context, erIds);
        var registrationNumbers = await GetRegistrationNumbersForExamRegistrationsAsync(erIds);

        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Marks");

        ws.Cell(1, 1).Value = "S.N.";
        ws.Cell(1, 2).Value = "Student Name";
        ws.Cell(1, 3).Value = "Symbol No.";
        ws.Cell(1, 4).Value = "Reg No.";
        ws.Cell(1, 5).Value = $"Theory Marks (Full: {subjectOffering.TheoryFullMarks})";
        ws.Cell(1, 6).Value = "Theory Marks (Confirm)";
        ws.Cell(1, 7).Value = subjectOffering.HasPractical
            ? $"Practical Marks (Full: {subjectOffering.PracticalFullMarks})"
            : "Practical Marks";
        ws.Cell(1, 8).Value = "Practical Marks (Confirm)";
        ws.Cell(1, 9).Value = subjectOffering.HasInternal ? "Theory Internal" : "";
        ws.Cell(1, 10).Value = subjectOffering.HasInternal ? "Practical Internal" : "";

        var headerRange = ws.Range(1, 1, 1, 10);
        headerRange.Style.Font.Bold = true;
        headerRange.Style.Fill.BackgroundColor = XLColor.LightGray;

        var row = 2;
        var sn = 1;
        foreach (var er in examRegistrations)
        {
            studentNames.TryGetValue(er.Id, out var name);
            registrationNumbers.TryGetValue(er.Id, out var regNo);

            ws.Cell(row, 1).Value = sn++;
            ws.Cell(row, 2).Value = name ?? "";
            ws.Cell(row, 3).Value = er.ExamRollNumber ?? "";
            ws.Cell(row, 4).Value = regNo ?? "";
            ws.Cell(row, 5).Value = "";
            ws.Cell(row, 6).Value = "";
            ws.Cell(row, 7).Value = "";
            ws.Cell(row, 8).Value = "";
            ws.Cell(row, 9).Value = "";
            ws.Cell(row, 10).Value = "";

            row++;
        }

        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<byte[]> ExportMarksAsync(int subjectOfferingId, int examScheduleId)
    {
        var subjectOffering = await context.SubjectOfferings
            .AsNoTracking()
            .Include(so => so.SubjectCatalog)
            .FirstOrDefaultAsync(so => so.Id == subjectOfferingId)
            ?? throw new KeyNotFoundException("Subject offering not found.");

        var isReExam = ExamRegistrationBinder.IsReExamSchedule(await context.ExamSchedules
            .AsNoTracking()
            .FirstOrDefaultAsync(es => es.Id == examScheduleId));

        var examRegistrations = await context.ExamRegistrations
            .AsNoTracking()
            .Where(er => er.ExamScheduleId == examScheduleId
                      && er.ProgramsId == subjectOffering.ProgramId
                      && er.IsActive
                      && er.Status == RegistrationStatus.Registered)
            .ToListAsync();

        if (isReExam)
        {
            var pinnedRegIds = await context.ExamSubjectResults
                .AsNoTracking()
                .Where(esr => esr.ExamScheduleId == examScheduleId
                           && esr.SubjectOfferingId == subjectOfferingId
                           && esr.IsActive)
                .Select(esr => esr.ExamRegistrationId)
                .ToHashSetAsync();
            examRegistrations = examRegistrations.Where(er => pinnedRegIds.Contains(er.Id)).ToList();
        }

        var erIds = examRegistrations.Select(er => er.Id).ToList();
        var existingResults = await context.ExamSubjectResults
            .AsNoTracking()
            .Where(esr => esr.SubjectOfferingId == subjectOfferingId
                       && esr.ExamScheduleId == examScheduleId)
            .ToDictionaryAsync(esr => esr.ExamRegistrationId);

        var studentNames = await StudentNameResolver.ResolveAsync(context, erIds);
        var registrationNumbers = await GetRegistrationNumbersForExamRegistrationsAsync(erIds);

        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Marks");

        ws.Cell(1, 1).Value = "S.N.";
        ws.Cell(1, 2).Value = "Student Name";
        ws.Cell(1, 3).Value = "Symbol No.";
        ws.Cell(1, 4).Value = "Reg No.";
        ws.Cell(1, 5).Value = $"Theory (Full: {subjectOffering.TheoryFullMarks})";
        ws.Cell(1, 6).Value = "Theory (Confirm)";
        ws.Cell(1, 7).Value = subjectOffering.HasPractical
            ? $"Practical (Full: {subjectOffering.PracticalFullMarks})"
            : "Practical";
        ws.Cell(1, 8).Value = "Practical (Confirm)";
        ws.Cell(1, 9).Value = subjectOffering.HasInternal ? "Theory Internal" : "";
        ws.Cell(1, 10).Value = subjectOffering.HasInternal ? "Practical Internal" : "";
        ws.Cell(1, 11).Value = "Total";
        ws.Cell(1, 12).Value = "Grade";
        ws.Cell(1, 13).Value = "Status";
        ws.Cell(1, 14).Value = "Submitted";

        var headerRange = ws.Range(1, 1, 1, 14);
        headerRange.Style.Font.Bold = true;
        headerRange.Style.Fill.BackgroundColor = XLColor.LightGray;

        var row = 2;
        var sn = 1;
        foreach (var er in examRegistrations)
        {
            studentNames.TryGetValue(er.Id, out var name);
            registrationNumbers.TryGetValue(er.Id, out var regNo);
            existingResults.TryGetValue(er.Id, out var result);

            ws.Cell(row, 1).Value = sn++;
            ws.Cell(row, 2).Value = name ?? "";
            ws.Cell(row, 3).Value = er.ExamRollNumber ?? "";
            ws.Cell(row, 4).Value = regNo ?? "";
            // A component with a status shows its token (Abs, Exp, NQ, WH) in place of a number.
            SetMarkCell(ws.Cell(row, 5), result?.ObtainedMarksTheory ?? 0, result?.TheoryMarkStatus ?? MarkStatus.Normal);
            SetMarkCell(ws.Cell(row, 6), result?.ObtainedMarksTheoryConfirm ?? 0, result?.TheoryMarkStatus ?? MarkStatus.Normal);
            SetMarkCell(ws.Cell(row, 7), result?.ObtainedMarksPractical ?? 0, result?.PracticalMarkStatus ?? MarkStatus.Normal);
            SetMarkCell(ws.Cell(row, 8), result?.ObtainedMarksPracticalConfirm ?? 0, result?.PracticalMarkStatus ?? MarkStatus.Normal);
            SetMarkCell(ws.Cell(row, 9), result?.ObtainedMarksTheoryInternal, result?.InternalMarkStatus ?? MarkStatus.Normal);
            SetMarkCell(ws.Cell(row, 10), result?.ObtainedMarksPracticalInternal, result?.InternalMarkStatus ?? MarkStatus.Normal);
            ws.Cell(row, 11).Value = result?.ObtainedMarks?.ToString() ?? "";
            ws.Cell(row, 12).Value = result?.GradeLetter ?? "";
            ws.Cell(row, 13).Value = result == null
                ? ""
                : gradeCalculationService.IsStudentPassing(result, subjectOffering) ? "Pass" : "Fail";
            ws.Cell(row, 14).Value = result?.IsSubmitted == true ? "Yes" : "No";

            row++;
        }

        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        workbook.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// A mark cell of an uploaded sheet: a number, a status token (Abs, Exp, NQ, WH) or
    /// blank. A token that may not be written on the component is an error, as a
    /// number above the full marks would be.
    /// </summary>
    private static float? ParseMarkCell(string raw, MarkComponent component, out MarkStatus status)
    {
        status = MarkStatus.Normal;
        if (string.IsNullOrWhiteSpace(raw)) return null;

        if (MarkStatusRules.TryParse(raw, out var parsed))
        {
            MarkStatusRules.EnsureAllowed(component, parsed);
            status = parsed;
            return null;
        }

        return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static void SetMarkCell(IXLCell cell, float? value, MarkStatus status)
    {
        if (status != MarkStatus.Normal)
            cell.Value = MarkStatusRules.Token(status) ?? "";
        else if (value.HasValue)
            cell.Value = value.Value;
        else
            cell.Value = "";
    }

    /// <summary>Active exams an exam office may read without naming a college; a faculty admin only the faculty's.</summary>
    private IQueryable<ExamSchedule> OfficeScheduleQuery()
    {
        var query = context.ExamSchedules.AsNoTracking().Where(es => es.IsActive);
        if (userContext.IsSuperAdmin)
            return query;

        var facultyId = userContext.FacultyId
            ?? throw new UnauthorizedAccessException("No faculty associated with your account.");
        return query.Where(es => es.Program != null && es.Program.FacultyId == facultyId);
    }

    private IQueryable<ExamSchedule> ScopedScheduleQuery(int effectiveCollegeId)
    {
        var collegeProgramIds = context.CollegePrograms
            .Where(cp => cp.CollegeId == effectiveCollegeId && cp.IsActive)
            .Select(cp => cp.ProgramId);

        var query = context.ExamSchedules
            .AsNoTracking()
            .Where(es => es.IsActive
                && (es.CollegeId == null || es.CollegeId == effectiveCollegeId)
                && collegeProgramIds.Contains(es.ProgramId));

        if (userContext.IsFacultyAdmin && userContext.FacultyId.HasValue)
        {
            var facultyId = userContext.FacultyId.Value;
            query = query.Where(es => es.Program != null && es.Program.FacultyId == facultyId);
        }

        return query;
    }

    private int GetEffectiveCollegeId(int? requestedCollegeId)
    {
        if (userContext.IsCollegeAdmin)
        {
            if (userContext.CollegeId is not int collegeId)
                throw new UnauthorizedAccessException("No college associated with your account.");
            return collegeId;
        }

        if (userContext.IsFacultyAdmin)
        {
            if (!requestedCollegeId.HasValue)
                throw new UnauthorizedAccessException("A college must be selected.");
            if (!userContext.FacultyCollegeIds.Contains(requestedCollegeId.Value))
                throw new UnauthorizedAccessException("You do not have access to this college.");
            return requestedCollegeId.Value;
        }

        if (userContext.IsSuperAdmin)
        {
            if (!requestedCollegeId.HasValue)
                throw new UnauthorizedAccessException("A college must be selected.");
            return requestedCollegeId.Value;
        }

        throw new UnauthorizedAccessException("You are not authorized to manage marks.");
    }
}
