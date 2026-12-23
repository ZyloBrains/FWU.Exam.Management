using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Entities.Exams;
using FWU.Exam.Management.Domain.Entities.Subjects;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Infrastructure;
using FWU.Exam.Management.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace FWU.Exam.Management.Infrastructure.Services;

public class AdmitCardService(AppDbContext context, IUserContext userContext) : IAdmitCardService
{
    // How many ids one lookup query sends to SQL Server.
    private const int LookupBatchSize = 1000;

    private readonly Dictionary<int, string?> _tenantSignatureCache = [];

    private async Task<string?> GetTenantControllerSignatureAsync(int tenantId)
    {
        if (_tenantSignatureCache.TryGetValue(tenantId, out var cached))
            return cached;

        var tenant = await context.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId);

        var signature = tenant?.ControllerSignaturePath;
        _tenantSignatureCache[tenantId] = signature;
        return signature;
    }
    public async Task<(List<AdmitCard> Items, int TotalCount)> GetAdmitCardsAsync(int page, int pageSize, string? search, string sort, string sortDir, int? examScheduleId = null)
    {
        var query = BuildQuery(search, sort, sortDir, examScheduleId).ApplyScope(userContext);

        var totalCount = await query.CountAsync();
        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new AdmitCard
            {
                Id = e.Id,
                ExamRegistrationId = e.ExamRegistrationId,
                ExamScheduleId = e.ExamScheduleId,
                StudentRegistrationId = e.StudentRegistrationId,
                AdmitCardNumber = e.AdmitCardNumber,
                GeneratedDate = e.GeneratedDate,
                IsDownloaded = e.IsDownloaded,
                DownloadedDate = e.DownloadedDate,
                IsActive = e.IsActive,
                ExamRegistration = e.ExamRegistration,
                ExamSchedule = e.ExamSchedule,
                StudentRegistration = e.StudentRegistration
            })
            .ToListAsync();

        return (items, totalCount);
    }

    public async Task<List<AdmitCard>> GetFilteredItemsAsync(string? search, int? examScheduleId = null)
    {
        var query = BuildQuery(search, "Id", "asc", examScheduleId).ApplyScope(userContext);
        return await query
            .Select(e => new AdmitCard
            {
                Id = e.Id,
                ExamRegistrationId = e.ExamRegistrationId,
                ExamScheduleId = e.ExamScheduleId,
                StudentRegistrationId = e.StudentRegistrationId,
                AdmitCardNumber = e.AdmitCardNumber,
                GeneratedDate = e.GeneratedDate,
                IsDownloaded = e.IsDownloaded,
                DownloadedDate = e.DownloadedDate,
                IsActive = e.IsActive,
                ExamRegistration = e.ExamRegistration,
                ExamSchedule = e.ExamSchedule,
                StudentRegistration = e.StudentRegistration
            })
            .ToListAsync();
    }

    public async Task<AdmitCard?> GetAdmitCardByIdAsync(int id)
    {
        var admitCard = await LoadAdmitCardAsync(id);
        if (admitCard == null || !IsInScope(admitCard)) return null;
        await EnrichAdmitCardsAsync([admitCard]);
        return admitCard;
    }

    public async Task<AdmitCard?> GetAdmitCardByIdForStudentAsync(int id, string userId, int studentRegistrationId)
    {
        var admitCard = await LoadAdmitCardAsync(id);
        if (admitCard == null || !admitCard.IsActive) return null;

        var studentErIds = await GetStudentExamRegistrationIdsAsync(userId);
        var isOwner = studentErIds.Contains(admitCard.ExamRegistrationId)
                      || admitCard.StudentRegistrationId == studentRegistrationId;
        if (!isOwner) return null;

        await EnrichAdmitCardsAsync([admitCard]);
        return admitCard;
    }

    private async Task<List<int>> GetStudentExamRegistrationIdsAsync(string userId)
    {
        var user = await context.Users.FindAsync(userId);
        if (user?.Email == null) return [];

        var sr = await context.StudentRegistrations!
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Email == user.Email && s.IsActive);
        if (sr == null) return [];

        var voucherIds = await context.ApplicationVouchers!
            .AsNoTracking()
            .Where(av => av.StudentRegistrationId == sr.Id)
            .Select(av => av.Id)
            .ToListAsync();

        if (voucherIds.Count == 0) return [];

        return await context.ExamRegistrations!
            .AsNoTracking()
            .Where(er => er.ApplicationVoucherId != null
                      && voucherIds.Contains(er.ApplicationVoucherId!.Value)
                      && er.IsActive)
            .Select(er => er.Id)
            .ToListAsync();
    }

    private async Task<ILookup<int, Subject>> LoadRegisteredSubjectsAsync(IEnumerable<AdmitCard> admitCards)
    {
        var results = new List<ExamSubjectResult>();
        foreach (var ids in admitCards.Select(ac => ac.ExamRegistrationId).Distinct().Chunk(LookupBatchSize))
        {
            results.AddRange(await context.ExamSubjectResults
                .AsNoTracking()
                .Include(r => r.SubjectOffering)
                    .ThenInclude(so => so!.SubjectCatalog)
                .Where(r => ids.Contains(r.ExamRegistrationId) && r.IsActive)
                .OrderBy(r => r.SubjectOffering!.DisplayOrder)
                .ThenBy(r => r.Id)
                .ToListAsync());
        }

        // A lookup keeps the order of the rows within each form.
        return results
            .Where(r => r.SubjectOffering?.SubjectCatalog != null)
            .ToLookup(r => r.ExamRegistrationId, r => new Subject
            {
                Code = r.SubjectOffering!.SubjectCatalog!.SubjectCode,
                Name = r.SubjectOffering.SubjectCatalog.SubjectName,
                Theory = r.IsTheoryRegistered ?? r.SubjectOffering.HasTheory,
                Practical = r.IsPracticalRegistered ?? r.SubjectOffering.HasPractical,
                Remarks = null
            });
    }

    private async Task<List<SubjectOffering>> LoadCurriculumOfferingsAsync(int programId, int semesterId)
    {
        return await context.SubjectOfferings
            .AsNoTracking()
            .Include(so => so.SubjectCatalog)
            .Where(so => so.ProgramId == programId
                      && so.SemesterId == semesterId)
            .OrderBy(so => so.DisplayOrder)
            .ToListAsync();
    }

    /// <summary>
    /// The photo and signature of each student account, by registration number. Students
    /// have UserName = RegistrationNumber; legacy rows stored the registration number in
    /// the Email column instead, so that is tried for the numbers no user name matches.
    /// </summary>
    private async Task<Dictionary<string, StudentImages>> LoadStudentImagesAsync(IEnumerable<string?> registrationNumbers)
    {
        var images = new Dictionary<string, StudentImages>(StringComparer.OrdinalIgnoreCase);
        var numbers = registrationNumbers
            .Where(number => !string.IsNullOrEmpty(number))
            .Select(number => number!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var batch in numbers.Chunk(LookupBatchSize))
        {
            var userNames = batch.Select(number => number.ToUpperInvariant()).ToArray();
            var byUserName = await context.Users
                .Where(u => u.NormalizedUserName != null && userNames.Contains(u.NormalizedUserName))
                .Select(u => new { Key = u.NormalizedUserName!, u.ProfilePath, u.SignaturePath })
                .ToListAsync();
            foreach (var user in byUserName)
                images.TryAdd(user.Key, new StudentImages(user.ProfilePath, user.SignaturePath));

            var unmatched = batch.Where(number => !images.ContainsKey(number)).ToArray();
            if (unmatched.Length == 0) continue;

            var byEmail = await context.Users
                .Where(u => u.Email != null && unmatched.Contains(u.Email))
                .Select(u => new { Key = u.Email!, u.ProfilePath, u.SignaturePath })
                .ToListAsync();
            foreach (var user in byEmail)
                images.TryAdd(user.Key, new StudentImages(user.ProfilePath, user.SignaturePath));
        }

        return images;
    }

    private sealed record StudentImages(string? PhotoPath, string? SignaturePath);

    public async Task<List<AdmitCard>> GetAdmitCardsForPrintAsync(int? examScheduleId = null, string? search = null)
    {
        var query = context.AdmitCards
            .AsNoTracking()
            .Include(e => e.ExamRegistration)
                .ThenInclude(er => er!.College)
            .Include(e => e.ExamRegistration)
                .ThenInclude(er => er!.ExamCenter)
            .Include(e => e.ExamRegistration)
                .ThenInclude(er => er!.Program)
            .Include(e => e.ExamRegistration)
                .ThenInclude(er => er!.ApplicationVoucher)
                    .ThenInclude(v => v!.StudentRegistration)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.Program)
                    .ThenInclude(p => p!.Level)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.Level)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.ExamType)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Include(e => e.StudentRegistration)
            .Where(ac => ac.IsActive)
            .ApplyScope(userContext);

        if (examScheduleId.HasValue)
            query = query.Where(ac => ac.ExamScheduleId == examScheduleId.Value);

        if (!string.IsNullOrEmpty(search))
            query = query.Where(ac => ac.AdmitCardNumber != null && ac.AdmitCardNumber.Contains(search));

        var admitCards = await query
            .OrderBy(ac => ac.ExamRegistration != null ? ac.ExamRegistration.SymbolNumber : string.Empty)
            .ThenBy(ac => ac.AdmitCardNumber)
            .ToListAsync();

        await EnrichAdmitCardsAsync(admitCards);

        return admitCards;
    }

    private async Task<AdmitCard?> LoadAdmitCardAsync(int id)
    {
        return await context.AdmitCards
            .AsNoTracking()
            .Include(e => e.ExamRegistration)
                .ThenInclude(er => er!.College)
            .Include(e => e.ExamRegistration)
                .ThenInclude(er => er!.ExamCenter)
            .Include(e => e.ExamRegistration)
                .ThenInclude(er => er!.Program)
            .Include(e => e.ExamRegistration)
                .ThenInclude(er => er!.ApplicationVoucher)
                    .ThenInclude(v => v!.StudentRegistration)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.Program)
                    .ThenInclude(p => p!.Level)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.Level)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.ExamType)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Include(e => e.StudentRegistration)
            .FirstOrDefaultAsync(e => e.Id == id);
    }

    private bool IsInScope(AdmitCard admitCard)
    {
        if (userContext.IsSuperAdmin) return true;
        var er = admitCard.ExamRegistration;
        if (userContext.IsCollegeAdmin && userContext.CollegeId.HasValue)
            return er?.CollegeId == userContext.CollegeId.Value;
        if (userContext.IsFacultyAdmin && userContext.FacultyId.HasValue)
            return er?.Program != null && er.Program.FacultyId == userContext.FacultyId.Value;
        return false;
    }

    /// <summary>
    /// Fills in what a printed card shows but the row does not store. Everything is loaded
    /// for all the cards together, so the number of queries does not grow with each card.
    /// </summary>
    private async Task EnrichAdmitCardsAsync(IReadOnlyCollection<AdmitCard> admitCards)
    {
        if (admitCards.Count == 0) return;

        var registeredSubjects = await LoadRegisteredSubjectsAsync(admitCards.Where(ac => ac.ExamSchedule != null));
        var studentImages = await LoadStudentImagesAsync(admitCards
            .Where(ac => string.IsNullOrEmpty(ac.PhotoPath) || string.IsNullOrEmpty(ac.SignaturePath))
            .Select(ac => StudentOf(ac)?.RegistrationNumber));
        var curriculum = new Dictionary<(int ProgramId, int SemesterId), List<SubjectOffering>>();

        foreach (var admitCard in admitCards)
        {
            if (admitCard.ExamSchedule != null)
            {
                admitCard.Subjects = registeredSubjects[admitCard.ExamRegistrationId].ToList();

                if (admitCard.Subjects.Count == 0)
                    admitCard.Subjects = await GetCurriculumSubjectsAsync(admitCard.ExamSchedule, curriculum);
            }

            await FillCardAsync(admitCard, studentImages);
        }
    }

    private async Task<List<Subject>> GetCurriculumSubjectsAsync(ExamSchedule schedule,
        Dictionary<(int ProgramId, int SemesterId), List<SubjectOffering>> curriculum)
    {
        var semesterId = schedule.SemesterInstance?.SemesterId ?? 0;
        if (semesterId == 0) return [];

        var key = (schedule.ProgramId, semesterId);
        if (!curriculum.TryGetValue(key, out var offerings))
            curriculum[key] = offerings = await LoadCurriculumOfferingsAsync(schedule.ProgramId, semesterId);

        return offerings
            .Where(so => so.SubjectCatalog != null)
            .Select(so => new Subject
            {
                Code = so.SubjectCatalog!.SubjectCode,
                Name = so.SubjectCatalog.SubjectName,
                Theory = so.HasTheory,
                Practical = so.HasPractical,
                Remarks = null
            })
            .ToList();
    }

    private static Domain.Entities.Students.StudentRegistration? StudentOf(AdmitCard admitCard) =>
        admitCard.StudentRegistration
        ?? admitCard.ExamRegistration?.ApplicationVoucher?.StudentRegistration;

    private async Task FillCardAsync(AdmitCard admitCard, Dictionary<string, StudentImages> studentImages)
    {
        var sr = StudentOf(admitCard);
        if (sr != null)
        {
            admitCard.StudentRegistrationId ??= sr.Id;
            admitCard.StudentRegistration ??= sr;
            admitCard.RegistrationNumber ??= sr.RegistrationNumber;

            if ((string.IsNullOrEmpty(admitCard.PhotoPath) || string.IsNullOrEmpty(admitCard.SignaturePath))
                && !string.IsNullOrEmpty(sr.RegistrationNumber)
                && studentImages.TryGetValue(sr.RegistrationNumber, out var images))
            {
                admitCard.PhotoPath ??= images.PhotoPath;
                admitCard.SignaturePath ??= images.SignaturePath;
            }
        }

        if (string.IsNullOrEmpty(admitCard.Campus))
            admitCard.Campus = admitCard.ExamRegistration?.College?.Name;

        if (string.IsNullOrEmpty(admitCard.Level))
            admitCard.Level = admitCard.ExamSchedule?.Level?.LevelName;

        if (string.IsNullOrEmpty(admitCard.Program))
            admitCard.Program = admitCard.ExamSchedule?.Program?.ProgramName
                ?? admitCard.ExamRegistration?.Program?.ProgramName;

        if (string.IsNullOrEmpty(admitCard.Semester))
            admitCard.Semester = admitCard.ExamSchedule?.SemesterInstance?.Semester?.Name;

        if (string.IsNullOrEmpty(admitCard.ExamType))
            admitCard.ExamType = admitCard.ExamSchedule?.ExamType?.Name;

        if (string.IsNullOrEmpty(admitCard.Year))
            admitCard.Year = admitCard.ExamSchedule?.SemesterInstance?.AcademicYear?.AcademicYearCode;

        if (string.IsNullOrEmpty(admitCard.ExamRollNo))
            admitCard.ExamRollNo = admitCard.ExamRegistration?.ExamRollNumber
                ?? admitCard.ExamRegistration?.SymbolNumber;

        var tenantSignature = await GetTenantControllerSignatureAsync(admitCard.TenantId);
        if (!string.IsNullOrEmpty(tenantSignature))
            admitCard.ControllerSignaturePath = tenantSignature;
    }

    public const string DuplicateCardMessage = "An active admit card already exists for this exam form.";

    public async Task CreateAdmitCardAsync(AdmitCard admitCard)
    {
        // One active admit card per exam form (H10), the rule the unique index applies to
        // rows added after its release.
        if (admitCard.IsActive && await ActiveCardExistsAsync(admitCard.ExamRegistrationId))
            throw new InvalidOperationException(DuplicateCardMessage);

        context.AdmitCards.Add(admitCard);
        await SaveNewCardsAsync([admitCard]);
    }

    private Task<bool> ActiveCardExistsAsync(int examRegistrationId) =>
        context.AdmitCards
            .IgnoreQueryFilters()
            .AnyAsync(ac => ac.IsActive && ac.ExamRegistrationId == examRegistrationId);

    private async Task SaveNewCardsAsync(IReadOnlyCollection<AdmitCard> admitCards)
    {
        try
        {
            await context.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            foreach (var card in admitCards)
                context.Entry(card).State = EntityState.Detached;
            throw new InvalidOperationException(DuplicateCardMessage, ex);
        }
    }

    public async Task UpdateAdmitCardAsync(AdmitCard admitCard)
    {
        var existing = await context.AdmitCards.FindAsync(admitCard.Id);
        if (existing != null)
        {
            admitCard.TenantId = existing.TenantId;
            context.Entry(existing).CurrentValues.SetValues(admitCard);
            await context.SaveChangesAsync();
        }
    }

    public async Task DeleteAdmitCardAsync(int id)
    {
        var admitCard = await context.AdmitCards.FindAsync(id);
        if (admitCard != null)
        {
            admitCard.IsActive = false;
            await context.SaveChangesAsync();
        }
    }

    public async Task<bool> AdmitCardExistsAsync(int id)
    {
        return await context.AdmitCards.AnyAsync(e => e.Id == id);
    }

    public async Task<AdmitCard> GenerateAdmitCardAsync(int examRegistrationId)
    {
        var registration = await context.ExamRegistrations
            .Include(er => er.ExamSchedule)
            .Include(er => er.College)
            .ApplyScope(userContext)
            .FirstOrDefaultAsync(er => er.Id == examRegistrationId)
            ?? throw new InvalidOperationException("Exam registration not found.");

        if (!Domain.Constants.RegistrationStatusRules.IsCleared(registration.Status))
        {
            throw new InvalidOperationException(
                "Cannot generate admit card: the exam registration has not been approved by the college, " +
                "or it is withheld or rejected.");
        }

        if (string.IsNullOrEmpty(registration.SymbolNumber))
        {
            throw new InvalidOperationException(
                "Cannot generate admit card: symbol number has not been assigned. " +
                "Please assign symbol numbers first via Exam Center Distribution.");
        }

        if (await ActiveCardExistsAsync(registration.Id))
            throw new InvalidOperationException(DuplicateCardMessage);

        var studentUser = await ResolveStudentUserAsync(registration);
        var controllerSignaturePath = await GetTenantControllerSignatureAsync(registration.TenantId);

        int? resolvedSrId = null;
        string? resolvedStudentRegNumber = null;
        if (registration.ApplicationVoucherId.HasValue)
        {
            var voucher = await context.ApplicationVouchers.FindAsync(registration.ApplicationVoucherId.Value);
            if (voucher?.StudentRegistrationId.HasValue == true)
            {
                resolvedSrId = voucher.StudentRegistrationId.Value;
                var sr = await context.StudentRegistrations.FindAsync(voucher.StudentRegistrationId.Value);
                resolvedStudentRegNumber = sr?.RegistrationNumber;
            }
        }

        var admitCard = new AdmitCard
        {
            TenantId = registration.TenantId,
            ExamRegistrationId = examRegistrationId,
            ExamScheduleId = registration.ExamScheduleId,
            StudentRegistrationId = resolvedSrId,
            RegistrationNumber = resolvedStudentRegNumber,
            AdmitCardNumber = $"AC-{registration.ExamScheduleId:D4}-{registration.Id:D6}",
            ExamRollNo = registration.SymbolNumber,
            PhotoPath = studentUser?.ProfilePath,
            SignaturePath = studentUser?.SignaturePath,
            ControllerSignaturePath = controllerSignaturePath,
            GeneratedDate = DateTime.UtcNow,
            IsDownloaded = false,
            IsActive = true
        };

        context.AdmitCards.Add(admitCard);
        await SaveNewCardsAsync([admitCard]);
        return admitCard;
    }

    public async Task<List<AdmitCard>> GenerateBulkAdmitCardsAsync(int examScheduleId)
    {
        var registrations = await context.ExamRegistrations
            .Where(er => er.ExamScheduleId == examScheduleId && er.IsActive)
            .Where(Domain.Constants.RegistrationStatusRules.Cleared)
            .ApplyScope(userContext)
            .Include(er => er.College)
            .ToListAsync();

        var missingSymbol = registrations.Where(r => string.IsNullOrEmpty(r.SymbolNumber)).ToList();
        if (missingSymbol.Count > 0)
        {
            throw new InvalidOperationException(
                $"Cannot generate admit cards: {missingSymbol.Count} registration(s) are missing symbol numbers. " +
                "Please assign symbol numbers first via Exam Center Distribution before generating admit cards.");
        }

        var registrationIds = registrations.Select(r => r.Id).ToList();
        var existingAdmitCards = await context.AdmitCards
            .Where(ht => registrationIds.Contains(ht.ExamRegistrationId) && ht.IsActive)
            .ToListAsync();
        var existingRegistrationIds = new HashSet<int>(existingAdmitCards.Select(ht => ht.ExamRegistrationId));

        var voucherIds = registrations.Where(r => r.ApplicationVoucherId.HasValue).Select(r => r.ApplicationVoucherId!.Value).Distinct().ToList();
        var vouchers = voucherIds.Count > 0
            ? await context.ApplicationVouchers.Where(v => voucherIds.Contains(v.Id)).ToListAsync()
            : [];
        var erIdToSrId = vouchers.Where(v => v.StudentRegistrationId.HasValue).ToDictionary(v => v.Id, v => v.StudentRegistrationId!.Value);

        var srIds = erIdToSrId.Values.Distinct().ToList();
        var studentRegistrations = srIds.Count > 0
            ? await context.StudentRegistrations.Where(sr => srIds.Contains(sr.Id)).ToListAsync()
            : [];
        var srLookup = studentRegistrations.ToDictionary(sr => sr.Id);

        var studentImages = await LoadStudentImagesAsync(registrations
            .Where(r => !existingRegistrationIds.Contains(r.Id)
                     && r.ApplicationVoucherId.HasValue
                     && erIdToSrId.ContainsKey(r.ApplicationVoucherId.Value))
            .Select(r => srLookup.GetValueOrDefault(erIdToSrId[r.ApplicationVoucherId!.Value])?.RegistrationNumber));

        var admitCards = new List<AdmitCard>();
        foreach (var registration in registrations)
        {
            if (existingRegistrationIds.Contains(registration.Id))
                continue;

            string? controllerSignaturePath = await GetTenantControllerSignatureAsync(registration.TenantId);

            string? photoPath = null;
            string? signaturePath = null;
            string? resolvedStudentRegNumber = null;
            int? resolvedSrId = null;

            if (registration.ApplicationVoucherId.HasValue
                && erIdToSrId.TryGetValue(registration.ApplicationVoucherId.Value, out var srId)
                && srLookup.TryGetValue(srId, out var sr))
            {
                resolvedSrId = srId;
                resolvedStudentRegNumber = sr.RegistrationNumber;

                if (!string.IsNullOrEmpty(sr.RegistrationNumber)
                    && studentImages.TryGetValue(sr.RegistrationNumber, out var images))
                {
                    photoPath = images.PhotoPath;
                    signaturePath = images.SignaturePath;
                }
            }

            var admitCard = new AdmitCard
            {
                TenantId = registration.TenantId,
                ExamRegistrationId = registration.Id,
                ExamScheduleId = examScheduleId,
                StudentRegistrationId = resolvedSrId,
                RegistrationNumber = resolvedStudentRegNumber,
                AdmitCardNumber = $"AC-{examScheduleId:D4}-{registration.Id:D6}",
                ExamRollNo = registration.SymbolNumber,
                PhotoPath = photoPath,
                SignaturePath = signaturePath,
                ControllerSignaturePath = controllerSignaturePath,
                GeneratedDate = DateTime.UtcNow,
                IsDownloaded = false,
                IsActive = true
            };
            admitCards.Add(admitCard);
        }

        if (admitCards.Count > 0)
        {
            context.AdmitCards.AddRange(admitCards);
            await SaveNewCardsAsync(admitCards);
        }

        return admitCards;
    }

    private async Task<FWU.Exam.Management.Infrastructure.Data.Models.AppUser?> ResolveStudentUserAsync(Domain.Entities.Exams.ExamRegistration registration)
    {
        if (registration.ApplicationVoucherId == null) return null;
        var voucher = await context.ApplicationVouchers.FindAsync(registration.ApplicationVoucherId.Value);
        if (voucher?.StudentRegistrationId == null) return null;
        var sr = await context.StudentRegistrations.FindAsync(voucher.StudentRegistrationId.Value);
        if (sr?.RegistrationNumber == null) return null;
        // Students have UserName = RegistrationNumber; legacy rows stored the
        // registration number in the Email column instead.
        return await context.Users.FirstOrDefaultAsync(u =>
            u.NormalizedUserName == sr.RegistrationNumber.ToUpperInvariant()
            || (u.Email != null && u.Email == sr.RegistrationNumber));
    }

    public async Task<AdmitCardSelectListsDto> GetSelectListDataAsync(AdmitCard? admitCard = null)
    {
        var examSchedules = await context.ExamSchedules.AsNoTracking().ToListAsync();
        var examRegistrations = await context.ExamRegistrations.AsNoTracking().ToListAsync();
        var examCenters = await context.ExamCenters.AsNoTracking().ToListAsync();

        return new AdmitCardSelectListsDto
        {
            ExamSchedules = examSchedules.Select(es => new SelectOption { Id = es.Id, Name = es.ExamScheduleName }).ToList(),
            ExamRegistrations = examRegistrations.Select(er => new SelectOption { Id = er.Id, Name = $"Reg #{er.Id}" }).ToList(),
            ExamCenters = examCenters.Select(ec => new SelectOption { Id = ec.Id, Name = $"Center {ec.Code}" }).ToList()
        };
    }

    public async Task<(List<AdmitCardListDto> Items, int TotalCount)> GetPagedDataAsync(
        string searchTerm, int page, int pageSize, string sort, string sortDir,
        int? examScheduleId = null, int? collegeId = null, int? levelId = null,
        int? programId = null, string? status = null)
    {
        var query = context.AdmitCards
            .AsNoTracking()
            .Include(e => e.ExamRegistration)
                .ThenInclude(er => er!.College)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.Program)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.Level)
            .Include(e => e.StudentRegistration)
            .Where(e => e.IsActive)
            .ApplyScope(userContext);

        if (examScheduleId.HasValue)
            query = query.Where(e => e.ExamScheduleId == examScheduleId.Value);

        if (collegeId.HasValue)
            query = query.Where(e => e.ExamRegistration != null && e.ExamRegistration.CollegeId == collegeId.Value);

        if (levelId.HasValue)
            query = query.Where(e => e.ExamSchedule != null && e.ExamSchedule.LevelId == levelId.Value);

        if (programId.HasValue)
            query = query.Where(e => e.ExamSchedule != null && e.ExamSchedule.ProgramId == programId.Value);

        if (!string.IsNullOrEmpty(status))
        {
            bool isActive = string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase);
            query = query.Where(e => e.IsActive == isActive);
        }

        if (!string.IsNullOrEmpty(searchTerm))
        {
            var search = searchTerm.Trim();
            query = query.Where(e =>
                (e.AdmitCardNumber != null && e.AdmitCardNumber.Contains(search)) ||
                (e.ExamSchedule != null && e.ExamSchedule.ExamScheduleName != null && e.ExamSchedule.ExamScheduleName.Contains(search)) ||
                (e.StudentRegistration != null && e.StudentRegistration.RegistrationNumber != null && e.StudentRegistration.RegistrationNumber.Contains(search)) ||
                (e.StudentRegistration != null && (e.StudentRegistration.FirstName + (e.StudentRegistration.MiddleName != null ? " " + e.StudentRegistration.MiddleName : "") + (e.StudentRegistration.LastName != null ? " " + e.StudentRegistration.LastName : "")).Contains(search)));
        }

        var totalCount = await query.CountAsync();

        var descending = sortDir.Equals("desc", StringComparison.OrdinalIgnoreCase);
        query = sort.ToLower() switch
        {
            "admitcardnumber" => descending ? query.OrderByDescending(e => e.AdmitCardNumber) : query.OrderBy(e => e.AdmitCardNumber),
            "schedule" => descending
                ? query.OrderByDescending(e => e.ExamSchedule != null ? e.ExamSchedule.ExamScheduleName : string.Empty)
                : query.OrderBy(e => e.ExamSchedule != null ? e.ExamSchedule.ExamScheduleName : string.Empty),
            "date" => descending ? query.OrderByDescending(e => e.GeneratedDate) : query.OrderBy(e => e.GeneratedDate),
            _ => descending ? query.OrderByDescending(e => e.Id) : query.OrderBy(e => e.Id)
        };

        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new AdmitCardListDto
            {
                Id = e.Id,
                AdmitCardNumber = e.AdmitCardNumber ?? string.Empty,
                ExamScheduleName = e.ExamSchedule != null ? (e.ExamSchedule.ExamScheduleName ?? string.Empty) : string.Empty,
                StudentName = e.StudentRegistration != null
                    ? (e.StudentRegistration.FirstName
                       + (e.StudentRegistration.MiddleName != null ? " " + e.StudentRegistration.MiddleName : "")
                       + (e.StudentRegistration.LastName != null ? " " + e.StudentRegistration.LastName : "")).Trim()
                    : string.Empty,
                RegistrationNumber = e.StudentRegistration != null ? e.StudentRegistration.RegistrationNumber : string.Empty,
                GeneratedDate = e.GeneratedDate,
                IsActive = e.IsActive
            })
            .ToListAsync();

        return (items, totalCount);
    }

    public async Task<List<AdmitCard>> GetAdmitCardsForDownloadAsync(
        int? examScheduleId = null, int? collegeId = null, int? levelId = null,
        int? programId = null, string? status = null, string? search = null)
    {
        var query = context.AdmitCards
            .AsNoTracking()
            .Include(e => e.ExamRegistration)
                .ThenInclude(er => er!.College)
            .Include(e => e.ExamRegistration)
                .ThenInclude(er => er!.ExamCenter)
            .Include(e => e.ExamRegistration)
                .ThenInclude(er => er!.Program)
            .Include(e => e.ExamRegistration)
                .ThenInclude(er => er!.ApplicationVoucher)
                    .ThenInclude(v => v!.StudentRegistration)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.SemesterInstance).ThenInclude(si => si!.Semester)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.Program)
                    .ThenInclude(p => p!.Level)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.Level)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.ExamType)
            .Include(e => e.ExamSchedule)
                .ThenInclude(s => s!.SemesterInstance).ThenInclude(si => si!.AcademicYear)
            .Include(e => e.StudentRegistration)
            .Where(e => e.IsActive)
            .ApplyScope(userContext);

        if (examScheduleId.HasValue)
            query = query.Where(e => e.ExamScheduleId == examScheduleId.Value);

        if (collegeId.HasValue)
            query = query.Where(e => e.ExamRegistration != null && e.ExamRegistration.CollegeId == collegeId.Value);

        if (levelId.HasValue)
            query = query.Where(e => e.ExamSchedule != null && e.ExamSchedule.LevelId == levelId.Value);

        if (programId.HasValue)
            query = query.Where(e => e.ExamSchedule != null && e.ExamSchedule.ProgramId == programId.Value);

        if (!string.IsNullOrEmpty(status))
        {
            bool isActive = string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase);
            query = query.Where(e => e.IsActive == isActive);
        }

        if (!string.IsNullOrEmpty(search))
        {
            var searchTrimmed = search.Trim();
            query = query.Where(e =>
                (e.AdmitCardNumber != null && e.AdmitCardNumber.Contains(searchTrimmed)) ||
                (e.ExamSchedule != null && e.ExamSchedule.ExamScheduleName != null && e.ExamSchedule.ExamScheduleName.Contains(searchTrimmed)) ||
                (e.StudentRegistration != null && e.StudentRegistration.RegistrationNumber != null && e.StudentRegistration.RegistrationNumber.Contains(searchTrimmed)) ||
                (e.StudentRegistration != null && (e.StudentRegistration.FirstName + (e.StudentRegistration.MiddleName != null ? " " + e.StudentRegistration.MiddleName : "") + (e.StudentRegistration.LastName != null ? " " + e.StudentRegistration.LastName : "")).Contains(searchTrimmed)));
        }

        var admitCards = await query
            .OrderBy(ac => ac.ExamRegistration != null ? ac.ExamRegistration.SymbolNumber : string.Empty)
            .ThenBy(ac => ac.AdmitCardNumber)
            .ToListAsync();

        await EnrichAdmitCardsAsync(admitCards);

        return admitCards;
    }

    private IQueryable<AdmitCard> BuildQuery(string? search, string sort, string sortDir, int? examScheduleId = null)
    {
        IQueryable<AdmitCard> query = context.AdmitCards.AsNoTracking()
            .Include(e => e.ExamRegistration)
            .Include(e => e.ExamSchedule)
            .Include(e => e.StudentRegistration);

        if (examScheduleId.HasValue)
            query = query.Where(e => e.ExamScheduleId == examScheduleId.Value);

        if (!string.IsNullOrEmpty(search))
        {
            query = query.Where(e =>
                (e.AdmitCardNumber != null && e.AdmitCardNumber.Contains(search)) ||
                (e.ExamSchedule != null && e.ExamSchedule.ExamScheduleName != null && e.ExamSchedule.ExamScheduleName.Contains(search)) ||
                (e.StudentRegistration != null && e.StudentRegistration.RegistrationNumber != null && e.StudentRegistration.RegistrationNumber.Contains(search)) ||
                (e.StudentRegistration != null && (e.StudentRegistration.FirstName + (e.StudentRegistration.MiddleName != null ? " " + e.StudentRegistration.MiddleName : "") + (e.StudentRegistration.LastName != null ? " " + e.StudentRegistration.LastName : "")).Contains(search)));
        }

        var descending = sortDir.Equals("desc", StringComparison.OrdinalIgnoreCase);
        return sort.ToLower() switch
        {
            "admitcardnumber" => descending ? query.OrderByDescending(e => e.AdmitCardNumber) : query.OrderBy(e => e.AdmitCardNumber),
            "schedule" => descending
                ? query.OrderByDescending(e => e.ExamSchedule != null ? e.ExamSchedule.ExamScheduleName : string.Empty)
                : query.OrderBy(e => e.ExamSchedule != null ? e.ExamSchedule.ExamScheduleName : string.Empty),
            "date" => descending ? query.OrderByDescending(e => e.GeneratedDate) : query.OrderBy(e => e.GeneratedDate),
            _ => descending ? query.OrderByDescending(e => e.Id) : query.OrderBy(e => e.Id)
        };
    }
}
