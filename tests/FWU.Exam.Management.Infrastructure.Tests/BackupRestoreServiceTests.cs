using FWU.Exam.Management.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// Audit H5: a backup file name comes from the browser. It must name a ".bak" file
/// directly inside the backup folder and nothing else on the server.
/// </summary>
public class BackupRestoreServiceTests
{
    private static BackupRestoreService CreateService() => new(new ConfigurationBuilder().Build());

    [Theory]
    [InlineData("FUExamsDb_20261202_101500.bak")]
    [InlineData("before-results day_20261202_101500.bak")]
    [InlineData("a.bak")]
    public void ResolveBackupFile_AcceptsAPlainBackupFileName(string fileName)
    {
        var service = CreateService();

        var path = service.ResolveBackupFile(fileName);

        Assert.Equal(Path.Combine(Path.GetFullPath(service.GetBackupDirectory()), fileName), path);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("../appsettings.json")]
    [InlineData("..\\appsettings.json")]
    [InlineData("../FWU.Exam.Management.Web.dll")]
    [InlineData("..\\..\\web.config")]
    [InlineData("../other.bak")]
    [InlineData("..\\other.bak")]
    [InlineData("sub/other.bak")]
    [InlineData("sub\\other.bak")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("C:\\backups\\other.bak")]
    [InlineData("C:other.bak")]
    [InlineData("/etc/passwd")]
    [InlineData("\\\\server\\share\\other.bak")]
    [InlineData("appsettings.json")]
    [InlineData("backup.bak.exe")]
    [InlineData("backup.bak:stream")]
    [InlineData("backup.bak ")]
    [InlineData("backup.bak\n")]
    [InlineData("back'up.bak")]
    [InlineData("x'; DROP DATABASE y;--.bak")]
    [InlineData("..bak")]
    [InlineData(".bak")]
    public void ResolveBackupFile_RejectsAnythingElse(string? fileName)
    {
        Assert.Throws<InvalidOperationException>(() => CreateService().ResolveBackupFile(fileName));
    }

    [Theory]
    [InlineData("before results", true)]
    [InlineData("pre-publish_2083", true)]
    [InlineData("x", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("a'b", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("..", false)]
    [InlineData("a.b", false)]
    [InlineData(" leading", false)]
    [InlineData("x'; DROP DATABASE y;--", false)]
    public void IsValidBackupLabel_AllowsOnlySimpleNames(string? label, bool expected)
    {
        Assert.Equal(expected, BackupRestoreService.IsValidBackupLabel(label));
    }

    [Fact]
    public void IsValidBackupLabel_RejectsANameLongerThanSixtyCharacters()
    {
        Assert.True(BackupRestoreService.IsValidBackupLabel(new string('a', 60)));
        Assert.False(BackupRestoreService.IsValidBackupLabel(new string('a', 61)));
    }

    [Fact]
    public async Task RestoreDatabaseAsync_RefusesAnUnsafeNameBeforeTouchingTheDatabase()
    {
        // The connection string names a server that does not exist, so reaching the
        // database would fail with a different error.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new BackupRestoreService(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = "Server=invalid.invalid;Database=x;Connect Timeout=1" })
                .Build()).RestoreDatabaseAsync("..\\..\\appsettings.json"));

        Assert.Equal("Invalid backup file name.", error.Message);
    }
}
