namespace FWU.Exam.Management.Application.Interfaces;

public interface IBackupRestoreService
{
    Task<string> BackupDatabaseAsync(string? backupName = null);
    Task<List<BackupInfo>> GetBackupsAsync();
    Task<string> RestoreDatabaseAsync(string backupFileName);
    Task<string> GetDatabaseNameAsync();
    string GetBackupDirectory();

    /// <summary>
    /// The full path of a backup file, or an <see cref="InvalidOperationException"/> when
    /// the name is anything other than a plain ".bak" file name inside the backup folder.
    /// </summary>
    string ResolveBackupFile(string? fileName);
}

public class BackupInfo
{
    public string FileName { get; set; } = "";
    public string FilePath { get; set; } = "";
    public long SizeBytes { get; set; }
    public DateTime CreatedDate { get; set; }
    public string SizeDisplay { get; set; } = "";
}
