using OsUsbToolkit.Core.Models;
using OsUsbToolkit.Core.Services;
using Xunit;

namespace OsUsbToolkit.Core.Tests;

public class SoftwareCatalogTests
{
    [Fact]
    public void LoadCatalog_ContainsValidEssentialSoftwareItems()
    {
        var service = new SoftwareInstallerService();
        var catalog = service.LoadCatalog();

        Assert.NotEmpty(catalog);
        Assert.Contains(catalog, s => s.Id == "google-chrome");
        Assert.Contains(catalog, s => s.Id == "wps-office" && s.WingetId == "Kingsoft.WPSOffice");
        Assert.Contains(catalog, s => s.Id == "7zip");
        Assert.Contains(catalog, s => s.Id == "evkey");
        Assert.All(catalog, item =>
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Id));
            Assert.False(string.IsNullOrWhiteSpace(item.Name));
            Assert.False(string.IsNullOrWhiteSpace(item.WingetId));
        });
    }

    [Fact]
    public void BuildWingetInstallArguments_FormatsSilentExactFlags()
    {
        var item = new SoftwareItem { Id = "7zip", Name = "7-Zip", WingetId = "7zip.7zip" };
        var args = SoftwareInstallerService.BuildWingetInstallArguments(item);

        Assert.Contains("--id \"7zip.7zip\"", args);
        Assert.Contains("--silent", args);
        Assert.Contains("--accept-package-agreements", args);
        Assert.Contains("--accept-source-agreements", args);
    }

    [Fact]
    public void ResolveOfflineInstallerPath_FindsFileWhenPresent()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "OsUsbToolkit_AppTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var fakeExe = Path.Combine(tempDir, "7z-x64.exe");
        File.WriteAllText(fakeExe, "dummy");

        try
        {
            var item = new SoftwareItem { Id = "7zip", OfflineRelativePath = "7z-x64.exe" };
            var found = SoftwareInstallerService.ResolveOfflineInstallerPath(item, tempDir);
            Assert.Equal(fakeExe, found);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void MatchInstalledSoftware_DetectsInstalledAppsAndVersionsFromRegistryEntries()
    {
        var items = new List<SoftwareItem>
        {
            new() { Id = "google-chrome", Name = "Google Chrome", DetectDisplayNames = new List<string> { "Google Chrome" } },
            new() { Id = "wps-office", Name = "WPS Office", DetectDisplayNames = new List<string> { "WPS Office" } },
            new() { Id = "vlc", Name = "VLC Media Player", DetectDisplayNames = new List<string> { "VLC media player" } }
        };

        var fakeRegistry = new List<(string DisplayName, string? Version)>
        {
            ("Google Chrome", "131.0.6778.86"),
            ("WPS Office (12.2.0.17115)", "12.2.0.17115")
        };

        var detections = SoftwareInstallerService.MatchInstalledSoftware(items, fakeRegistry, checkFileSystem: false);

        Assert.True(detections["google-chrome"].IsInstalled);
        Assert.Equal("131.0.6778.86", detections["google-chrome"].DetectedVersion);
        Assert.True(detections["wps-office"].IsInstalled);
        Assert.False(detections["vlc"].IsInstalled);
    }
}
