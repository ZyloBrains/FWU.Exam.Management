using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Semesters;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

public class AcademicYearService(AppDbContext context, ITenantContext tenantContext) : IAcademicYearService
{
    public async Task<(List<AcademicYear> Items, int TotalCount)> GetAllAcademicYearsAsync(int page, int pageSize, string? search)
    {
        var query = context.AcademicYears.AsNoTracking();
        if (!string.IsNullOrEmpty(search))
        {
            query = query.Where(a => a.AcademicYearName.Contains(search) ||
                                     a.AcademicYearCode.ToString().Contains(search) ||
                                     a.AcademicYearNameNepali.Contains(search) ||
                                     (a.AcademicYearCodeNepali ?? "").Contains(search) ||
                                     (a.Remark ?? "").Contains(search));
        }
        var totalCount = await query.CountAsync();
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();


        return (items, totalCount);
    }

    public async Task<AcademicYear?> GetAcademicYearByIdAsync(int id)
    {
        return await context.AcademicYears
            .AsNoTracking()
            .FirstOrDefaultAsync(ay => ay.Id == id);
    }

    public async Task CreateAcademicYearAsync(AcademicYear academicYear)
    {
        context.AcademicYears.Add(academicYear);
        await context.SaveChangesAsync();

        var tenantId = academicYear.TenantId > 0 ? academicYear.TenantId : tenantContext.TenantId;
        await SemesterInstanceGenerator.AddMissingAsync(context, tenantId, academicYear.Id);
    }

    public async Task UpdateAcademicYearAsync(AcademicYear academicYear)
    {
        context.AcademicYears.Update(academicYear);
        await context.SaveChangesAsync();

        // Dates given only now (or a college linked since) leave semesters to add. The posted
        // year carries no tenant, so read the stored one.
        var tenantId = await context.AcademicYears
            .Where(a => a.Id == academicYear.Id)
            .Select(a => a.TenantId)
            .FirstOrDefaultAsync();
        await SemesterInstanceGenerator.AddMissingAsync(context, tenantId, academicYear.Id);
    }

    public async Task DeleteAcademicYearAsync(int id)
    {
        var academicYear = await context.AcademicYears.FindAsync(id);
        if (academicYear != null)
        {
            context.AcademicYears.Remove(academicYear);
            await context.SaveChangesAsync();
        }
    }

    public async Task<bool> AcademicYearExistsAsync(int id)
    {
        return await context.AcademicYears.AnyAsync(ay => ay.Id == id);
    }
}
