using System.Xml.Linq;
using OsUsbToolkit.Core.Models;
using OsUsbToolkit.Core.Services;
using Xunit;

namespace OsUsbToolkit.Core.Tests;

public class OsResetServiceTests
{
    private readonly OsResetService _service = new();

    [Theory]
    [InlineData(OsResetMode.RemoveEverything, "doWipeMethod")]
    [InlineData(OsResetMode.RemoveEverythingCleanDrive, "doWipeProtectedMethod")]
    [InlineData(OsResetMode.KeepMyFiles, "doWipePersistUserDataMethod")]
    public void GetMdmWipeMethodName_MapsAllModesCorrectly(OsResetMode mode, string expectedMethod)
    {
        Assert.Equal(expectedMethod, OsResetService.GetMdmWipeMethodName(mode));
    }

    [Fact]
    public void ParseReagentcInfo_DetectsEnabledAndLocation()
    {
        const string sample = """
Windows Recovery Environment (Windows RE) and system reset configuration
Information:

    Windows RE status:         Enabled
    Windows RE location:       \\?\GLOBALROOT\device\harddisk0\partition4\Recovery\WindowsRE
    Boot Configuration Data (BCD) identifier: 12345678-1234-1234-1234-1234567890ab
""";

        var (isEnabled, location) = OsResetService.ParseReagentcInfo(sample);
        Assert.True(isEnabled);
        Assert.Contains(@"Recovery\WindowsRE", location);
    }

    [Fact]
    public void ParseReagentcInfo_DetectsDisabled()
    {
        const string sample = "Windows RE status:         Disabled\r\nWindows RE location:";
        var (isEnabled, location) = OsResetService.ParseReagentcInfo(sample);
        Assert.False(isEnabled);
        Assert.Equal(string.Empty, location);
    }

    [Fact]
    public void GenerateResetConfigXml_IsValidXmlWithBothResetPhases()
    {
        var xml = _service.GenerateResetConfigXml();
        var doc = XDocument.Parse(xml);

        Assert.NotNull(doc.Root);
        Assert.Equal("Reset", doc.Root!.Name.LocalName);
        Assert.Contains("BasicReset_AfterImageApply", xml);
        Assert.Contains("FactoryReset_AfterImageApply", xml);
        Assert.Contains("ApplyAutoOobe.cmd", xml);
    }

    [Fact]
    public void GeneratePostResetUnattendXml_RemoveEverything_ProducesValidXmlWithLocalAdminAndAutoLogon()
    {
        var options = new OsResetOptions
        {
            Mode = OsResetMode.RemoveEverything,
            AutomateOobe = true,
            LocalAccountName = "HungAdmin",
            LocalAccountPassword = "P@ss&<123>",
            ComputerName = "MY-PC-01",
            TimeZone = "SE Asia Standard Time",
            UiLocale = "en-US",
            BypassMicrosoftAccount = true,
            AutoLaunchPostInstallToolkit = true
        };

        var xml = _service.GeneratePostResetUnattendXml(options);
        var doc = XDocument.Parse(xml);

        Assert.NotNull(doc.Root);
        Assert.Equal("unattend", doc.Root!.Name.LocalName);
        Assert.Contains("BypassNRO", xml);
        Assert.Contains("<ComputerName>MY-PC-01</ComputerName>", xml);
        Assert.Contains("<Name>HungAdmin</Name>", xml);
        Assert.Contains("<AutoLogon>", xml);
        Assert.Contains("P@ss&amp;&lt;123&gt;", xml);
        Assert.Contains("--mode=postinstall", xml);
    }

    [Fact]
    public void GeneratePostResetUnattendXml_KeepMyFiles_OmitsLocalAccountCreation()
    {
        var options = new OsResetOptions
        {
            Mode = OsResetMode.KeepMyFiles,
            AutomateOobe = true,
            BypassMicrosoftAccount = true,
            AutoLaunchPostInstallToolkit = false
        };

        var xml = _service.GeneratePostResetUnattendXml(options);
        var doc = XDocument.Parse(xml);

        Assert.NotNull(doc.Root);
        Assert.DoesNotContain("<UserAccounts>", xml);
        Assert.DoesNotContain("<AutoLogon>", xml);
        Assert.DoesNotContain("--mode=postinstall", xml);
        Assert.Contains("<SkipMachineOOBE>true</SkipMachineOOBE>", xml);
    }

    [Fact]
    public void GenerateRemoteWipeTriggerScript_ContainsExpectedCimCallAndMethod()
    {
        var script = _service.GenerateRemoteWipeTriggerScript(OsResetMode.RemoveEverythingCleanDrive, @"C:\Temp\wipe.log");

        Assert.Contains(@"root\cimv2\mdm\dmmap", script);
        Assert.Contains("MDM_RemoteWipe", script);
        Assert.Contains("doWipeProtectedMethod", script);
        Assert.Contains(@"C:\Temp\wipe.log", script);
    }

    [Fact]
    public void StageAndCleanupPostResetAutomation_PreservesAndRestoresExistingOemResetConfig()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"osusb_reset_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var existingOemConfig = Path.Combine(tempDir, "ResetConfig.xml");
            const string originalContent = "<Reset><!-- Vendor OEM Config --></Reset>";
            File.WriteAllText(existingOemConfig, originalContent);

            var staged = _service.StagePostResetAutomation(new OsResetOptions(), tempDir);
            Assert.True(staged.BackedUpExistingResetConfig);
            Assert.True(File.Exists(staged.ResetConfigPath));
            Assert.True(File.Exists(staged.ApplyScriptPath));
            Assert.True(File.Exists(staged.UnattendPath));
            Assert.True(File.Exists(staged.SetupCompletePath));
            Assert.Contains("ApplyAutoOobe.cmd", File.ReadAllText(staged.ResetConfigPath));

            var cleaned = _service.CleanupStagedAutomation(tempDir);
            Assert.True(cleaned);
            Assert.False(File.Exists(staged.ApplyScriptPath));
            Assert.False(File.Exists(staged.UnattendPath));
            Assert.False(File.Exists(staged.SetupCompletePath));
            Assert.True(File.Exists(existingOemConfig));
            Assert.Equal(originalContent, File.ReadAllText(existingOemConfig));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void Sanitizers_HandleInvalidCharactersAndLengths()
    {
        Assert.Equal("Admin", OsResetService.SanitizeAccountName("   "));
        Assert.Equal("MyUser", OsResetService.SanitizeAccountName("My/User:*?"));
        Assert.Equal("WORKSTATION-1", OsResetService.SanitizeComputerName("--WORKSTATION-1--"));
        Assert.Equal(15, OsResetService.SanitizeComputerName("ABCDEFGHIJKLMNOPQRST").Length);
    }
}
