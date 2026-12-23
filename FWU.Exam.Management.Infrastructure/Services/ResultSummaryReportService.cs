using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// FWUEMIS <c>VwResultSummary</c> in the new model: one line per exam schedule and college
/// with the cleared exam forms, the published result records (appeared), how many of them
/// passed and failed, and the forms still without a published result (pending). Three
/// grouped queries, no row is loaded one by one; the signed-in user's scope applies to the
/// forms, the records and the schedules alike.
/// </summary>
public class ResultSummaryReportService(AppDbContext context, IUserContext userContext) : IResultSummaryReportService
{
    public async Task<ResultSummaryReportDto> BuildAsync(ResultSummaryFilterDto filter, CancellationToken cancellationToken = default)
    {
        filter ??= new ResultSummaryFilterDto();

        // 1. The schedules the filters select, with everything the lines name.
        var schedules = await ApplyScheduleFilters(
                context.ExamSchedules.AsNoTracking().ApplyScope(userContext), filter)
            .Select(s => new ScheduleDescriptor(
                s.Id,
                s.ExamScheduleName,
                s.SemesterInstance != null && s.SemesterInstance.AcademicYear != null ? s.SemesterInstance.AcademicYear.AcademicYearName : "",
                s.Level != null ? s.Level.LevelName : (s.Program != null && s.Program.Level != null ? s.Program.Level.LevelName : ""),
                s.Program != null && s.Program.Faculty != null ? s.Program.Faculty.Name : "",
                s.Program != null ? s.Program.ProgramName : "",
                s.SemesterInstance != null && s.SemesterInstance.Semester != null ? s.SemesterInstance.Semester.Name : "",
                s.SemesterInstance != null && s.SemesterInstance.Semester != null ? s.SemesterInstance.Semester.Number : 0,
                s.ExamType != null ? s.ExamType.Name : ""))
            .ToListAsync(cancellationToken);

        if (schedules.Count == 0)
            return new ResultSummaryReportDto { Filter = filter };

        var byScheduleId = schedules.ToDictionary(s => s.Id);

        // 2. Cleared forms per schedule and college.
        var formsQuery = context.ExamRegistrations.AsNoTracking()
            .ApplyScope(userContext)
            .Where(er => er.IsActive && er.ExamSchedule != null)
            .Where(RegistrationStatusRules.Cleared);
        formsQuery = ApplyScheduleFilters(formsQuery, filter, er => er.ExamSchedule!);
        if (filter.CollegeId.HasValue)
            formsQuery = formsQuery.Where(er => er.CollegeId == filter.CollegeId.Value);

        var forms = await formsQuery
            .GroupBy(er => new { er.ExamScheduleId, er.CollegeId })
            .Select(g => new { g.Key.ExamScheduleId, g.Key.CollegeId, Count = g.Count() })
            .ToListAsync(cancellationToken);

        // 3. Published result records per schedule and college.
        var recordsQuery = context.ResultRecords.AsNoTracking()
            .ApplyScope(userContext)
            .Where(rr => rr.ExamScheduleId != null && rr.ExamSchedule != null);
        recordsQuery = ApplyScheduleFilters(recordsQuery, filter, rr => rr.ExamSchedule!);
        if (filter.CollegeId.HasValue)
            recordsQuery = recordsQuery.Where(rr => rr.CollegeId == filter.CollegeId.Value);

        var records = await recordsQuery
            .GroupBy(rr => new { ExamScheduleId = rr.ExamScheduleId!.Value, rr.CollegeId })
            .Select(g => new
            {
                g.Key.ExamScheduleId,
                g.Key.CollegeId,
                Appeared = g.Count(),
                Passed = g.Count(rr => rr.Result != null && rr.Result.Trim().ToLower() == "pass")
            })
            .ToListAsync(cancellationToken);

        // 4. College names. The college filter hides colleges without a faculty link for the
        //    office, so the names are read without it: the ids already passed the user's scope.
        var collegeIds = forms.Select(f => f.CollegeId).Concat(records.Select(r => r.CollegeId)).Distinct().ToList();
        var colleges = collegeIds.Count == 0
            ? new Dictionary<int, (string Code, string Name)>()
            : await context.Colleges.AsNoTracking().IgnoreQueryFilters()
                .Where(c => collegeIds.Contains(c.Id))
                .Select(c => new { c.Id, c.Code, c.Name })
                .ToDictionaryAsync(c => c.Id, c => (c.Code, c.Name), cancellationToken);

        // 5. One line per (schedule, college) seen in either count.
        var keys = forms.Select(f => (f.ExamScheduleId, f.CollegeId))
            .Concat(records.Select(r => (r.ExamScheduleId, r.CollegeId)))
            .Distinct();

        var formsByKey = forms.ToDictionary(f => (f.ExamScheduleId, f.CollegeId), f => f.Count);
        var recordsByKey = records.ToDictionary(r => (r.ExamScheduleId, r.CollegeId), r => (r.Appeared, r.Passed));

        var rows = new List<ResultSummaryRowDto>();
        foreach (var (scheduleId, collegeId) in keys)
        {
            if (!byScheduleId.TryGetValue(scheduleId, out var s)) continue;

            var college = colleges.GetValueOrDefault(collegeId);
            var appeared = recordsByKey.TryGetValue((scheduleId, collegeId), out var counts) ? counts.Appeared : 0;
            var passed = counts.Passed;

            rows.Add(new ResultSummaryRowDto
            {
                ExamScheduleId = s.Id,
                ExamScheduleName = s.Name,
                AcademicYearName = s.AcademicYearName,
                LevelName = s.LevelName,
                FacultyName = s.FacultyName,
                ProgramName = s.ProgramName,
                SemesterName = s.SemesterName,
                SemesterNumber = s.SemesterNumber,
                ExamTypeName = s.ExamTypeName,
                CollegeId = collegeId,
                CollegeCode = college.Code ?? "",
                CollegeName = college.Name ?? $"College {collegeId}",
                Forms = formsByKey.GetValueOrDefault((scheduleId, collegeId)),
                Appeared = appeared,
                Passed = passed,
                Failed = appeared - passed
            });
        }

        return new ResultSummaryReportDto
        {
            Filter = filter,
            Rows = rows
                .OrderByDescending(r => r.AcademicYearName)
                .ThenBy(r => r.LevelName)
                .ThenBy(r => r.FacultyName)
                .ThenBy(r => r.ProgramName)
                .ThenBy(r => r.SemesterNumber)
                .ThenBy(r => r.ExamTypeName)
                .ThenBy(r => r.CollegeName)
                .ToList()
        };
    }

    private static IQueryable<ExamSchedule> ApplyScheduleFilters(IQueryable<ExamSchedule> query, ResultSummaryFilterDto filter)
    {
        if (filter.AcademicYearId.HasValue)
            query = query.Where(s => s.SemesterInstance != null && s.SemesterInstance.AcademicYearId == filter.AcademicYearId.Value);
        if (filter.LevelId.HasValue)
            query = query.Where(s => (s.LevelId ?? (s.Program != null ? s.Program.LevelId : 0)) == filter.LevelId.Value);
        if (filter.FacultyId.HasValue)
            query = query.Where(s => s.Program != null && s.Program.FacultyId == filter.FacultyId.Value);
        if (filter.ProgramId.HasValue)
            query = query.Where(s => s.ProgramId == filter.ProgramId.Value);
        if (filter.ExamTypeId.HasValue)
            query = query.Where(s => s.ExamTypeId == filter.ExamTypeId.Value);
        if (filter.SemesterId.HasValue)
            query = query.Where(s => s.SemesterInstance != null && s.SemesterInstance.SemesterId == filter.SemesterId.Value);
        return query;
    }

    /// <summary>The same schedule filters applied through a row's schedule navigation, so no id list is sent to the database.</summary>
    private static IQueryable<T> ApplyScheduleFilters<T>(IQueryable<T> query, ResultSummaryFilterDto filter, System.Linq.Expressions.Expression<Func<T, ExamSchedule>> schedule)
    {
        // EF translates a Where over the navigation as a join; the predicate below is the
        // filter set rebuilt against the navigation expression.
        var parameter = schedule.Parameters[0];
        System.Linq.Expressions.Expression? body = null;

        void And(System.Linq.Expressions.Expression<Func<ExamSchedule, bool>> predicate)
        {
            var replaced = new ReplaceParameterVisitor(predicate.Parameters[0], schedule.Body).Visit(predicate.Body)!;
            body = body == null ? replaced : System.Linq.Expressions.Expression.AndAlso(body, replaced);
        }

        if (filter.AcademicYearId.HasValue) { var v = filter.AcademicYearId.Value; And(s => s.SemesterInstance != null && s.SemesterInstance.AcademicYearId == v); }
        if (filter.LevelId.HasValue) { var v = filter.LevelId.Value; And(s => (s.LevelId ?? (s.Program != null ? s.Program.LevelId : 0)) == v); }
        if (filter.FacultyId.HasValue) { var v = filter.FacultyId.Value; And(s => s.Program != null && s.Program.FacultyId == v); }
        if (filter.ProgramId.HasValue) { var v = filter.ProgramId.Value; And(s => s.ProgramId == v); }
        if (filter.ExamTypeId.HasValue) { var v = filter.ExamTypeId.Value; And(s => s.ExamTypeId == v); }
        if (filter.SemesterId.HasValue) { var v = filter.SemesterId.Value; And(s => s.SemesterInstance != null && s.SemesterInstance.SemesterId == v); }

        if (body == null) return query;
        return query.Where(System.Linq.Expressions.Expression.Lambda<Func<T, bool>>(body, parameter));
    }

    private sealed class ReplaceParameterVisitor(System.Linq.Expressions.ParameterExpression from, System.Linq.Expressions.Expression to)
        : System.Linq.Expressions.ExpressionVisitor
    {
        protected override System.Linq.Expressions.Expression VisitParameter(System.Linq.Expressions.ParameterExpression node) =>
            node == from ? to : base.VisitParameter(node);
    }

    private sealed record ScheduleDescriptor(
        int Id,
        string Name,
        string AcademicYearName,
        string LevelName,
        string FacultyName,
        string ProgramName,
        string SemesterName,
        int SemesterNumber,
        string ExamTypeName);
}
