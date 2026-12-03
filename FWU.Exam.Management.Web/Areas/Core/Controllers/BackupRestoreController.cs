using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Constants;
using FWU.Exam.Management.Domain.Interfaces;
using FWU.Exam.Management.Web.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FWU.Exam.Management.Web.Areas.Core.Controllers;

// A backup holds every tenant's data and a restore replaces it, so this is for the
// system administrator only, whatever permissions a tenant's roles have been given.
[Area("Core")]
[Authorize(Roles = Role.SuperAdmin)]
[RequirePermission("backuprestore.manage")]
public class BackupRestoreController(IBackupRestoreService backupRestoreService, IAuditLogWriter auditLogWriter) : Controller
{
    public async Task<IActionResult> Index()
    {
        var backups = await backupRestoreService.GetBackupsAsync();
        ViewBag.DbName = await backupRestoreService.GetDatabaseNameAsync();
        return View(backups);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Backup(string? backupName)
    {
        try
        {
            var fileName = await backupRestoreService.BackupDatabaseAsync(backupName);
            await auditLogWriter.LogAsync(ActivityTypes.DatabaseBackupCreated, $"Database backup created: {fileName}", new { fileName, backupName }, entityName: "Backup");
            TempData["SuccessMessage"] = $"Database backup created: {fileName}";
        }
        catch (Exception ex)
        {
            TempData["ErrorMessage"] = $"Backup failed: {ex.Message}";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Restore(string backupFileName)
    {
        try
        {
            var result = await backupRestoreService.RestoreDatabaseAsync(backupFileName);
            await auditLogWriter.LogAsync(ActivityTypes.DatabaseRestored, $"Database restored from backup: {backupFileName}", new { backupFileName }, AuditSeverity.Warning, "Backup", backupFileName);
            TempData["SuccessMessage"] = result;
        }
        catch (Exception ex)
        {
            TempData["ErrorMessage"] = $"Restore failed: {ex.Message}";
        }
        return RedirectToAction(nameof(Index));
    }

    public IActionResult Download(string fileName)
    {
        string filePath;
        try
        {
            filePath = backupRestoreService.ResolveBackupFile(fileName);
        }
        catch (InvalidOperationException)
        {
            return NotFound();
        }

        if (!System.IO.File.Exists(filePath))
            return NotFound();

        // Streamed from disk: a backup can be far larger than the server's memory.
        return PhysicalFile(filePath, "application/octet-stream", Path.GetFileName(filePath));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string fileName)
    {
        try
        {
            var filePath = backupRestoreService.ResolveBackupFile(fileName);
            if (System.IO.File.Exists(filePath))
            {
                System.IO.File.Delete(filePath);
                await auditLogWriter.LogAsync(ActivityTypes.DatabaseBackupDeleted, $"Backup file '{fileName}' deleted", new { fileName }, entityName: "Backup", entityId: fileName);
                TempData["SuccessMessage"] = $"Backup file '{fileName}' deleted.";
            }
            else
            {
                TempData["ErrorMessage"] = "File not found.";
            }
        }
        catch (Exception ex)
        {
            TempData["ErrorMessage"] = $"Delete failed: {ex.Message}";
        }
        return RedirectToAction(nameof(Index));
    }
}
