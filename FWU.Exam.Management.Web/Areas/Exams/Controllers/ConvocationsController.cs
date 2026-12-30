using System.Globalization;
using System.Text;
using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Entities.Permissions;
using FWU.Exam.Management.Domain.Extensions;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Web.Authorization;
using FWU.Exam.Management.Web.Helpers;
using FWU.Exam.Management.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace FWU.Exam.Management.Web.Areas.Exams.Controllers;

/// <summary>
/// The convocation (grace) lists (FWUEMIS GraceList): the office creates a convocation, builds its
/// graduate list from the transcripts issued in a date window, adds or removes single graduates,
/// and prints or exports the list with the grace numbers. Convocations are the exam office's; the
/// service scopes them to the signed-in office.
/// </summary>
[Area("Exams")]
[HiddenFeature(HiddenFeatures.CertificatesAndConvocations)]
[RequirePermission("convocations.view")]
public class ConvocationsController(
    IConvocationService convocations,
    IUserContext userContext,
    IPermissionService permissionService,
    ITenantContext tenantContext) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(bool includeInactive = false)
    {
        var items = await convocations.ListAsync(includeInactive);
        ViewBag.IncludeInactive = includeInactive;
        ViewBag.CanManage = await HasAsync(Permissions.ConvocationsManage);
        return View(items);
    }

    [HttpGet]
    [RequirePermission("convocations.manage")]
    public async Task<IActionResult> Create()
    {
        var next = await convocations.GetNextNumberAsync();
        return View(new ConvocationEditDto
        {
            Number = next,
            Name = $"{Ordinal(next)} Convocation",
            ConvocationDate = DateTime.Today,
            ConvocationDateBs = DateTime.Today.ToNepaliDateString()
        });
    }

    [HttpPost]
    [RequirePermission("convocations.manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ConvocationEditDto dto)
    {
        var result = await convocations.CreateAsync(dto, userContext.UserId ?? "system");
        if (!result.Success)
        {
            TempData["ErrorMessage"] = result.Message;
            return View(dto);
        }

        TempData["SuccessMessage"] = result.Message;
        return RedirectToAction(nameof(Details), new { id = result.ConvocationId });
    }

    [HttpGet]
    [RequirePermission("convocations.manage")]
    public async Task<IActionResult> Edit(int id)
    {
        var row = await convocations.GetAsync(id);
        if (row == null) return NotFound();

        return View(new ConvocationEditDto
        {
            Id = row.Id,
            Number = row.Number,
            Name = row.Name,
            ConvocationDate = row.ConvocationDate,
            ConvocationDateBs = row.ConvocationDateBs,
            TranscriptsFrom = row.TranscriptsFrom,
            TranscriptsTo = row.TranscriptsTo,
            Remarks = row.Remarks,
            IsActive = row.IsActive
        });
    }

    [HttpPost]
    [RequirePermission("convocations.manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, ConvocationEditDto dto)
    {
        dto.Id = id;
        var result = await convocations.UpdateAsync(dto, userContext.UserId ?? "system");
        if (!result.Success)
        {
            TempData["ErrorMessage"] = result.Message;
            return View(dto);
        }

        TempData["SuccessMessage"] = result.Message;
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>The graduates of one convocation, with the build panel. Giving previewFrom and previewTo shows what Build would add.</summary>
    [HttpGet]
    public async Task<IActionResult> Details(int id, ConvocationGraduateSearchDto filter, DateTime? previewFrom, DateTime? previewTo)
    {
        var row = await convocations.GetAsync(id);
        if (row == null) return NotFound();

        filter.ConvocationId = id;
        filter.Page = filter.Page < 1 ? 1 : filter.Page;
        filter.PageSize = filter.PageSize is < 1 or > 500 ? 50 : filter.PageSize;

        var (items, total) = await convocations.SearchGraduatesAsync(filter);
        var canManage = await HasAsync(Permissions.ConvocationsManage);

        var vm = new ConvocationDetailsViewModel
        {
            Row = row,
            Graduates = items,
            Filter = filter,
            TotalCount = total,
            TotalPages = Math.Max(1, (int)Math.Ceiling(total / (double)filter.PageSize)),
            Programs = await convocations.ProgramsOnListAsync(id),
            CanManage = canManage,
            BuildFrom = previewFrom ?? row.TranscriptsFrom,
            BuildTo = previewTo ?? row.TranscriptsTo ?? DateTime.Today
        };

        if (canManage && previewFrom.HasValue && previewTo.HasValue)
            vm.Preview = await convocations.PreviewBuildAsync(id, previewFrom.Value, previewTo.Value);

        return View(vm);
    }

    [HttpPost]
    [RequirePermission("convocations.manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Build(int id, DateTime? from, DateTime? to)
    {
        if (!from.HasValue || !to.HasValue)
        {
            TempData["ErrorMessage"] = "Give the window of transcript issue dates to build the list from.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var result = await convocations.BuildAsync(id, from.Value, to.Value, userContext.UserId ?? "system");
        if (result.Success) TempData["SuccessMessage"] = result.Message;
        else TempData["ErrorMessage"] = result.Message;

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [RequirePermission("convocations.manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddGraduate(int id, int issuedDocumentId)
    {
        var result = await convocations.AddGraduateAsync(id, issuedDocumentId, userContext.UserId ?? "system");
        if (result.Success) TempData["SuccessMessage"] = result.Message;
        else TempData["ErrorMessage"] = result.Message;

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [RequirePermission("convocations.manage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveGraduate(int id, int graduateId)
    {
        var result = await convocations.RemoveGraduateAsync(graduateId, userContext.UserId ?? "system");
        if (result.Success) TempData["SuccessMessage"] = result.Message;
        else TempData["ErrorMessage"] = result.Message;

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>The whole list as CSV, in grace-number order.</summary>
    [HttpGet]
    public async Task<IActionResult> Export(int id)
    {
        var row = await convocations.GetAsync(id);
        if (row == null) return NotFound();

        var graduates = await convocations.AllGraduatesAsync(id);
        var sb = new StringBuilder();
        sb.AppendLine("Grace No.,Registration No.,Name,Name (Nepali),Program,Pass Year,Pass Symbol No.,CGPA,Division,Division (Nepali),Thesis Subject,Transcript Issue No.,Remarks");
        foreach (var g in graduates)
        {
            sb.AppendLine(string.Join(",",
                g.GraceNumberText.EscapeCsv(),
                g.RegistrationNumber.EscapeCsv(),
                g.StudentName.EscapeCsv(),
                g.StudentNameNepali.EscapeCsv(),
                g.ProgramName.EscapeCsv(),
                g.PassYear.EscapeCsv(),
                g.PassSymbolNumber.EscapeCsv(),
                (g.Cgpa?.ToString("0.00", CultureInfo.InvariantCulture)).EscapeCsv(),
                g.Division.EscapeCsv(),
                g.DivisionNepali.EscapeCsv(),
                g.ThesisSubject.EscapeCsv(),
                (g.TranscriptIssueNumber?.ToString(CultureInfo.InvariantCulture)).EscapeCsv(),
                g.Remarks.EscapeCsv()));
        }

        // The BOM lets Excel read the Nepali text.
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv", $"Convocation-{row.Number}-graduates.csv");
    }

    /// <summary>The printable list.</summary>
    [HttpGet]
    public async Task<IActionResult> Print(int id)
    {
        var row = await convocations.GetAsync(id);
        if (row == null) return NotFound();

        return View(new ConvocationPrintViewModel
        {
            Row = row,
            Graduates = await convocations.AllGraduatesAsync(id),
            OfficeName = tenantContext.TenantCode
        });
    }

    private async Task<bool> HasAsync(string permission) =>
        userContext.UserId != null && await permissionService.HasPermissionAsync(userContext.UserId, permission);

    private static string Ordinal(int n) => n switch
    {
        1 => "First", 2 => "Second", 3 => "Third", 4 => "Fourth", 5 => "Fifth", 6 => "Sixth", 7 => "Seventh",
        8 => "Eighth", 9 => "Ninth", 10 => "Tenth", 11 => "Eleventh", 12 => "Twelfth", 13 => "Thirteenth",
        14 => "Fourteenth", 15 => "Fifteenth", 16 => "Sixteenth", 17 => "Seventeenth", 18 => "Eighteenth",
        19 => "Nineteenth", 20 => "Twentieth",
        _ => $"{n}th"
    };
}
