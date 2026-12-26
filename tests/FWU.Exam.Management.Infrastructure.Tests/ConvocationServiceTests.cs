using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// FWUEMIS parity, Phase 7 item 3: the convocation (grace) lists. A list is built from the
/// transcripts issued in a window; each graduate gets the next grace number; a student is on one
/// list only; removed numbers are not reused; the printed values come from the transcript.
/// </summary>
public class ConvocationServiceTests
{
    private const int OtherTenantId = 2;
    private const int SchemeId = 200;

    private static ConvocationService Service(TestDb db, TestAuditLogWriter? audit = null) =>
        new(db.Context, db.Tenant, audit ?? new TestAuditLogWriter());

    /// <summary>
    /// Students 1 to 4 (4 belongs to the other office), a grading scheme with a First band, and
    /// transcripts: student 1 on 2026-01-10 and again on 2026-02-01 (the later one wins), student 2
    /// on 2026-01-20, student 3 returned on 2026-01-25, student 4 (other office) on 2026-01-30, a
    /// cancelled one for student 2 on 2026-01-05 and a provisional for student 1 on 2026-01-12.
    /// </summary>
    private static TestDb Seed(Action<AppDbContext>? extra = null) =>
        new(TestTenantContext.Standard(), ctx =>
        {
            TestData.SeedBase(ctx);
            TestData.SeedCollegeForStandardTenant(ctx);
            ctx.Tenants.Add(new Tenant
            {
                Id = OtherTenantId, Name = "Engineering Office", OfficeCode = "EEO", ContactNumber = "000",
                Address = "Mahendranagar", Email = "e@e.com", TenantType = TenantType.Standard, IsActive = true
            });

            ctx.GradingSchemes.Add(MarksEntryTestSeed.Scheme(SchemeId, "S"));
            ctx.DivisionRules.Add(new DivisionRule { GradingSchemeId = SchemeId, Name = "First", NameNepali = "प्रथम", MinCgpa = 3.00m, MaxCgpa = 4.00m, DisplayOrder = 1 });

            for (var i = 1; i <= 3; i++)
            {
                var s = TestData.StudentRegistration(i, $"s{i}@test.com");
                s.FirstName = $"Student{i}";
                s.NepaliName = $"विद्यार्थी {i}";
                ctx.StudentRegistrations.Add(s);
            }
            var other = TestData.StudentRegistration(4, "s4@test.com", TestData.ProgramIdOther);
            other.TenantId = OtherTenantId;
            other.FirstName = "Engineer";
            ctx.StudentRegistrations.Add(other);

            ctx.IssuedDocuments.AddRange(
                Transcript(1, 1, new DateTime(2026, 1, 10), 3.20m, "First", "2025"),
                Transcript(2, 1, new DateTime(2026, 2, 1), 3.40m, "First", "2026"),
                Transcript(3, 2, new DateTime(2026, 1, 20), 2.80m, "Second", "2025"),
                Transcript(4, 3, new DateTime(2026, 1, 25), 3.10m, "First", "2025", returned: true),
                Transcript(5, 4, new DateTime(2026, 1, 30), 3.90m, "Distinction", "2025", programId: TestData.ProgramIdOther),
                Transcript(6, 2, new DateTime(2026, 1, 5), 2.80m, "Second", "2025", active: false),
                Transcript(7, 1, new DateTime(2026, 1, 12), 3.20m, "First", "2025", type: IssuedDocumentType.Provisional));

            extra?.Invoke(ctx);
        });

    private static IssuedDocument Transcript(int issueNumber, int studentId, DateTime issued, decimal cgpa, string division, string year,
        bool returned = false, bool active = true, IssuedDocumentType type = IssuedDocumentType.Transcript, int programId = TestData.ProgramId) => new()
    {
        TenantId = TestData.TenantId,
        DocumentType = type,
        IssueNumber = issueNumber,
        StudentRegistrationId = studentId,
        ProgramId = programId,
        CompletionYear = year,
        Cgpa = cgpa,
        Division = division,
        IssuedDate = issued,
        IsPrinted = true,
        PrintedDate = issued,
        IsReturned = returned,
        IsActive = active,
        IssuedByUsername = "office"
    };

    private static async Task<int> CreateNinthAsync(ConvocationService service)
    {
        var result = await service.CreateAsync(new ConvocationEditDto { Number = 9, Name = "Ninth Convocation", ConvocationDate = new DateTime(2026, 6, 26) }, "admin");
        Assert.True(result.Success, result.Message);
        return result.ConvocationId!.Value;
    }

    [Fact]
    public async Task Create_sets_the_office_and_refuses_a_duplicate_number()
    {
        using var db = Seed();
        var service = Service(db);

        var id = await CreateNinthAsync(service);
        var convocation = await db.Context.Convocations.SingleAsync(c => c.Id == id);
        Assert.Equal(TestData.TenantId, convocation.TenantId);
        Assert.Equal(9, convocation.Number);

        var duplicate = await service.CreateAsync(new ConvocationEditDto { Number = 9, Name = "Again" }, "admin");
        Assert.False(duplicate.Success);
        Assert.Contains("already exists", duplicate.Message);

        Assert.Equal(10, await service.GetNextNumberAsync());
    }

    [Fact]
    public async Task Build_adds_one_graduate_per_student_from_live_transcripts_in_the_window_with_running_grace_numbers()
    {
        using var db = Seed();
        var audit = new TestAuditLogWriter();
        var service = Service(db, audit);
        var id = await CreateNinthAsync(service);

        var preview = await service.PreviewBuildAsync(id, new DateTime(2026, 1, 1), new DateTime(2026, 2, 28));
        Assert.NotNull(preview);
        Assert.Equal(4, preview!.TranscriptsInWindow);   // 1, 2, 3, 5 (4 returned, 6 cancelled, 7 provisional)
        Assert.Equal(1, preview.Superseded);             // student 1's January transcript
        Assert.Equal(0, preview.AlreadyListed);
        Assert.Equal(3, preview.Candidates);
        Assert.Equal(1, preview.NextGraceNumber);

        var result = await service.BuildAsync(id, new DateTime(2026, 1, 1), new DateTime(2026, 2, 28), "admin");
        Assert.True(result.Success, result.Message);
        Assert.Equal(3, result.Added);

        var graduates = await service.AllGraduatesAsync(id);
        Assert.Equal(new[] { 1, 2, 3 }, graduates.Select(g => g.GraceNumber).ToArray());
        // Issue order: student 2 (20 Jan), student 4 (30 Jan), student 1 (1 Feb, the later transcript).
        Assert.Equal(new[] { 2, 4, 1 }, graduates.Select(g => g.StudentRegistrationId).ToArray());
        Assert.Equal("3/9", graduates[2].GraceNumberText);

        var first = graduates[2];
        Assert.Equal(2, first.IssuedDocumentId);
        Assert.Equal(3.40m, first.Cgpa);
        Assert.Equal("First", first.Division);
        Assert.Equal("प्रथम", first.DivisionNepali);   // from the division bands
        Assert.Equal("2026", first.PassYear);
        Assert.Equal("REG1", first.RegistrationNumber);
        Assert.Equal("Student1 Student", first.StudentName);
        Assert.Equal("विद्यार्थी 1", first.StudentNameNepali);

        // The other office's student is on the list with their name, and the row belongs to this office.
        var engineer = graduates[1];
        Assert.Equal("Engineer Student", engineer.StudentName);
        Assert.Equal(TestData.ProgramIdOther, engineer.ProgramId);
        Assert.All(await db.Context.ConvocationGraduates.ToListAsync(), g => Assert.Equal(TestData.TenantId, g.TenantId));

        var row = await service.GetAsync(id);
        Assert.Equal(new DateTime(2026, 1, 1), row!.TranscriptsFrom);
        Assert.Equal(new DateTime(2026, 2, 28), row.TranscriptsTo);
        Assert.Equal(3, row.GraduateCount);
        Assert.Equal(4, row.NextGraceNumber);

        Assert.Contains(audit.Entries, e => e.ActivityType == ActivityTypes.ConvocationListBuilt);
    }

    [Fact]
    public async Task Build_again_adds_nothing_and_a_listed_student_is_skipped_by_a_later_convocation()
    {
        using var db = Seed();
        var service = Service(db);
        var ninth = await CreateNinthAsync(service);
        await service.BuildAsync(ninth, new DateTime(2026, 1, 1), new DateTime(2026, 2, 28), "admin");

        var again = await service.BuildAsync(ninth, new DateTime(2026, 1, 1), new DateTime(2026, 2, 28), "admin");
        Assert.True(again.Success);
        Assert.Equal(0, again.Added);
        Assert.Equal(3, await db.Context.ConvocationGraduates.CountAsync());

        var tenth = await service.CreateAsync(new ConvocationEditDto { Number = 10, Name = "Tenth Convocation" }, "admin");
        var preview = await service.PreviewBuildAsync(tenth.ConvocationId!.Value, new DateTime(2026, 1, 1), new DateTime(2026, 2, 28));
        Assert.Equal(4, preview!.AlreadyListed);
        Assert.Equal(0, preview.Candidates);
    }

    [Fact]
    public async Task A_second_degree_gets_its_own_entry_but_the_same_program_does_not()
    {
        using var db = Seed(ctx =>
        {
            // Student 2 later completes the other program: a transcript of it, and a second transcript of the first program.
            ctx.IssuedDocuments.Add(Transcript(8, 2, new DateTime(2026, 5, 10), 3.60m, "First", "2026", programId: TestData.ProgramIdOther));
            ctx.IssuedDocuments.Add(Transcript(9, 2, new DateTime(2026, 5, 11), 2.80m, "Second", "2025"));
        });
        var service = Service(db);
        var ninth = await CreateNinthAsync(service);
        await service.BuildAsync(ninth, new DateTime(2026, 1, 1), new DateTime(2026, 2, 28), "admin");

        var tenth = (await service.CreateAsync(new ConvocationEditDto { Number = 10, Name = "Tenth Convocation" }, "admin")).ConvocationId!.Value;
        var preview = await service.PreviewBuildAsync(tenth, new DateTime(2026, 5, 1), new DateTime(2026, 5, 31));
        Assert.Equal(2, preview!.TranscriptsInWindow);
        Assert.Equal(1, preview.AlreadyListed);   // the first program again
        Assert.Equal(1, preview.Candidates);      // the other program

        var built = await service.BuildAsync(tenth, new DateTime(2026, 5, 1), new DateTime(2026, 5, 31), "admin");
        Assert.Equal(1, built.Added);
        var entry = (await service.AllGraduatesAsync(tenth)).Single();
        Assert.Equal(2, entry.StudentRegistrationId);
        Assert.Equal(TestData.ProgramIdOther, entry.ProgramId);
        Assert.Equal(8, entry.IssuedDocumentId);

        var sameProgram = await service.AddGraduateAsync(tenth, 9, "admin");
        Assert.False(sameProgram.Success);
        Assert.Contains("for this program", sameProgram.Message);
    }

    [Fact]
    public async Task Window_edges_count_the_whole_day()
    {
        using var db = Seed();
        var service = Service(db);
        var id = await CreateNinthAsync(service);

        // Student 2's transcript was issued on 20 January; a window ending that day includes it.
        var result = await service.BuildAsync(id, new DateTime(2026, 1, 20), new DateTime(2026, 1, 20), "admin");
        Assert.Equal(1, result.Added);
        Assert.Equal(2, (await service.AllGraduatesAsync(id)).Single().StudentRegistrationId);
    }

    [Fact]
    public async Task AddGraduate_takes_a_live_transcript_once_and_refuses_the_rest()
    {
        using var db = Seed();
        var service = Service(db);
        var id = await CreateNinthAsync(service);

        var added = await service.AddGraduateAsync(id, 3, "admin");
        Assert.True(added.Success, added.Message);
        Assert.Equal("1/9", (await service.AllGraduatesAsync(id)).Single().GraceNumberText);

        var twice = await service.AddGraduateAsync(id, 3, "admin");
        Assert.False(twice.Success);
        Assert.Contains("already on a convocation list", twice.Message);

        var provisional = await service.AddGraduateAsync(id, 7, "admin");
        Assert.False(provisional.Success);
        Assert.Contains("Only a transcript", provisional.Message);

        var returned = await service.AddGraduateAsync(id, 4, "admin");
        Assert.False(returned.Success);
        Assert.Contains("returned", returned.Message);

        var cancelled = await service.AddGraduateAsync(id, 6, "admin");
        Assert.False(cancelled.Success);
        Assert.Contains("cancelled", cancelled.Message);

        var unknown = await service.AddGraduateAsync(id, 999, "admin");
        Assert.False(unknown.Success);
    }

    [Fact]
    public async Task Removing_a_graduate_keeps_the_grace_number_out_of_use()
    {
        using var db = Seed();
        var audit = new TestAuditLogWriter();
        var service = Service(db, audit);
        var id = await CreateNinthAsync(service);
        await service.BuildAsync(id, new DateTime(2026, 1, 1), new DateTime(2026, 2, 28), "admin");

        var graduates = await service.AllGraduatesAsync(id);
        var removed = await service.RemoveGraduateAsync(graduates[2].Id, "admin");   // 3/9
        Assert.True(removed.Success);
        Assert.Equal(2, await db.Context.ConvocationGraduates.CountAsync());

        // Student 1 can be listed again, and gets 4/9, not 3/9.
        var readded = await service.AddGraduateAsync(id, 2, "admin");
        Assert.True(readded.Success, readded.Message);
        var numbers = (await service.AllGraduatesAsync(id)).Select(g => g.GraceNumber).ToArray();
        Assert.Equal(new[] { 1, 2, 4 }, numbers);
        Assert.Equal(4, (await db.Context.Convocations.SingleAsync(c => c.Id == id)).LastGraceNumber);
        Assert.Equal(5, (await service.GetAsync(id))!.NextGraceNumber);

        Assert.Contains(audit.Entries, e => e.ActivityType == ActivityTypes.ConvocationGraduateRemoved && e.Severity == AuditSeverity.Warning);
    }

    [Fact]
    public async Task Inactive_convocation_takes_no_graduates_and_number_is_fixed_once_listed()
    {
        using var db = Seed();
        var service = Service(db);
        var id = await CreateNinthAsync(service);
        await service.AddGraduateAsync(id, 3, "admin");

        var renumber = await service.UpdateAsync(new ConvocationEditDto { Id = id, Number = 11, Name = "Ninth Convocation", IsActive = true }, "admin");
        Assert.False(renumber.Success);
        Assert.Contains("cannot change", renumber.Message);

        var deactivate = await service.UpdateAsync(new ConvocationEditDto { Id = id, Number = 9, Name = "Ninth Convocation (closed)", IsActive = false }, "admin");
        Assert.True(deactivate.Success, deactivate.Message);

        var build = await service.BuildAsync(id, new DateTime(2026, 1, 1), new DateTime(2026, 2, 28), "admin");
        Assert.False(build.Success);
        Assert.Contains("inactive", build.Message);

        Assert.Empty(await service.ListAsync());
        Assert.Single(await service.ListAsync(includeInactive: true));
    }

    [Fact]
    public async Task Search_filters_by_name_registration_program_and_grace_number()
    {
        using var db = Seed();
        var service = Service(db);
        var id = await CreateNinthAsync(service);
        await service.BuildAsync(id, new DateTime(2026, 1, 1), new DateTime(2026, 2, 28), "admin");

        var (byName, total) = await service.SearchGraduatesAsync(new ConvocationGraduateSearchDto { ConvocationId = id, Search = "Engineer" });
        Assert.Equal(1, total);
        Assert.Equal(4, byName.Single().StudentRegistrationId);

        var (byReg, _) = await service.SearchGraduatesAsync(new ConvocationGraduateSearchDto { ConvocationId = id, Search = "REG2" });
        Assert.Equal(2, byReg.Single().StudentRegistrationId);

        var (byGrace, _) = await service.SearchGraduatesAsync(new ConvocationGraduateSearchDto { ConvocationId = id, Search = "3" });
        Assert.Equal(3, byGrace.Single().GraceNumber);

        var (byProgram, programTotal) = await service.SearchGraduatesAsync(new ConvocationGraduateSearchDto { ConvocationId = id, ProgramId = TestData.ProgramId });
        Assert.Equal(2, programTotal);
        Assert.All(byProgram, g => Assert.Equal(TestData.ProgramId, g.ProgramId));

        var programs = await service.ProgramsOnListAsync(id);
        Assert.Equal(2, programs.Count);
    }

    [Fact]
    public async Task Another_office_does_not_see_the_list()
    {
        using var db = Seed();
        var service = Service(db);
        var id = await CreateNinthAsync(service);
        await service.BuildAsync(id, new DateTime(2026, 1, 1), new DateTime(2026, 2, 28), "admin");

        db.Tenant.SetTenant(OtherTenantId, "EEO", TenantType.Standard);
        Assert.Empty(await service.ListAsync());
        Assert.Null(await service.GetAsync(id));
        Assert.Empty(await service.AllGraduatesAsync(id));
    }
}
