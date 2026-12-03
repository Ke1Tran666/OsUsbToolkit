using System.IO.Compression;
using System.Xml.Linq;
using OsUsbToolkit.Core.Services;
using Xunit;

namespace OsUsbToolkit.Core.Tests;

public class UnattendGeneratorTests
{
    private readonly UnattendGeneratorService _service = new();

    [Fact]
    public void GenerateWindowsUnattendXml_WithBypass_ProducesValidXmlWithLabConfigAndHook()
    {
        var xml = _service.GenerateWindowsUnattendXml(bypassWin11Requirements: true, enablePostInstallHook: true);

        var doc = XDocument.Parse(xml);
        Assert.NotNull(doc.Root);
        Assert.Equal("unattend", doc.Root!.Name.LocalName);
        Assert.Contains("BypassTPMCheck", xml);
        Assert.Contains("BypassSecureBootCheck", xml);
        Assert.Contains("BypassRAMCheck", xml);
        Assert.Contains("BypassNRO", xml);
        Assert.Contains("--mode=postinstall", xml);
    }

    [Fact]
    public void GenerateWindowsUnattendXml_WithoutBypass_OmitsLabConfigKeys()
    {
        var xml = _service.GenerateWindowsUnattendXml(bypassWin11Requirements: false, enablePostInstallHook: true);

        var doc = XDocument.Parse(xml);
        Assert.NotNull(doc.Root);
        Assert.DoesNotContain("BypassTPMCheck", xml);
        Assert.Contains("--mode=postinstall", xml);
    }

    [Fact]
    public void CreateWindowsInjectionArchive_ContainsVentoyAutoRunAndSetupCompleteCmd()
    {
        var tempZip = Path.Combine(Path.GetTempPath(), $"win_inject_{Guid.NewGuid():N}.zip");
        try
        {
            _service.CreateWindowsInjectionArchive(tempZip);
            Assert.True(File.Exists(tempZip));

            using var archive = ZipFile.OpenRead(tempZip);
            var entries = archive.Entries.Select(e => e.FullName).ToList();

            Assert.Contains("VentoyAutoRun.bat", entries);
            Assert.Contains("$OEM$/$$/Setup/Scripts/SetupComplete.cmd", entries);
        }
        finally
        {
            if (File.Exists(tempZip)) File.Delete(tempZip);
        }
    }
}
