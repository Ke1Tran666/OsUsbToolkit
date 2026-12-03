using OsUsbToolkit.Core.Models;
using OsUsbToolkit.Core.Services;
using Xunit;

namespace OsUsbToolkit.Core.Tests;

public class CompatibilityServiceTests
{
    private readonly CompatibilityService _service = new();

    [Fact]
    public void EvaluateAll_ModernPcWithTpm2AndUefi_RatesWindows11OfficialAsOptimal()
    {
        var hw = new HardwareReport
        {
            CpuName = "Intel Core i7-13700H",
            CpuCores = 14,
            CpuLogicalProcessors = 20,
            CpuMaxClockMhz = 5000,
            Is64BitArchitecture = true,
            TotalRamGb = 16,
            FirmwareMode = FirmwareTypeMode.Uefi,
            SecureBootEnabled = true,
            TpmVersion = "2.0",
            TpmPresent = true,
            TpmEnabled = true,
            Disks = new List<DiskInfo>
            {
                new() { DiskNumber = 0, Model = "NVMe SSD", SizeGb = 512, MediaType = "SSD", BusType = "NVMe", PartitionStyle = "GPT", IsSystemDisk = true }
            }
        };

        var results = _service.EvaluateAll(hw);
        var win11 = results.First(r => r.Profile.Id == "win11-official");
        var win11Ltsc = results.First(r => r.Profile.Id == "win11-ltsc-2024");

        Assert.Equal(CompatibilityVerdict.Optimal, win11.Verdict);
        Assert.Equal(CompatibilityVerdict.Optimal, win11Ltsc.Verdict);
        Assert.Equal(100, win11.Score);
        Assert.Equal("win11-official", results[0].Profile.Id);
    }

    [Fact]
    public void Evaluate_LegacyPcWithoutTpm_MarksWindows11AsBypassable()
    {
        var hw = new HardwareReport
        {
            CpuCores = 4,
            CpuLogicalProcessors = 8,
            CpuMaxClockMhz = 3200,
            Is64BitArchitecture = true,
            TotalRamGb = 8,
            FirmwareMode = FirmwareTypeMode.LegacyBios,
            SecureBootEnabled = false,
            TpmVersion = "None",
            Disks = new List<DiskInfo>
            {
                new() { DiskNumber = 0, Model = "SATA SSD", SizeGb = 256, MediaType = "SSD", PartitionStyle = "MBR", IsSystemDisk = true }
            }
        };

        var profiles = _service.LoadProfiles();
        var win11Official = profiles.First(p => p.Id == "win11-official");
        var result = _service.Evaluate(hw, win11Official);

        Assert.Equal(CompatibilityVerdict.CompatibleWithBypass, result.Verdict);
        Assert.Contains(result.Checks, c => c.Criterion.Contains("TPM") && c.Status == CheckStatus.Bypassable);
        Assert.Contains(result.Checks, c => c.Criterion.Contains("UEFI") && c.Status == CheckStatus.Bypassable);
    }

    [Fact]
    public void EvaluateAll_OldLowRamHddPc_RecommendsLightLinuxOverWindows11()
    {
        var hw = new HardwareReport
        {
            CpuCores = 2,
            CpuLogicalProcessors = 2,
            CpuMaxClockMhz = 1600,
            Is64BitArchitecture = true,
            TotalRamGb = 2.0,
            FirmwareMode = FirmwareTypeMode.LegacyBios,
            SecureBootEnabled = false,
            TpmVersion = "None",
            Disks = new List<DiskInfo>
            {
                new() { DiskNumber = 0, Model = "Old HDD", SizeGb = 120, MediaType = "HDD", PartitionStyle = "MBR", IsSystemDisk = true }
            }
        };

        var results = _service.EvaluateAll(hw);
        var mint = results.First(r => r.Profile.Id == "linux-mint-xfce");
        var win11 = results.First(r => r.Profile.Id == "win11-official");

        Assert.True(mint.Score > win11.Score);
        Assert.Equal(CompatibilityVerdict.CompatibleWithNotes, mint.Verdict);
    }
}
