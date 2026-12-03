using System.Text.Json;
using OsUsbToolkit.Core.Models;
using OsUsbToolkit.Core.Services;
using Xunit;

namespace OsUsbToolkit.Core.Tests;

public class VentoyConfigGeneratorTests
{
    [Fact]
    public void SaveVentoyConfig_MultiOsIsos_GeneratesValidUtf8NoBomVentoyJson()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "OsUsbToolkit_VentoyTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var service = new IsoManagerService();
            var isos = new List<IsoInfo>
            {
                new()
                {
                    FileName = "Win11_24H2_x64.iso",
                    RelativeVentoyPath = "/ISO/Windows/Win11_24H2_x64.iso",
                    Category = OsCategory.Windows,
                    DetectedLabel = "[Windows] Win11 24H2 x64",
                    UseAutoUnattend = true,
                    UseWin11Bypass = true
                },
                new()
                {
                    FileName = "Win10_22H2_x64.iso",
                    RelativeVentoyPath = "/ISO/Windows/Win10_22H2_x64.iso",
                    Category = OsCategory.Windows,
                    DetectedLabel = "[Windows] Win10 22H2 x64",
                    UseAutoUnattend = true,
                    UseWin11Bypass = false
                },
                new()
                {
                    FileName = "ubuntu-24.04-desktop-amd64.iso",
                    RelativeVentoyPath = "/ISO/Linux/ubuntu-24.04-desktop-amd64.iso",
                    Category = OsCategory.Linux,
                    DetectedLabel = "[Linux] ubuntu 24.04 desktop amd64",
                    UseAutoUnattend = false
                }
            };

            var savedPath = service.SaveVentoyConfig(tempRoot, isos, enablePostInstallInjection: true);
            Assert.True(File.Exists(savedPath));

            // Verify UTF-8 without BOM
            var rawBytes = File.ReadAllBytes(savedPath);
            Assert.False(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF);

            // Verify valid JSON structure matching Ventoy schema
            var jsonText = File.ReadAllText(savedPath);
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;

            Assert.True(root.TryGetProperty("control", out _));
            Assert.True(root.TryGetProperty("menu_alias", out var aliases));
            Assert.Equal(3, aliases.GetArrayLength());

            Assert.True(root.TryGetProperty("auto_install", out var autoInstalls));
            Assert.Equal(2, autoInstalls.GetArrayLength());

            Assert.True(root.TryGetProperty("injection", out var injections));
            Assert.Equal(1, injections.GetArrayLength());
            Assert.Equal("/ISO/Windows", injections[0].GetProperty("parent").GetString());
            Assert.Equal("/ventoy/inject/win_postinstall_hook.zip", injections[0].GetProperty("archive").GetString());
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    [Theory]
    [InlineData("/ISO/Windows/Win11.iso", "Win11.iso", OsCategory.Windows)]
    [InlineData("/ISO/Windows/Win11_Enterprise_LTSC_2024_x64.iso", "Win11_Enterprise_LTSC_2024_x64.iso", OsCategory.Windows)]
    [InlineData("/ISO/Linux/ubuntu-24.04.iso", "ubuntu-24.04.iso", OsCategory.Linux)]
    [InlineData("/ISO/Rescue/HBCD_PE_x64.iso", "HBCD_PE_x64.iso", OsCategory.Rescue)]
    public void DetectCategory_IdentifiesExpectedOsCategory(string path, string fileName, OsCategory expected)
    {
        var actual = IsoManagerService.DetectCategory(path, fileName);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void BuildFriendlyLabel_LabelsWindows11LtscDistinctly()
    {
        var label = IsoManagerService.BuildFriendlyLabel("Win11_Enterprise_LTSC_2024_x64.iso", OsCategory.Windows);
        Assert.StartsWith("[Win 11 LTSC]", label);
    }
}
