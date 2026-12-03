using System.Text.Json;
using OsUsbToolkit.Core.Models;

namespace OsUsbToolkit.Core.Services;

public class CompatibilityService
{
    public List<OsProfile> LoadProfiles(string? customPath = null)
    {
        var path = customPath ?? ToolkitPathResolver.ResolveAssetPath("os_profiles.json");
        if (!File.Exists(path))
        {
            return GetFallbackProfiles();
        }

        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<List<OsProfile>>(json) ?? GetFallbackProfiles();
    }

    public List<CompatibilityResult> EvaluateAll(HardwareReport hardware, IEnumerable<OsProfile>? profiles = null)
    {
        var list = (profiles ?? LoadProfiles()).ToList();
        var results = list.Select(p => Evaluate(hardware, p)).ToList();

        return results
            .OrderByDescending(r => r.Verdict == CompatibilityVerdict.Optimal ? 3 :
                                    r.Verdict == CompatibilityVerdict.CompatibleWithNotes ? 2 :
                                    r.Verdict == CompatibilityVerdict.CompatibleWithBypass ? 1 : 0)
            .ThenByDescending(r => r.Score)
            .ThenByDescending(r => r.Profile.PriorityWeight)
            .ToList();
    }

    public CompatibilityResult Evaluate(HardwareReport hw, OsProfile profile)
    {
        var result = new CompatibilityResult { Profile = profile };
        int score = 100;
        bool hasHardFail = false;
        bool hasBypassableFail = false;
        bool hasWarning = false;

        // 1. CPU Architecture
        if (profile.Requires64Bit && !hw.Is64BitArchitecture)
        {
            hasHardFail = true;
            score -= 40;
            result.Checks.Add(new CriterionCheck
            {
                Criterion = "Kiến trúc CPU",
                Required = "64-bit (x64)",
                Actual = "32-bit (x86)",
                Status = CheckStatus.Fail,
                Note = "Hệ điều hành yêu cầu CPU 64-bit."
            });
            result.Recommendations.Add("Máy 32-bit không thể cài phiên bản 64-bit này.");
        }
        else
        {
            result.Checks.Add(new CriterionCheck
            {
                Criterion = "Kiến trúc CPU",
                Required = profile.Requires64Bit ? "64-bit" : "32/64-bit",
                Actual = hw.Is64BitArchitecture ? "64-bit" : "32-bit",
                Status = CheckStatus.Pass
            });
        }

        // 2. CPU Cores & Speed
        if (hw.CpuCores < profile.MinCpuCores)
        {
            hasHardFail = true;
            score -= 25;
            result.Checks.Add(new CriterionCheck
            {
                Criterion = "Nhân CPU",
                Required = $">= {profile.MinCpuCores} nhân",
                Actual = $"{hw.CpuCores} nhân ({hw.CpuMaxClockMhz} MHz)",
                Status = CheckStatus.Fail,
                Note = "Số nhân CPU thấp hơn yêu cầu tối thiểu."
            });
            result.Recommendations.Add($"CPU chỉ có {hw.CpuCores} nhân, nên chọn HĐH nhẹ hơn như Linux Mint XFCE.");
        }
        else
        {
            result.Checks.Add(new CriterionCheck
            {
                Criterion = "Nhân CPU",
                Required = $">= {profile.MinCpuCores} nhân",
                Actual = $"{hw.CpuCores} nhân / {hw.CpuLogicalProcessors} luồng ({hw.CpuMaxClockMhz} MHz)",
                Status = CheckStatus.Pass
            });
        }

        // 3. RAM
        if (hw.TotalRamGb < profile.MinRamGb - 0.3)
        {
            if (profile.AllowsBypass && hw.TotalRamGb >= 2.0)
            {
                hasBypassableFail = true;
                score -= 20;
                result.Checks.Add(new CriterionCheck
                {
                    Criterion = "Dung lượng RAM",
                    Required = $">= {profile.MinRamGb:F0} GB",
                    Actual = $"{hw.TotalRamGb:F1} GB",
                    Status = CheckStatus.Bypassable,
                    Note = "Thiếu RAM chuẩn; có thể bypass nhưng hiệu năng sẽ chậm."
                });
                result.Recommendations.Add("RAM thấp, nên nâng cấp RAM hoặc dùng Windows 10 / Linux Mint XFCE.");
            }
            else
            {
                hasHardFail = true;
                score -= 35;
                result.Checks.Add(new CriterionCheck
                {
                    Criterion = "Dung lượng RAM",
                    Required = $">= {profile.MinRamGb:F0} GB",
                    Actual = $"{hw.TotalRamGb:F1} GB",
                    Status = CheckStatus.Fail,
                    Note = "Không đủ RAM tối thiểu."
                });
                result.Recommendations.Add($"Cần tối thiểu {profile.MinRamGb:F0} GB RAM.");
            }
        }
        else if (hw.TotalRamGb < profile.RecommendedRamGb - 0.3)
        {
            hasWarning = true;
            score -= 10;
            result.Checks.Add(new CriterionCheck
            {
                Criterion = "Dung lượng RAM",
                Required = $"Tối thiểu {profile.MinRamGb:F0} GB (khuyên dùng {profile.RecommendedRamGb:F0} GB)",
                Actual = $"{hw.TotalRamGb:F1} GB",
                Status = CheckStatus.Warning,
                Note = "Đủ chạy nhưng sẽ mượt hơn nếu có từ " + $"{profile.RecommendedRamGb:F0} GB RAM."
            });
            result.Recommendations.Add($"Khuyến nghị nâng cấp lên {profile.RecommendedRamGb:F0} GB RAM để chạy đa nhiệm mượt hơn.");
        }
        else
        {
            result.Checks.Add(new CriterionCheck
            {
                Criterion = "Dung lượng RAM",
                Required = $">= {profile.RecommendedRamGb:F0} GB",
                Actual = $"{hw.TotalRamGb:F1} GB",
                Status = CheckStatus.Pass
            });
        }

        // 4. Storage Size & SSD
        if (hw.LargestDiskGb > 0 && hw.LargestDiskGb < profile.MinStorageGb)
        {
            hasHardFail = true;
            score -= 30;
            result.Checks.Add(new CriterionCheck
            {
                Criterion = "Dung lượng ổ cứng",
                Required = $">= {profile.MinStorageGb:F0} GB",
                Actual = $"{hw.LargestDiskGb:F0} GB",
                Status = CheckStatus.Fail,
                Note = "Ổ đĩa nhỏ hơn dung lượng tối thiểu."
            });
            result.Recommendations.Add($"Cần ổ đĩa tối thiểu {profile.MinStorageGb:F0} GB.");
        }
        else
        {
            var ssdWarning = profile.PreferSsd && hw.Disks.Count > 0 && !hw.HasSsd;
            if (ssdWarning)
            {
                hasWarning = true;
                score -= 12;
                result.Recommendations.Add("Máy đang dùng ổ HDD; cài Windows 10/11 trên HDD có thể bị 100% Disk, nên cân nhắc nâng cấp SSD hoặc dùng Linux.");
            }
            result.Checks.Add(new CriterionCheck
            {
                Criterion = "Ổ cứng lưu trữ",
                Required = profile.PreferSsd ? $">= {profile.MinStorageGb:F0} GB (nên dùng SSD)" : $">= {profile.MinStorageGb:F0} GB",
                Actual = hw.Disks.Count > 0 ? $"{hw.LargestDiskGb:F0} GB ({(hw.HasSsd ? "Có SSD" : "HDD")} / {hw.PrimaryPartitionStyle})" : "Chưa xác định",
                Status = ssdWarning ? CheckStatus.Warning : CheckStatus.Pass,
                Note = ssdWarning ? "Chưa phát hiện ổ SSD." : ""
            });
        }

        // 5. UEFI Firmware
        if (profile.RequiresUefi && hw.FirmwareMode == FirmwareTypeMode.LegacyBios)
        {
            if (profile.AllowsBypass)
            {
                hasBypassableFail = true;
                score -= 15;
                result.Checks.Add(new CriterionCheck
                {
                    Criterion = "Chuẩn Boot (UEFI/Legacy)",
                    Required = "UEFI + GPT",
                    Actual = $"Legacy BIOS ({hw.PrimaryPartitionStyle})",
                    Status = CheckStatus.Bypassable,
                    Note = "Cần chuyển BIOS sang UEFI hoặc dùng bản Windows 11 Bypass."
                });
                result.Recommendations.Add("Máy đang ở chế độ Legacy BIOS; bật UEFI trong BIOS hoặc chọn template Windows 11 Bypass.");
            }
            else
            {
                hasHardFail = true;
                score -= 25;
                result.Checks.Add(new CriterionCheck
                {
                    Criterion = "Chuẩn Boot (UEFI/Legacy)",
                    Required = "UEFI",
                    Actual = "Legacy BIOS",
                    Status = CheckStatus.Fail
                });
            }
        }
        else
        {
            var fwLabel = hw.FirmwareMode == FirmwareTypeMode.Uefi ? "UEFI"
                        : hw.FirmwareMode == FirmwareTypeMode.LegacyBios ? "Legacy BIOS" : "Unknown";
            result.Checks.Add(new CriterionCheck
            {
                Criterion = "Chuẩn Boot (UEFI/Legacy)",
                Required = profile.RequiresUefi ? "UEFI" : "UEFI hoặc Legacy",
                Actual = fwLabel,
                Status = CheckStatus.Pass
            });
        }

        // 6. Secure Boot
        if (profile.RequiresSecureBoot && hw.SecureBootEnabled == false)
        {
            if (profile.AllowsBypass)
            {
                hasBypassableFail = true;
                score -= 10;
                result.Checks.Add(new CriterionCheck
                {
                    Criterion = "Secure Boot",
                    Required = "Bật (Enabled)",
                    Actual = "Đang tắt (Disabled)",
                    Status = CheckStatus.Bypassable,
                    Note = "Bật Secure Boot trong BIOS hoặc dùng template Bypass."
                });
                result.Recommendations.Add("Secure Boot đang tắt — có thể bật trong BIOS hoặc dùng tùy chọn Bypass.");
            }
            else
            {
                hasWarning = true;
                score -= 10;
            }
        }
        else
        {
            result.Checks.Add(new CriterionCheck
            {
                Criterion = "Secure Boot",
                Required = profile.RequiresSecureBoot ? "Bật" : "Không bắt buộc",
                Actual = hw.SecureBootEnabled == true ? "Đang bật" : (hw.SecureBootEnabled == false ? "Đang tắt" : "Không xác định"),
                Status = CheckStatus.Pass
            });
        }

        // 7. TPM Version
        if (profile.MinTpmVersion == "2.0" && !hw.TpmVersion.StartsWith("2.0", StringComparison.OrdinalIgnoreCase))
        {
            if (profile.AllowsBypass)
            {
                hasBypassableFail = true;
                score -= 18;
                result.Checks.Add(new CriterionCheck
                {
                    Criterion = "Chip bảo mật TPM",
                    Required = "TPM 2.0",
                    Actual = hw.TpmVersion,
                    Status = CheckStatus.Bypassable,
                    Note = "Chưa phát hiện TPM 2.0; hãy bật Intel PTT / AMD fTPM trong BIOS hoặc dùng bản Windows 11 Bypass."
                });
                result.Recommendations.Add("Chưa có TPM 2.0 — bật fTPM/PTT trong BIOS hoặc chọn template Windows 11 Bypass.");
            }
            else
            {
                hasHardFail = true;
                score -= 30;
            }
        }
        else
        {
            result.Checks.Add(new CriterionCheck
            {
                Criterion = "Chip bảo mật TPM",
                Required = profile.MinTpmVersion == "None" ? "Không bắt buộc" : $"TPM {profile.MinTpmVersion}",
                Actual = hw.TpmVersion,
                Status = CheckStatus.Pass
            });
        }

        result.Score = Math.Clamp(score, 0, 100);

        if (hasHardFail)
        {
            result.Verdict = CompatibilityVerdict.NotRecommended;
        }
        else if (hasBypassableFail)
        {
            result.Verdict = CompatibilityVerdict.CompatibleWithBypass;
        }
        else if (hasWarning)
        {
            result.Verdict = CompatibilityVerdict.CompatibleWithNotes;
        }
        else
        {
            result.Verdict = CompatibilityVerdict.Optimal;
        }

        return result;
    }

    private static List<OsProfile> GetFallbackProfiles() => new()
    {
        new OsProfile { Id = "win11-official", Name = "Windows 11 (Chuẩn Microsoft)", Family = "Windows", MinCpuCores = 2, MinRamGb = 4, RecommendedRamGb = 8, MinStorageGb = 64, PreferSsd = true, RequiresUefi = true, RequiresSecureBoot = true, MinTpmVersion = "2.0", AllowsBypass = true, PriorityWeight = 100 },
        new OsProfile { Id = "win10-22h2", Name = "Windows 10 (22H2)", Family = "Windows", MinCpuCores = 2, MinRamGb = 2, RecommendedRamGb = 4, MinStorageGb = 32, PreferSsd = true, PriorityWeight = 90 },
        new OsProfile { Id = "ubuntu-2404-lts", Name = "Ubuntu 24.04 LTS", Family = "Linux", MinCpuCores = 2, MinRamGb = 4, RecommendedRamGb = 8, MinStorageGb = 25, PriorityWeight = 88 },
        new OsProfile { Id = "linux-mint-xfce", Name = "Linux Mint XFCE", Family = "Linux", MinCpuCores = 1, Requires64Bit = false, MinRamGb = 2, RecommendedRamGb = 4, MinStorageGb = 20, PriorityWeight = 75 }
    };
}
