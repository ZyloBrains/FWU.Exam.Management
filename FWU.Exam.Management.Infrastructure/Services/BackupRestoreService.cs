using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using FWU.Exam.Management.Application.Interfaces;
using Microsoft.Extensions.Configuration;

namespace FWU.Exam.Management.Infrastructure.Services;

public class BackupRestoreService(IConfiguration configuration) : IBackupRestoreService
{
    private string connectionString => configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

    public string GetBackupDirectory()
    {
        var baseDir = AppContext.BaseDirectory;
        var backupDir = Path.Combine(baseDir, "Backups");
        Directory.CreateDirectory(backupDir);
        return backupDir;
    }

    // Letters, digits, spaces, dots, hyphens and underscores only. No slashes, drive
    // letters, quotes or "..", so a name can neither leave the folder nor alter the SQL.
    private static readonly Regex SafeBackupFileName =
        new(@"^[A-Za-z0-9][A-Za-z0-9 ._-]{0,150}\.bak\z", RegexOptions.CultureInvariant);

    private static readonly Regex SafeBackupLabel =
        new(@"^[A-Za-z0-9][A-Za-z0-9 _-]{0,59}\z", RegexOptions.CultureInvariant);

    public static bool IsValidBackupLabel(string? label) =>
        label != null && SafeBackupLabel.IsMatch(label);

    public string ResolveBackupFile(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)
            || fileName.Contains("..", StringComparison.Ordinal)
            || !SafeBackupFileName.IsMatch(fileName))
            throw new InvalidOperationException("Invalid backup file name.");

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(GetBackupDirectory()));
        var fullPath = Path.GetFullPath(Path.Combine(root, fileName));

        if (!string.Equals(Path.GetDirectoryName(fullPath), root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Invalid backup file name.");

        return fullPath;
    }

    private static string QuoteName(string name) => "[" + name.Replace("]", "]]") + "]";

    public async Task<string> GetDatabaseNameAsync()
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        return connection.Database;
    }

    public async Task<string> BackupDatabaseAsync(string? backupName = null)
    {
        var dbName = await GetDatabaseNameAsync();
        var backupDir = GetBackupDirectory();

        backupName = string.IsNullOrWhiteSpace(backupName) ? null : backupName.Trim();
        if (backupName != null && !IsValidBackupLabel(backupName))
            throw new InvalidOperationException(
                "A backup name may only contain letters, numbers, spaces, hyphens and underscores, and at most 60 characters.");

        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var fileName = backupName == null
            ? $"{dbName}_{timestamp}.bak"
            : $"{backupName}_{timestamp}.bak";

        var filePath = ResolveBackupFile(fileName);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();

        // The path and label travel as parameters, never as SQL text.
        var sql = $"BACKUP DATABASE {QuoteName(dbName)} TO DISK = @path WITH FORMAT, NAME = @label, STATS = 10";

        await using var command = new SqlCommand(sql, connection);
        command.CommandTimeout = 300;
        command.Parameters.Add("@path", System.Data.SqlDbType.NVarChar, 260).Value = filePath;
        command.Parameters.Add("@label", System.Data.SqlDbType.NVarChar, 128).Value = Truncate($"{dbName} - Full Backup", 128);
        await command.ExecuteNonQueryAsync();

        return fileName;
    }

    public async Task<List<BackupInfo>> GetBackupsAsync()
    {
        var backupDir = GetBackupDirectory();
        var backups = new List<BackupInfo>();

        if (!Directory.Exists(backupDir))
            return backups;

        var files = Directory.GetFiles(backupDir, "*.bak");
        foreach (var file in files)
        {
            var fileInfo = new FileInfo(file);
            backups.Add(new BackupInfo
            {
                FileName = fileInfo.Name,
                FilePath = fileInfo.FullName,
                SizeBytes = fileInfo.Length,
                CreatedDate = fileInfo.CreationTime,
                SizeDisplay = FormatFileSize(fileInfo.Length)
            });
        }

        return backups.OrderByDescending(b => b.CreatedDate).ToList();
    }

    public async Task<string> RestoreDatabaseAsync(string backupFileName)
    {
        var filePath = ResolveBackupFile(backupFileName);

        if (!File.Exists(filePath))
            throw new FileNotFoundException($"Backup file not found: {backupFileName}");

        var dbName = await GetDatabaseNameAsync();

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();

        // Set database to single user mode to disconnect other users
        var setSingleUser = $"ALTER DATABASE {QuoteName(dbName)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE";
        await using (var cmd = new SqlCommand(setSingleUser, connection))
        {
            cmd.CommandTimeout = 60;
            await cmd.ExecuteNonQueryAsync();
        }

        // Restore the database
        var restoreSql = $"RESTORE DATABASE {QuoteName(dbName)} FROM DISK = @path WITH REPLACE, STATS = 10";
        await using (var cmd = new SqlCommand(restoreSql, connection))
        {
            cmd.CommandTimeout = 300;
            cmd.Parameters.Add("@path", System.Data.SqlDbType.NVarChar, 260).Value = filePath;
            await cmd.ExecuteNonQueryAsync();
        }

        // Set database back to multi user mode
        var setMultiUser = $"ALTER DATABASE {QuoteName(dbName)} SET MULTI_USER";
        await using (var cmd = new SqlCommand(setMultiUser, connection))
        {
            cmd.CommandTimeout = 60;
            await cmd.ExecuteNonQueryAsync();
        }

        return $"Database '{dbName}' restored successfully from {backupFileName}";
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private static string FormatFileSize(long bytes)
    {
        string[] sizes = ["B", "KB", "MB", "GB"];
        int order = 0;
        double size = bytes;
        while (size >= 1024 && order < sizes.Length - 1)
        {
            order++;
            size /= 1024;
        }
        return $"{size:0.##} {sizes[order]}";
    }
}
