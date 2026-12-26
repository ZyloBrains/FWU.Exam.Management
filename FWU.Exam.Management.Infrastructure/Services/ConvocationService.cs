using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

/// <summary>
/// The convocation (grace) lists (FWUEMIS GraceList and prGraceList). A list is built from the
/// office's certificate register: every active, not returned transcript issued in a date window
/// whose student is on no list yet becomes a graduate with the next grace number, carrying the
/// registration number, CGPA, division and completion year the transcript printed. Graduates keep
/// those values as printed, as the register does. Convocations and graduates are tenant-scoped to
/// the office that runs the ceremony; students are read without the tenant filter, because the
/// list may hold graduates of the other office (402 of the 7,846 FWUEMIS graduates were
/// Engineering students on the Controller Office's lists).
/// </summary>
public class ConvocationService(
    AppDbContext context,
    ITenantContext tenantContext,
    IAuditLogWriter auditLogWriter) : IConvocationService
{
    private const int SampleSize = 10;

    // ------------------------------------------------------------------
    // Convocations
    // ------------------------------------------------------------------

    public async Task<List<ConvocationRowDto>> ListAsync(bool includeInactive = false)
    {
        var query = context.Convocations.AsNoTracking();
        if (!includeInactive) query = query.Where(c => c.IsActive);

        var rows = await query
            .OrderByDescending(c => c.Number)
            .Select(c => new
            {
                Convocation = c,
                GraduateCount = c.Graduates.Count(),
                WithoutTranscript = c.Graduates.Count(g => g.IssuedDocumentId == null),
                MaxGrace = c.Graduates.Max(g => (int?)g.GraceNumber) ?? 0
            })
            .ToListAsync();

        return rows.Select(r => ToRow(r.Convocation, r.GraduateCount, r.WithoutTranscript, Math.Max(r.MaxGrace, r.Convocation.LastGraceNumber) + 1)).ToList();
    }

    public async Task<ConvocationRowDto?> GetAsync(int convocationId)
    {
        var row = await context.Convocations.AsNoTracking()
            .Where(c => c.Id == convocationId)
            .Select(c => new
            {
                Convocation = c,
                GraduateCount = c.Graduates.Count(),
                WithoutTranscript = c.Graduates.Count(g => g.IssuedDocumentId == null),
                MaxGrace = c.Graduates.Max(g => (int?)g.GraceNumber) ?? 0
            })
            .FirstOrDefaultAsync();

        return row == null ? null : ToRow(row.Convocation, row.GraduateCount, row.WithoutTranscript, Math.Max(row.MaxGrace, row.Convocation.LastGraceNumber) + 1);
    }

    public async Task<int> GetNextNumberAsync()
    {
        var max = await context.Convocations.AsNoTracking().MaxAsync(c => (int?)c.Number) ?? 0;
        return max + 1;
    }

    public async Task<ConvocationActionResultDto> CreateAsync(ConvocationEditDto dto, string createdBy)
    {
        var validation = Validate(dto);
        if (validation != null) return Fail(validation);

        if (await context.Convocations.AnyAsync(c => c.Number == dto.Number))
            return Fail($"Convocation no. {dto.Number} already exists.");

        var convocation = new Convocation
        {
            TenantId = tenantContext.TenantId,
            Number = dto.Number,
            Name = dto.Name.Trim(),
            ConvocationDate = dto.ConvocationDate?.Date,
            ConvocationDateBs = Trim(dto.ConvocationDateBs, 20),
            TranscriptsFrom = dto.TranscriptsFrom?.Date,
            TranscriptsTo = dto.TranscriptsTo?.Date,
            Remarks = Trim(dto.Remarks, 310),
            IsActive = dto.IsActive,
            CreatedDate = DateTime.UtcNow,
            CreatedByUsername = Trim(createdBy, 100)
        };

        context.Convocations.Add(convocation);
        await context.SaveChangesAsync();

        await auditLogWriter.LogAsync(ActivityTypes.ConvocationCreated,
            $"Convocation no. {convocation.Number} ({convocation.Name}) created",
            new { convocation.Id, convocation.Number, convocation.Name, convocation.ConvocationDate },
            entityName: nameof(Convocation), entityId: convocation.Id.ToString(), actorUserId: createdBy);

        return new ConvocationActionResultDto { Success = true, ConvocationId = convocation.Id, Message = $"Convocation no. {convocation.Number} created." };
    }

    public async Task<ConvocationActionResultDto> UpdateAsync(ConvocationEditDto dto, string updatedBy)
    {
        var validation = Validate(dto);
        if (validation != null) return Fail(validation);

        var convocation = await context.Convocations.FirstOrDefaultAsync(c => c.Id == dto.Id);
        if (convocation == null) return Fail("The convocation was not found.");

        if (await context.Convocations.AnyAsync(c => c.Number == dto.Number && c.Id != dto.Id))
            return Fail($"Convocation no. {dto.Number} already exists.");

        // The number is printed on every grace number of the list, so it is fixed once graduates exist.
        if (convocation.Number != dto.Number && await context.ConvocationGraduates.AnyAsync(g => g.ConvocationId == convocation.Id))
            return Fail("The convocation number cannot change once the list has graduates: it is part of every grace number.");

        convocation.Number = dto.Number;
        convocation.Name = dto.Name.Trim();
        convocation.ConvocationDate = dto.ConvocationDate?.Date;
        convocation.ConvocationDateBs = Trim(dto.ConvocationDateBs, 20);
        convocation.TranscriptsFrom = dto.TranscriptsFrom?.Date;
        convocation.TranscriptsTo = dto.TranscriptsTo?.Date;
        convocation.Remarks = Trim(dto.Remarks, 310);
        convocation.IsActive = dto.IsActive;
        await context.SaveChangesAsync();

        await auditLogWriter.LogAsync(ActivityTypes.ConvocationUpdated,
            $"Convocation no. {convocation.Number} ({convocation.Name}) updated",
            new { convocation.Id, convocation.Number, convocation.Name, convocation.ConvocationDate, convocation.IsActive },
            entityName: nameof(Convocation), entityId: convocation.Id.ToString(), actorUserId: updatedBy);

        return new ConvocationActionResultDto { Success = true, ConvocationId = convocation.Id, Message = "Convocation saved." };
    }

    private static string? Validate(ConvocationEditDto dto)
    {
        if (dto.Number < 1) return "The convocation number must be 1 or more.";
        if (string.IsNullOrWhiteSpace(dto.Name)) return "Give the convocation a name.";
        if (dto.Name.Trim().Length > 100) return "The name is too long (100 characters at most).";
        if (dto.TranscriptsFrom.HasValue && dto.TranscriptsTo.HasValue && dto.TranscriptsTo.Value.Date < dto.TranscriptsFrom.Value.Date)
            return "The transcript window ends before it starts.";
        return null;
    }

    // ------------------------------------------------------------------
    // Graduates
    // ------------------------------------------------------------------

    public async Task<(List<ConvocationGraduateRowDto> Items, int TotalCount)> SearchGraduatesAsync(ConvocationGraduateSearchDto filter)
    {
        var page = filter.Page < 1 ? 1 : filter.Page;
        var pageSize = filter.PageSize is < 1 or > 500 ? 50 : filter.PageSize;

        var query = GraduateQuery().Where(x => x.Graduate.ConvocationId == filter.ConvocationId);

        if (filter.ProgramId.HasValue)
            query = query.Where(x => x.Graduate.ProgramId == filter.ProgramId.Value);

        var search = filter.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            var isNumber = int.TryParse(search, out var grace);
            query = query.Where(x =>
                (x.Graduate.RegistrationNumber != null && x.Graduate.RegistrationNumber.Contains(search))
                || x.Graduate.StudentName.Contains(search)
                || (x.Graduate.PassSymbolNumber != null && x.Graduate.PassSymbolNumber.Contains(search))
                || (isNumber && x.Graduate.GraceNumber == grace));
        }

        var total = await query.CountAsync();
        var rows = await query
            .OrderBy(x => x.Graduate.GraceNumber)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (rows.Select(x => ToRow(x.Graduate, x.ConvocationNumber, x.ProgramName, x.TranscriptIssueNumber)).ToList(), total);
    }

    public async Task<List<ConvocationGraduateRowDto>> AllGraduatesAsync(int convocationId)
    {
        var rows = await GraduateQuery()
            .Where(x => x.Graduate.ConvocationId == convocationId)
            .OrderBy(x => x.Graduate.GraceNumber)
            .ToListAsync();

        return rows.Select(x => ToRow(x.Graduate, x.ConvocationNumber, x.ProgramName, x.TranscriptIssueNumber)).ToList();
    }

    public async Task<List<KeyValuePair<int, string>>> ProgramsOnListAsync(int convocationId)
    {
        var rows = await (from g in context.ConvocationGraduates.AsNoTracking()
                          join p in context.Programs.AsNoTracking() on g.ProgramId equals p.Id
                          where g.ConvocationId == convocationId
                          select new { p.Id, p.ProgramName })
            .Distinct()
            .OrderBy(p => p.ProgramName)
            .ToListAsync();
        return rows.Select(p => new KeyValuePair<int, string>(p.Id, p.ProgramName)).ToList();
    }

    private IQueryable<GraduateRow> GraduateQuery() =>
        from g in context.ConvocationGraduates.AsNoTracking()
        join c in context.Convocations.AsNoTracking() on g.ConvocationId equals c.Id
        join p in context.Programs.AsNoTracking() on g.ProgramId equals p.Id into programs
        from p in programs.DefaultIfEmpty()
        join d in context.IssuedDocuments.AsNoTracking() on g.IssuedDocumentId equals d.Id into documents
        from d in documents.DefaultIfEmpty()
        select new GraduateRow
        {
            Graduate = g,
            ConvocationNumber = c.Number,
            ProgramName = p != null ? p.ProgramName : null,
            TranscriptIssueNumber = d != null ? (int?)d.IssueNumber : null
        };

    /// <summary>A graduate with the joined columns the row needs; a class with setters so EF can project into it.</summary>
    private sealed class GraduateRow
    {
        public ConvocationGraduate Graduate { get; set; } = null!;
        public int ConvocationNumber { get; set; }
        public string? ProgramName { get; set; }
        public int? TranscriptIssueNumber { get; set; }
    }

    // ------------------------------------------------------------------
    // Building the list from the register
    // ------------------------------------------------------------------

    /// <summary>A transcript in the window with what the graduate row needs from the student.</summary>
    private sealed record Candidate(IssuedDocument Transcript, string? RegistrationNumber, string StudentName, string? StudentNameNepali, string? PassSymbolNumber);

    public async Task<ConvocationBuildPreviewDto?> PreviewBuildAsync(int convocationId, DateTime from, DateTime to)
    {
        var convocation = await context.Convocations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == convocationId);
        if (convocation == null) return null;

        var (candidates, inWindow, alreadyListed, superseded) = await LoadCandidatesAsync(from, to);
        var nextGrace = await NextGraceNumberAsync(convocation);

        return new ConvocationBuildPreviewDto
        {
            ConvocationId = convocationId,
            From = from.Date,
            To = to.Date,
            TranscriptsInWindow = inWindow,
            AlreadyListed = alreadyListed,
            Superseded = superseded,
            Candidates = candidates.Count,
            NextGraceNumber = nextGrace,
            Sample = candidates.Take(SampleSize)
                .Select(c => $"{c.RegistrationNumber ?? "-"}, {c.StudentName}, {c.Transcript.Program?.ProgramName ?? "-"}")
                .ToList()
        };
    }

    public async Task<ConvocationActionResultDto> BuildAsync(int convocationId, DateTime from, DateTime to, string addedBy)
    {
        if (to.Date < from.Date) return Fail("The transcript window ends before it starts.");

        var convocation = await context.Convocations.FirstOrDefaultAsync(c => c.Id == convocationId);
        if (convocation == null) return Fail("The convocation was not found.");
        if (!convocation.IsActive) return Fail("The convocation is inactive; activate it before adding graduates.");

        var (candidates, _, _, _) = await LoadCandidatesAsync(from, to);
        if (candidates.Count == 0)
            return new ConvocationActionResultDto { Success = true, ConvocationId = convocationId, Added = 0, Message = "No transcript in that window belongs to a student who is not on a convocation list yet. Nothing was added." };

        var nextGrace = await NextGraceNumberAsync(convocation);
        var divisionNepali = await DivisionNepaliLookupAsync(candidates.Select(c => c.Transcript.Division));
        var now = DateTime.UtcNow;

        foreach (var candidate in candidates)
            context.ConvocationGraduates.Add(ToGraduate(convocation, nextGrace++, candidate, divisionNepali, now, addedBy));

        convocation.LastGraceNumber = nextGrace - 1;
        convocation.TranscriptsFrom = from.Date;
        convocation.TranscriptsTo = to.Date;
        await context.SaveChangesAsync();

        await auditLogWriter.LogAsync(ActivityTypes.ConvocationListBuilt,
            $"Convocation no. {convocation.Number}: {candidates.Count} graduates added from transcripts issued {from:yyyy-MM-dd} to {to:yyyy-MM-dd}",
            new { convocation.Id, convocation.Number, From = from.Date, To = to.Date, Added = candidates.Count, FirstGrace = nextGrace - candidates.Count, LastGrace = nextGrace - 1 },
            entityName: nameof(Convocation), entityId: convocation.Id.ToString(), actorUserId: addedBy);

        return new ConvocationActionResultDto
        {
            Success = true,
            ConvocationId = convocationId,
            Added = candidates.Count,
            Message = $"{candidates.Count} graduate{(candidates.Count == 1 ? "" : "s")} added with grace numbers {nextGrace - candidates.Count}/{convocation.Number} to {nextGrace - 1}/{convocation.Number}."
        };
    }

    public async Task<ConvocationActionResultDto> AddGraduateAsync(int convocationId, int issuedDocumentId, string addedBy)
    {
        var convocation = await context.Convocations.FirstOrDefaultAsync(c => c.Id == convocationId);
        if (convocation == null) return Fail("The convocation was not found.");
        if (!convocation.IsActive) return Fail("The convocation is inactive; activate it before adding graduates.");

        var transcript = await context.IssuedDocuments.AsNoTracking()
            .Include(d => d.Program)
            .FirstOrDefaultAsync(d => d.Id == issuedDocumentId);
        if (transcript == null) return Fail("The transcript was not found in the register.");
        if (transcript.DocumentType != IssuedDocumentType.Transcript) return Fail("Only a transcript puts a student on a convocation list.");
        if (!transcript.IsActive) return Fail("That transcript is cancelled.");
        if (transcript.IsReturned) return Fail("That transcript was returned to the office.");

        var existing = await context.ConvocationGraduates.AsNoTracking()
            .Where(g => g.StudentRegistrationId == transcript.StudentRegistrationId)
            .Select(g => new { g.StudentRegistrationId, g.ProgramId })
            .ToListAsync();
        if (IsListed(existing.Select(e => (e.StudentRegistrationId, e.ProgramId)), transcript))
            return Fail("That student is already on a convocation list for this program.");

        var students = await LoadStudentsAsync([transcript.StudentRegistrationId]);
        if (!students.TryGetValue(transcript.StudentRegistrationId, out var student))
            return Fail("The transcript's student was not found.");

        var symbols = await LoadLatestSymbolsAsync([transcript.StudentRegistrationId]);
        var candidate = new Candidate(transcript, student.RegistrationNumber, student.Name, student.NameNepali, symbols.GetValueOrDefault(transcript.StudentRegistrationId));
        var divisionNepali = await DivisionNepaliLookupAsync([transcript.Division]);
        var grace = await NextGraceNumberAsync(convocation);

        var graduate = ToGraduate(convocation, grace, candidate, divisionNepali, DateTime.UtcNow, addedBy);
        context.ConvocationGraduates.Add(graduate);
        convocation.LastGraceNumber = grace;
        await context.SaveChangesAsync();

        await auditLogWriter.LogAsync(ActivityTypes.ConvocationGraduateAdded,
            $"Convocation no. {convocation.Number}: {graduate.StudentName} added as {grace}/{convocation.Number}",
            new { convocation.Id, GraduateId = graduate.Id, graduate.StudentRegistrationId, graduate.IssuedDocumentId, graduate.GraceNumber },
            entityName: nameof(ConvocationGraduate), entityId: graduate.Id.ToString(), actorUserId: addedBy);

        return new ConvocationActionResultDto { Success = true, ConvocationId = convocationId, Added = 1, Message = $"{graduate.StudentName} added as {grace}/{convocation.Number}." };
    }

    public async Task<ConvocationActionResultDto> RemoveGraduateAsync(int graduateId, string removedBy)
    {
        var graduate = await context.ConvocationGraduates.Include(g => g.Convocation).FirstOrDefaultAsync(g => g.Id == graduateId);
        if (graduate == null) return Fail("The graduate was not found on the list.");

        context.ConvocationGraduates.Remove(graduate);
        await context.SaveChangesAsync();

        var number = graduate.Convocation?.Number ?? 0;
        await auditLogWriter.LogAsync(ActivityTypes.ConvocationGraduateRemoved,
            $"Convocation no. {number}: {graduate.StudentName} ({graduate.GraceNumber}/{number}) removed from the list",
            new { graduate.ConvocationId, GraduateId = graduate.Id, graduate.StudentRegistrationId, graduate.GraceNumber, graduate.RegistrationNumber },
            severity: AuditSeverity.Warning,
            entityName: nameof(ConvocationGraduate), entityId: graduate.Id.ToString(), actorUserId: removedBy);

        return new ConvocationActionResultDto { Success = true, ConvocationId = graduate.ConvocationId, Message = $"{graduate.StudentName} removed. Grace number {graduate.GraceNumber}/{number} is not given out again." };
    }

    /// <summary>
    /// The transcripts of the window that would become graduates: active, not returned, one per
    /// student (the latest), student on no list. Also returns the counts the preview shows.
    /// </summary>
    private async Task<(List<Candidate> Candidates, int InWindow, int AlreadyListed, int Superseded)> LoadCandidatesAsync(DateTime from, DateTime to)
    {
        var start = from.Date;
        var endExclusive = to.Date.AddDays(1);

        var transcripts = await context.IssuedDocuments.AsNoTracking()
            .Include(d => d.Program)
            .Where(d => d.DocumentType == IssuedDocumentType.Transcript && d.IsActive && !d.IsReturned
                        && d.IssuedDate >= start && d.IssuedDate < endExclusive)
            .OrderBy(d => d.IssuedDate).ThenBy(d => d.Id)
            .ToListAsync();

        if (transcripts.Count == 0) return ([], 0, 0, 0);

        var studentIds = transcripts.Select(t => t.StudentRegistrationId).Distinct().ToList();
        var listed = await context.ConvocationGraduates.AsNoTracking()
            .Where(g => studentIds.Contains(g.StudentRegistrationId))
            .Select(g => new { g.StudentRegistrationId, g.ProgramId })
            .Distinct()
            .ToListAsync();

        // A student is listed once per degree: a second program (259 FWUEMIS students graduated twice) gets its own entry.
        var alreadyListed = transcripts.Count(t => IsListed(listed.Select(l => (l.StudentRegistrationId, l.ProgramId)), t));
        var remaining = transcripts.Where(t => !IsListed(listed.Select(l => (l.StudentRegistrationId, l.ProgramId)), t)).ToList();

        // One graduate per student and program: the latest transcript of the window.
        var latestPerStudent = remaining
            .GroupBy(t => (t.StudentRegistrationId, t.ProgramId))
            .Select(g => g.OrderByDescending(t => t.IssuedDate).ThenByDescending(t => t.Id).First())
            .OrderBy(t => t.IssuedDate).ThenBy(t => t.Id)
            .ToList();
        var superseded = remaining.Count - latestPerStudent.Count;

        var candidateIds = latestPerStudent.Select(t => t.StudentRegistrationId).ToList();
        var students = await LoadStudentsAsync(candidateIds);
        var symbols = await LoadLatestSymbolsAsync(candidateIds);

        var candidates = latestPerStudent
            .Where(t => students.ContainsKey(t.StudentRegistrationId))
            .Select(t =>
            {
                var s = students[t.StudentRegistrationId];
                return new Candidate(t, s.RegistrationNumber, s.Name, s.NameNepali, symbols.GetValueOrDefault(t.StudentRegistrationId));
            })
            .ToList();

        return (candidates, transcripts.Count, alreadyListed, superseded);
    }

    /// <summary>True when the student already has an entry for the transcript's program on any list; a program-less entry or transcript matches on the student alone.</summary>
    private static bool IsListed(IEnumerable<(int StudentId, int? ProgramId)> listed, IssuedDocument transcript) =>
        listed.Any(l => l.StudentId == transcript.StudentRegistrationId
                        && (l.ProgramId == null || transcript.ProgramId == null || l.ProgramId == transcript.ProgramId));

    private sealed record StudentNames(string? RegistrationNumber, string Name, string? NameNepali);

    /// <summary>Students by id without the tenant filter: a list may hold the other office's graduates.</summary>
    private async Task<Dictionary<int, StudentNames>> LoadStudentsAsync(List<int> ids)
    {
        if (ids.Count == 0) return [];
        var rows = await context.StudentRegistrations.AsNoTracking().IgnoreQueryFilters()
            .Where(s => ids.Contains(s.Id))
            .Select(s => new { s.Id, s.RegistrationNumber, s.FirstName, s.MiddleName, s.LastName, s.NepaliName })
            .ToListAsync();
        return rows.ToDictionary(s => s.Id, s => new StudentNames(s.RegistrationNumber, s.FirstName.GetFullName(s.MiddleName, s.LastName), s.NepaliName));
    }

    /// <summary>The symbol number of each student's latest exam form (FWUEMIS PassSymbolNo: the last exam sat).</summary>
    private async Task<Dictionary<int, string?>> LoadLatestSymbolsAsync(List<int> ids)
    {
        if (ids.Count == 0) return [];
        var forms = await context.ExamRegistrations.AsNoTracking().IgnoreQueryFilters()
            .Where(e => e.StudentRegistrationId != null && ids.Contains(e.StudentRegistrationId.Value) && e.IsActive)
            .Select(e => new { StudentId = e.StudentRegistrationId!.Value, e.Id, e.SymbolNumber, e.ExamRollNumber })
            .ToListAsync();
        return forms
            .GroupBy(f => f.StudentId)
            .ToDictionary(g => g.Key, g =>
            {
                var latest = g.OrderByDescending(f => f.Id).First();
                return string.IsNullOrWhiteSpace(latest.SymbolNumber) ? latest.ExamRollNumber : latest.SymbolNumber;
            });
    }

    /// <summary>Nepali names of the division bands by English name, from every scheme's bands.</summary>
    private async Task<Dictionary<string, string>> DivisionNepaliLookupAsync(IEnumerable<string?> divisions)
    {
        var names = divisions.Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d!.Trim()).Distinct().ToList();
        if (names.Count == 0) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var rules = await context.DivisionRules.AsNoTracking()
            .Where(r => names.Contains(r.Name) && r.NameNepali != null && r.NameNepali != "")
            .Select(r => new { r.Name, r.NameNepali })
            .ToListAsync();

        return rules.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().NameNepali!, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>One above the highest number ever given out: the counter on the convocation, or the list's maximum where the counter lags it (imported lists).</summary>
    private async Task<int> NextGraceNumberAsync(Convocation convocation)
    {
        var max = await context.ConvocationGraduates.Where(g => g.ConvocationId == convocation.Id).MaxAsync(g => (int?)g.GraceNumber) ?? 0;
        return Math.Max(max, convocation.LastGraceNumber) + 1;
    }

    private ConvocationGraduate ToGraduate(Convocation convocation, int graceNumber, Candidate c, Dictionary<string, string> divisionNepali, DateTime now, string addedBy)
    {
        var t = c.Transcript;
        var nepali = t.DivisionNepali;
        if (string.IsNullOrWhiteSpace(nepali) && !string.IsNullOrWhiteSpace(t.Division))
            divisionNepali.TryGetValue(t.Division.Trim(), out nepali);

        return new ConvocationGraduate
        {
            TenantId = tenantContext.TenantId,
            ConvocationId = convocation.Id,
            GraceNumber = graceNumber,
            StudentRegistrationId = t.StudentRegistrationId,
            StudentAdmissionId = t.StudentAdmissionId,
            ProgramId = t.ProgramId,
            IssuedDocumentId = t.Id,
            RegistrationNumber = Trim(c.RegistrationNumber, 50),
            StudentName = Trim(c.StudentName, 200) ?? string.Empty,
            StudentNameNepali = Trim(c.StudentNameNepali, 200),
            PassYear = Trim(t.CompletionYear, 20),
            PassSymbolNumber = Trim(c.PassSymbolNumber, 20),
            Cgpa = t.Cgpa,
            Division = Trim(t.Division, 100),
            DivisionNepali = Trim(nepali, 100),
            AddedDate = now,
            AddedByUsername = Trim(addedBy, 100)
        };
    }

    // ------------------------------------------------------------------
    // Mapping
    // ------------------------------------------------------------------

    private static ConvocationRowDto ToRow(Convocation c, int graduateCount, int withoutTranscript, int nextGrace) => new()
    {
        Id = c.Id,
        Number = c.Number,
        Name = c.Name,
        ConvocationDate = c.ConvocationDate,
        ConvocationDateBs = c.ConvocationDateBs,
        TranscriptsFrom = c.TranscriptsFrom,
        TranscriptsTo = c.TranscriptsTo,
        Remarks = c.Remarks,
        IsActive = c.IsActive,
        CreatedByUsername = c.CreatedByUsername,
        CreatedDate = c.CreatedDate,
        IsImported = c.LegacyGraceListId.HasValue,
        GraduateCount = graduateCount,
        WithoutTranscriptCount = withoutTranscript,
        NextGraceNumber = nextGrace
    };

    private static ConvocationGraduateRowDto ToRow(ConvocationGraduate g, int convocationNumber, string? programName, int? transcriptIssueNumber) => new()
    {
        Id = g.Id,
        ConvocationId = g.ConvocationId,
        ConvocationNumber = convocationNumber,
        GraceNumber = g.GraceNumber,
        StudentRegistrationId = g.StudentRegistrationId,
        StudentAdmissionId = g.StudentAdmissionId,
        RegistrationNumber = g.RegistrationNumber,
        StudentName = g.StudentName,
        StudentNameNepali = g.StudentNameNepali,
        ProgramId = g.ProgramId,
        ProgramName = programName,
        PassYear = g.PassYear,
        PassSymbolNumber = g.PassSymbolNumber,
        Cgpa = g.Cgpa,
        Division = g.Division,
        DivisionNepali = g.DivisionNepali,
        ThesisSubject = g.ThesisSubject,
        ThesisSubjectNepali = g.ThesisSubjectNepali,
        IssuedDocumentId = g.IssuedDocumentId,
        TranscriptIssueNumber = transcriptIssueNumber,
        AddedDate = g.AddedDate,
        AddedByUsername = g.AddedByUsername,
        Remarks = g.Remarks,
        IsImported = g.LegacyGraceListDetailId.HasValue
    };

    private static ConvocationActionResultDto Fail(string message) => new() { Success = false, Message = message };

    private static string? Trim(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
