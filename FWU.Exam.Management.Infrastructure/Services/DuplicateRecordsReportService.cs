using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// The read-only side of H10. New rows cannot repeat these keys any more (unique indexes
/// and checks in the create paths), but the rows that already did are left exactly as
/// they are. This report shows them to the exam office so each pair can be looked at.
/// Every list is within the caller's college or faculty scope.
/// </summary>
public class DuplicateRecordsReportService(AppDbContext context, IUserContext userContext) : IDuplicateRecordsReportService
{
    public async Task<DuplicateRecordsReportDto> BuildAsync(CancellationToken cancellationToken = default)
    {
        return new DuplicateRecordsReportDto
        {
            ExamForms = await LoadExamFormsAsync(cancellationToken),
            SubjectResults = await LoadSubjectResultsAsync(cancellationToken),
            AdmitCards = await LoadAdmitCardsAsync(cancellationToken),
            Enrollments = await LoadEnrollmentsAsync(cancellationToken)
        };
    }

    // Each query asks SQL Server for the rows whose key appears more than once, with a
    // correlated count, instead of pulling a table into memory. The counts look at the
    // whole table, not only the caller's scope: a form duplicated across two colleges is
    // still a duplicate, and the caller sees the rows that are theirs.

    private async Task<List<DuplicateExamFormDto>> LoadExamFormsAsync(CancellationToken cancellationToken)
    {
        var all = context.ExamRegistrations.AsNoTracking();
        var rows = await all
            .ApplyScope(userContext)
            .Where(er => er.IsActive && er.StudentRegistrationId != null)
            .Where(er => all.Count(o => o.IsActive
                                     && o.StudentRegistrationId == er.StudentRegistrationId
                                     && o.ExamScheduleId == er.ExamScheduleId) > 1)
            .OrderBy(er => er.StudentRegistrationId).ThenBy(er => er.ExamScheduleId).ThenBy(er => er.Id)
            .Select(er => new
            {
                er.Id,
                StudentRegistrationId = er.StudentRegistrationId!.Value,
                er.StudentRegistration!.RegistrationNumber,
                er.StudentRegistration.FirstName,
                er.StudentRegistration.MiddleName,
                er.StudentRegistration.LastName,
                er.ExamScheduleId,
                ExamScheduleName = er.ExamSchedule != null ? er.ExamSchedule.ExamScheduleName : null,
                CollegeName = er.College != null ? er.College.Name : null,
                er.Status,
                er.SymbolNumber,
                er.RegistrationDate,
                HasAdmitCard = context.AdmitCards.Any(ac => ac.ExamRegistrationId == er.Id && ac.IsActive),
                ResultCount = context.ExamSubjectResults.Count(r => r.ExamRegistrationId == er.Id && r.IsActive)
            })
            .ToListAsync(cancellationToken);

        return rows.Select(r => new DuplicateExamFormDto
        {
            GroupKey = $"{r.StudentRegistrationId}/{r.ExamScheduleId}",
            Id = r.Id,
            StudentRegistrationId = r.StudentRegistrationId,
            RegistrationNumber = r.RegistrationNumber,
            StudentName = r.FirstName.GetFullName(r.MiddleName, r.LastName),
            ExamScheduleId = r.ExamScheduleId,
            ExamScheduleName = r.ExamScheduleName,
            CollegeName = r.CollegeName,
            Status = r.Status,
            SymbolNumber = r.SymbolNumber,
            RegistrationDate = r.RegistrationDate,
            HasAdmitCard = r.HasAdmitCard,
            ResultCount = r.ResultCount
        }).ToList();
    }

    private async Task<List<DuplicateSubjectResultDto>> LoadSubjectResultsAsync(CancellationToken cancellationToken)
    {
        var scopedForms = context.ExamRegistrations.AsNoTracking().ApplyScope(userContext);
        var all = context.ExamSubjectResults.AsNoTracking();
        var rows = await all
            .Where(r => r.IsActive && scopedForms.Any(f => f.Id == r.ExamRegistrationId))
            .Where(r => all.Count(o => o.IsActive
                                    && o.ExamRegistrationId == r.ExamRegistrationId
                                    && o.SubjectOfferingId == r.SubjectOfferingId) > 1)
            .OrderBy(r => r.ExamRegistrationId).ThenBy(r => r.SubjectOfferingId).ThenBy(r => r.Id)
            .Select(r => new DuplicateSubjectResultDto
            {
                GroupKey = r.ExamRegistrationId + "/" + r.SubjectOfferingId,
                Id = r.Id,
                ExamRegistrationId = r.ExamRegistrationId,
                SymbolNumber = r.ExamRegistration != null ? r.ExamRegistration.SymbolNumber : null,
                ExamScheduleName = r.ExamRegistration != null && r.ExamRegistration.ExamSchedule != null
                    ? r.ExamRegistration.ExamSchedule.ExamScheduleName : null,
                SubjectOfferingId = r.SubjectOfferingId,
                SubjectCode = r.SubjectOffering != null && r.SubjectOffering.SubjectCatalog != null
                    ? r.SubjectOffering.SubjectCatalog.SubjectCode : null,
                SubjectName = r.SubjectOffering != null && r.SubjectOffering.SubjectCatalog != null
                    ? r.SubjectOffering.SubjectCatalog.SubjectName : null,
                TheoryMarks = r.ObtainedMarksTheory,
                PracticalMarks = r.ObtainedMarksPractical,
                GradeLetter = r.GradeLetter,
                IsSubmitted = r.IsSubmitted
            })
            .ToListAsync(cancellationToken);
        return rows;
    }

    private async Task<List<DuplicateAdmitCardDto>> LoadAdmitCardsAsync(CancellationToken cancellationToken)
    {
        var all = context.AdmitCards.AsNoTracking();
        return await all
            .ApplyScope(userContext)
            .Where(ac => ac.IsActive)
            .Where(ac => all.Count(o => o.IsActive && o.ExamRegistrationId == ac.ExamRegistrationId) > 1)
            .OrderBy(ac => ac.ExamRegistrationId).ThenBy(ac => ac.Id)
            .Select(ac => new DuplicateAdmitCardDto
            {
                GroupKey = ac.ExamRegistrationId.ToString(),
                Id = ac.Id,
                ExamRegistrationId = ac.ExamRegistrationId,
                AdmitCardNumber = ac.AdmitCardNumber,
                ExamScheduleName = ac.ExamSchedule != null ? ac.ExamSchedule.ExamScheduleName : null,
                RegistrationNumber = ac.RegistrationNumber,
                ExamRollNo = ac.ExamRollNo,
                GeneratedDate = ac.GeneratedDate,
                IsDownloaded = ac.IsDownloaded
            })
            .ToListAsync(cancellationToken);
    }

    private async Task<List<DuplicateEnrollmentDto>> LoadEnrollmentsAsync(CancellationToken cancellationToken)
    {
        var scopedAdmissions = context.StudentAdmissions.AsNoTracking().ApplyScope(userContext);
        var all = context.SemesterEnrollments.AsNoTracking();
        var rows = await all
            .Where(se => scopedAdmissions.Any(a => a.Id == se.StudentAdmissionId))
            .Where(se => all.Count(o => o.StudentAdmissionId == se.StudentAdmissionId
                                     && o.SemesterInstanceId == se.SemesterInstanceId) > 1)
            .OrderBy(se => se.StudentAdmissionId).ThenBy(se => se.SemesterInstanceId).ThenBy(se => se.Id)
            .Select(se => new
            {
                se.Id,
                se.StudentAdmissionId,
                FirstName = se.StudentAdmission != null ? se.StudentAdmission.FirstName : null,
                MiddleName = se.StudentAdmission != null ? se.StudentAdmission.MiddleName : null,
                LastName = se.StudentAdmission != null ? se.StudentAdmission.LastName : null,
                RegistrationNumber = context.StudentRegistrations
                    .Where(sr => sr.StudentAdmissionId == se.StudentAdmissionId)
                    .Select(sr => sr.RegistrationNumber)
                    .FirstOrDefault(),
                se.SemesterInstanceId,
                SemesterName = se.SemesterInstance != null && se.SemesterInstance.Semester != null
                    ? se.SemesterInstance.Semester.Name : null,
                AcademicYearName = se.SemesterInstance != null && se.SemesterInstance.AcademicYear != null
                    ? se.SemesterInstance.AcademicYear.AcademicYearName : null,
                ProgramName = se.SemesterInstance != null && se.SemesterInstance.Program != null
                    ? se.SemesterInstance.Program.ProgramName : null,
                se.EnrollmentStatus,
                se.EnrolledDate
            })
            .ToListAsync(cancellationToken);

        return rows.Select(r => new DuplicateEnrollmentDto
        {
            GroupKey = $"{r.StudentAdmissionId}/{r.SemesterInstanceId}",
            Id = r.Id,
            StudentAdmissionId = r.StudentAdmissionId,
            StudentName = r.FirstName.GetFullName(r.MiddleName, r.LastName),
            RegistrationNumber = r.RegistrationNumber,
            SemesterInstanceId = r.SemesterInstanceId,
            SemesterName = r.SemesterName,
            AcademicYearName = r.AcademicYearName,
            ProgramName = r.ProgramName,
            EnrollmentStatus = r.EnrollmentStatus.ToString(),
            EnrolledDate = r.EnrolledDate
        }).ToList();
    }
}
