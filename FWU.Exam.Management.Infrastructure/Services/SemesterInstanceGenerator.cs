using FWU.Exam.Management.Domain.Entities.Semesters;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// Semester instances (a program's semester in one academic year) are what exam schedules
/// and enrollments hang on. They used to be made only when an academic year was created, and
/// only for faculties already linked to the tenant through a college, so a year created before
/// the office's first college link, or saved without dates, stayed empty with no way back but
/// deleting it. This adds the missing ones whenever a year or a link changes. It never changes
/// or removes an instance that exists: enrollments and schedules may already point at it.
/// </summary>
public static class SemesterInstanceGenerator
{
    /// <summary>
    /// Adds the semester instances missing for the tenant's academic years (only
    /// <paramref name="academicYearId"/> when given) that have both dates, for every active
    /// program semester of the faculties linked to the tenant through a college. A year is split
    /// into equal parts, one per semester of the program, as at creation. Returns how many were added.
    /// </summary>
    public static async Task<int> AddMissingAsync(
        AppDbContext context, int tenantId, int? academicYearId = null, CancellationToken cancellationToken = default)
    {
        if (tenantId <= 0)
            return 0;

        var years = await context.AcademicYears
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.StartDate != null && a.EndDate != null
                && (academicYearId == null || a.Id == academicYearId))
            .ToListAsync(cancellationToken);
        if (years.Count == 0)
            return 0;

        var facultyIds = await context.CollegeFaculties
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(cf => cf.TenantId == tenantId)
            .Select(cf => cf.FacultyId)
            .Distinct()
            .ToListAsync(cancellationToken);
        if (facultyIds.Count == 0)
            return 0;

        var programSemesters = await context.ProgramSemesters
            .AsNoTracking()
            .Where(ps => ps.IsActive
                && ps.Program != null
                && ps.Program.FacultyId.HasValue
                && facultyIds.Contains(ps.Program.FacultyId.Value))
            .Include(ps => ps.Semester)
            .ToListAsync(cancellationToken);
        if (programSemesters.Count == 0)
            return 0;

        var yearIds = years.Select(y => y.Id).ToList();
        var existing = (await context.SemesterInstances
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(si => yearIds.Contains(si.AcademicYearId))
                .Select(si => new { si.AcademicYearId, si.ProgramId, si.SemesterId })
                .ToListAsync(cancellationToken))
            .Select(k => (k.AcademicYearId, k.ProgramId, k.SemesterId))
            .ToHashSet();

        var added = new List<SemesterInstance>();
        foreach (var year in years)
        {
            var yearStart = year.StartDate!.Value;
            var yearEnd = year.EndDate!.Value;

            foreach (var program in programSemesters.GroupBy(ps => ps.ProgramId))
            {
                var semesters = program
                    .Where(ps => ps.Semester != null)
                    .OrderBy(ps => ps.Semester!.Number)
                    .ToList();
                if (semesters.Count == 0)
                    continue;

                var daysPerSemester = (yearEnd - yearStart).TotalDays / semesters.Count;
                for (var i = 0; i < semesters.Count; i++)
                {
                    var key = (year.Id, program.Key, semesters[i].SemesterId);
                    if (!existing.Add(key))
                        continue;

                    added.Add(new SemesterInstance
                    {
                        TenantId = tenantId,
                        SemesterId = semesters[i].SemesterId,
                        AcademicYearId = year.Id,
                        ProgramId = program.Key,
                        StartDate = yearStart.AddDays(i * daysPerSemester),
                        EndDate = i == semesters.Count - 1
                            ? yearEnd
                            : yearStart.AddDays((i + 1) * daysPerSemester).AddDays(-1)
                    });
                }
            }
        }

        if (added.Count == 0)
            return 0;

        context.SemesterInstances.AddRange(added);
        await context.SaveChangesAsync(cancellationToken);
        return added.Count;
    }
}
