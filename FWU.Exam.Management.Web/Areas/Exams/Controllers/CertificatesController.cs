using FWU.Exam.Management.Application.DTOs;
using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Entities.Permissions;
using FWU.Exam.Management.Domain.Enums;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Web.Authorization;
using FWU.Exam.Management.Web.Helpers;
using FWU.Exam.Management.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace FWU.Exam.Management.Web.Areas.Exams.Controllers;

/// <summary>
/// The certificate issue register (FWUEMIS PrintedDocument): the office issues, prints,
/// reprints, takes back and cancels transcripts, provisional, migration and original
/// certificates. Every list and lookup is scoped by the service to the signed-in user's
/// colleges and faculty.
/// </summary>
[Area("Exams")]
[HiddenFeature(HiddenFeatures.CertificatesAndConvocations)]
[RequirePermission("certificates.view")]
public class CertificatesController(
    ICertificateRegisterService certificates,
    IUserContext userContext,
    IPermissionService permissionService,
    IFeeResolver feeResolver,
    ITenantContext tenantContext) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CertificateSearchDto filter)
    {
        filter.Page = filter.Page < 1 ? 1 : filter.Page;
        filter.PageSize = filter.PageSize is < 1 or > 200 ? 25 : filter.PageSize;

        var (items, totalCount) = await certificates.SearchAsync(filter);

        ViewBag.Filter = filter;
        ViewBag.TotalCount = totalCount;
        ViewBag.CurrentPage = filter.Page;
        ViewBag.PageSize = filter.PageSize;
        ViewBag.TotalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)filter.PageSize));
        ViewBag.CanIssue = await HasAsync(Permissions.CertificatesIssue);

        return View(items);
    }

    [HttpGet]
    public async Task<IActionResult> Issue(string? query, int? studentRegistrationId)
    {
        var vm = new CertificateIssuePageViewModel
        {
            Query = query,
            CanIssue = await HasAsync(Permissions.CertificatesIssue)
        };

        if (studentRegistrationId.HasValue)
        {
            var student = await certificates.GetStudentSummaryAsync(studentRegistrationId.Value);
            if (student == null) return NotFound();

            vm.Student = student;
            vm.Form = new IssueCertificateDto
            {
                StudentRegistrationId = student.StudentRegistrationId,
                DocumentType = IssuedDocumentType.Transcript,
                CompletionYear = student.LatestPublishedAcademicYear,
                IssuedDate = DateTime.Today,
                IssuedDateBs = DateTime.Today.ToNepaliDateString()
            };
            vm.NextIssueNumber = await certificates.GetNextIssueNumberAsync(IssuedDocumentType.Transcript);

            // The fee each type would cost this student, from the office's certificate bill titles.
            foreach (var type in Enum.GetValues<IssuedDocumentType>())
                vm.FeesByType[type] = await feeResolver.CertificateFeeAsync(tenantContext.TenantId, type, student.LevelName);
        }
        else if (!string.IsNullOrWhiteSpace(query))
        {
            vm.Matches = await certificates.FindStudentsAsync(query.Trim());
        }

        return View(vm);
    }

    [HttpPost]
    [RequirePermission("certificates.issue")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Issue(IssueCertificateDto dto)
    {
        if (dto.StudentRegistrationId <= 0)
        {
            TempData["ErrorMessage"] = "Choose a student first.";
            return RedirectToAction(nameof(Issue));
        }

        var result = await certificates.IssueAsync(dto, userContext.UserId ?? "system");

        if (result.Success && result.IssuedDocumentId.HasValue)
        {
            TempData["SuccessMessage"] = result.Message
                ?? $"{IssuedDocumentTypeDisplay.Name(dto.DocumentType)} issued with issue no. {result.IssueNumber}.";
            return RedirectToAction(nameof(Details), new { id = result.IssuedDocumentId.Value });
        }

        TempData["ErrorMessage"] = result.Message ?? "The certificate could not be issued.";
        return RedirectToAction(nameof(Issue), new { studentRegistrationId = dto.StudentRegistrationId });
    }

    /// <summary>The issue number the next document of the type gets; the Issue form shows it when the type changes.</summary>
    [HttpGet]
    public async Task<IActionResult> NextIssueNumber(IssuedDocumentType type)
    {
        var issueNumber = await certificates.GetNextIssueNumberAsync(type);
        return Json(new { issueNumber });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var row = await certificates.GetAsync(id);
        if (row == null) return NotFound();

        var print = await certificates.GetForPrintAsync(id, recordPrint: false);
        if (print == null) return NotFound();

        return View(new CertificateDetailsViewModel
        {
            Row = row,
            Print = print,
            CanIssue = await HasAsync(Permissions.CertificatesIssue),
            CanReprint = await HasAsync(Permissions.CertificatesReprint),
            CanReturn = await HasAsync(Permissions.CertificatesReturn),
            CanCancel = await HasAsync(Permissions.CertificatesCancel)
        });
    }

    /// <summary>The printable certificate. Opening it records the first print.</summary>
    [HttpGet]
    public async Task<IActionResult> Print(int id)
    {
        var print = await certificates.GetForPrintAsync(id, recordPrint: true);
        if (print == null) return NotFound();

        return View(print);
    }

    [HttpPost]
    [RequirePermission("certificates.reprint")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reprint(int id)
    {
        var result = await certificates.ReprintAsync(id, userContext.UserId ?? "system");
        if (!result.Success)
        {
            TempData["ErrorMessage"] = result.Message ?? "The certificate could not be reprinted.";
            return RedirectToAction(nameof(Details), new { id });
        }

        TempData["SuccessMessage"] = result.Message;
        return RedirectToAction(nameof(Print), new { id });
    }

    [HttpPost]
    [RequirePermission("certificates.return")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Return(int id, string? remarks)
    {
        var result = await certificates.ReturnAsync(id, userContext.UserId ?? "system", remarks);
        if (result.Success)
            TempData["SuccessMessage"] = result.Message;
        else
            TempData["ErrorMessage"] = result.Message ?? "The return could not be recorded.";

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [RequirePermission("certificates.cancel")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            TempData["ErrorMessage"] = "Give the reason for cancelling the certificate.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var result = await certificates.CancelAsync(id, userContext.UserId ?? "system", reason.Trim());
        if (result.Success)
            TempData["SuccessMessage"] = result.Message;
        else
            TempData["ErrorMessage"] = result.Message ?? "The certificate could not be cancelled.";

        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<bool> HasAsync(string permission) =>
        userContext.UserId != null && await permissionService.HasPermissionAsync(userContext.UserId, permission);
}
