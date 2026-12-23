using OsUsbToolkit.Core.Models;
using OsUsbToolkit.Core.Services;
using Xunit;

namespace OsUsbToolkit.Core.Tests;

public class BackupServiceTests
{
    [Fact]
    public async Task CreateAndRestoreBackup_PreservesContentAndVerifiesSha256()
    {
        var root = Path.Combine(Path.GetTempPath(), "OsUsbToolkit_BackupTest_" + Guid.NewGuid().ToString("N"));
        var fakeSourceDocs = Path.Combine(root, "SourceProfile", "Documents");
        var backupDest = Path.Combine(root, "UsbBackups");
        var restoreProfile = Path.Combine(root, "NewUserProfile");

        Directory.CreateDirectory(fakeSourceDocs);
        Directory.CreateDirectory(backupDest);
        Directory.CreateDirectory(restoreProfile);

        var sampleFile = Path.Combine(fakeSourceDocs, "important_report.txt");
        const string expectedContent = "Du lieu quan trong can sao luu truoc khi cai he dieu hanh!";
        await File.WriteAllTextAsync(sampleFile, expectedContent);

        try
        {
            var service = new BackupService();
            var sources = new List<BackupSourceItem>
            {
                new()
                {
                    Name = "Documents",
                    SourcePath = fakeSourceDocs,
                    Category = "Documents",
                    IsSelected = true
                }
            };

            var manifest = await service.CreateBackupAsync(
                sources,
                backupDest,
                includeWifiProfiles: false,
                includeExportedDrivers: false,
                computeSha256: true);

            Assert.Equal(1, manifest.TotalFiles);
            Assert.Equal(0, manifest.SkippedFiles);
            Assert.False(string.IsNullOrWhiteSpace(manifest.Files[0].Sha256));

            var manifestPath = Path.Combine(backupDest, manifest.BackupId, "backup_manifest.json");
            Assert.True(File.Exists(manifestPath));

            var (restored, failed, _) = await service.RestoreBackupAsync(
                manifestPath,
                targetUserProfileRoot: restoreProfile,
                verifySha256: true);

            Assert.Equal(1, restored);
            Assert.Equal(0, failed);

            var restoredFile = Path.Combine(restoreProfile, "Documents", "important_report.txt");
            Assert.True(File.Exists(restoredFile));
            Assert.Equal(expectedContent, await File.ReadAllTextAsync(restoredFile));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task RestoreBackup_DetectsCorruptedFileViaSha256()
    {
        var root = Path.Combine(Path.GetTempPath(), "OsUsbToolkit_CorruptTest_" + Guid.NewGuid().ToString("N"));
        var fakeDesktop = Path.Combine(root, "SrcDesktop");
        var backupDest = Path.Combine(root, "UsbBackups");
        var restoreProfile = Path.Combine(root, "NewProfile");

        Directory.CreateDirectory(fakeDesktop);
        Directory.CreateDirectory(backupDest);
        Directory.CreateDirectory(restoreProfile);
        await File.WriteAllTextAsync(Path.Combine(fakeDesktop, "notes.txt"), "Original clean data");

        try
        {
            var service = new BackupService();
            var manifest = await service.CreateBackupAsync(
                new[] { new BackupSourceItem { Name = "Desktop", SourcePath = fakeDesktop, Category = "Desktop", IsSelected = true } },
                backupDest,
                includeWifiProfiles: false,
                includeExportedDrivers: false,
                computeSha256: true);

            // Corrupt the backed-up copy
            var backedUpFile = Path.Combine(backupDest, manifest.BackupId, manifest.Files[0].RelativeBackupPath.Replace('/', Path.DirectorySeparatorChar));
            await File.WriteAllTextAsync(backedUpFile, "TAMPERED CORRUPT BYTES");

            var manifestPath = Path.Combine(backupDest, manifest.BackupId, "backup_manifest.json");
            var (restored, failed, logs) = await service.RestoreBackupAsync(manifestPath, restoreProfile, verifySha256: true);

            Assert.Equal(0, restored);
            Assert.Equal(1, failed);
            Assert.Contains(logs, l => l.Contains("SHA-256"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void ScanCustomRoot_FindsSubfoldersAndRootFilesAndSkipsSystemFolders()
    {
        var fakeDrive = Path.Combine(Path.GetTempPath(), "OsUsbToolkit_ScanDrive_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(fakeDrive, "Projects", "App1"));
        Directory.CreateDirectory(Path.Combine(fakeDrive, "Photos"));
        Directory.CreateDirectory(Path.Combine(fakeDrive, "$RECYCLE.BIN"));
        Directory.CreateDirectory(Path.Combine(fakeDrive, "System Volume Information"));

        File.WriteAllText(Path.Combine(fakeDrive, "Projects", "App1", "code.cs"), "class A {}");
        File.WriteAllText(Path.Combine(fakeDrive, "Photos", "pic1.jpg"), "1234567890");
        File.WriteAllText(Path.Combine(fakeDrive, "root_notes.txt"), "hello root");
        File.WriteAllText(Path.Combine(fakeDrive, "$RECYCLE.BIN", "deleted.tmp"), "ignore me");

        try
        {
            var service = new BackupService();
            var items = service.ScanCustomRoot(fakeDrive);

            Assert.Equal(3, items.Count); // Projects, Photos, root_notes.txt
            Assert.Contains(items, i => i.SourcePath.EndsWith("Projects") && i.EstimatedFiles == 1);
            Assert.Contains(items, i => i.SourcePath.EndsWith("Photos") && i.EstimatedFiles == 1);
            Assert.Contains(items, i => i.SourcePath.EndsWith("root_notes.txt") && i.EstimatedFiles == 1);
            Assert.DoesNotContain(items, i => i.SourcePath.Contains("$RECYCLE.BIN"));
            Assert.DoesNotContain(items, i => i.SourcePath.Contains("System Volume Information"));
        }
        finally
        {
            if (Directory.Exists(fakeDrive)) Directory.Delete(fakeDrive, true);
        }
    }

    [Fact]
    public async Task RestoreBackup_FromFolderWithAndWithoutManifest_RestoresFilesCorrectly()
    {
        var root = Path.Combine(Path.GetTempPath(), "OsUsbToolkit_FolderRestore_" + Guid.NewGuid().ToString("N"));
        var toolkitNoManifest = Path.Combine(root, "Backup_NoManifest");
        var plainFolder = Path.Combine(root, "MyManualFolder");
        var restoreProfile = Path.Combine(root, "RestoredProfile");

        Directory.CreateDirectory(Path.Combine(toolkitNoManifest, "Data", "Documents"));
        Directory.CreateDirectory(Path.Combine(toolkitNoManifest, "Data", "Drive_C_Tool"));
        Directory.CreateDirectory(Path.Combine(plainFolder, "SubA"));
        Directory.CreateDirectory(restoreProfile);

        await File.WriteAllTextAsync(Path.Combine(toolkitNoManifest, "Data", "Documents", "doc1.txt"), "doc-content");
        await File.WriteAllTextAsync(Path.Combine(toolkitNoManifest, "Data", "Drive_C_Tool", "tool.txt"), "tool-content");
        await File.WriteAllTextAsync(Path.Combine(plainFolder, "SubA", "hello.txt"), "plain-content");

        try
        {
            var service = new BackupService();

            // 1. Restore toolkit backup folder that has NO backup_manifest.json
            var (r1, f1, _) = await service.RestoreBackupAsync(toolkitNoManifest, restoreProfile, verifySha256: true);
            Assert.Equal(2, r1);
            Assert.Equal(0, f1);
            Assert.Equal("doc-content", await File.ReadAllTextAsync(Path.Combine(restoreProfile, "Documents", "doc1.txt")));
            Assert.Equal("tool-content", await File.ReadAllTextAsync(Path.Combine(restoreProfile, "Restored_Backups", "Drive_C_Tool", "tool.txt")));

            // 2. Restore plain folder directly
            var (r2, f2, _) = await service.RestoreBackupAsync(plainFolder, restoreProfile, verifySha256: false);
            Assert.Equal(1, r2);
            Assert.Equal(0, f2);
            Assert.Equal("plain-content", await File.ReadAllTextAsync(Path.Combine(restoreProfile, "Restored_Backups", "MyManualFolder", "SubA", "hello.txt")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task RestoreBackup_ToCustomDestinationDrive_PreservesOriginalDriveLayout()
    {
        var root = Path.Combine(Path.GetTempPath(), "OsUsbToolkit_CustomDest_" + Guid.NewGuid().ToString("N"));
        var backupFolder = Path.Combine(root, "Backup_DriveD");
        var targetDriveD = Path.Combine(root, "FakeDriveD");

        Directory.CreateDirectory(Path.Combine(backupFolder, "Data", "Drive_D_Projects", "App1"));
        Directory.CreateDirectory(Path.Combine(backupFolder, "Data", "Drive_D_RootFiles"));
        Directory.CreateDirectory(Path.Combine(backupFolder, "Data", "Custom_MyTools"));
        Directory.CreateDirectory(targetDriveD);

        await File.WriteAllTextAsync(Path.Combine(backupFolder, "Data", "Drive_D_Projects", "App1", "main.cs"), "code");
        await File.WriteAllTextAsync(Path.Combine(backupFolder, "Data", "Drive_D_RootFiles", "readme.txt"), "root-doc");
        await File.WriteAllTextAsync(Path.Combine(backupFolder, "Data", "Custom_MyTools", "tool.cfg"), "cfg");

        try
        {
            var service = new BackupService();
            var (restored, failed, _) = await service.RestoreBackupAsync(
                backupFolder,
                targetUserProfileRoot: targetDriveD,
                verifySha256: false,
                restoreToCustomDestination: true);

            Assert.Equal(3, restored);
            Assert.Equal(0, failed);
            Assert.Equal("code", await File.ReadAllTextAsync(Path.Combine(targetDriveD, "Projects", "App1", "main.cs")));
            Assert.Equal("root-doc", await File.ReadAllTextAsync(Path.Combine(targetDriveD, "readme.txt")));
            Assert.Equal("cfg", await File.ReadAllTextAsync(Path.Combine(targetDriveD, "MyTools", "tool.cfg")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
