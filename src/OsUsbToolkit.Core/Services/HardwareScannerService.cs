using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using OsUsbToolkit.Core.Models;

namespace OsUsbToolkit.Core.Services;

public class HardwareScannerService
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFirmwareType(out uint firmwareType);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    public Task<HardwareReport> ScanAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Scan(cancellationToken), cancellationToken);
    }

    public HardwareReport Scan(CancellationToken cancellationToken = default)
    {
        var report = new HardwareReport
        {
            ScannedAtUtc = DateTime.UtcNow,
            MachineName = Environment.MachineName,
            Is64BitArchitecture = Environment.Is64BitOperatingSystem
        };

        ScanOsInfo(report);
        cancellationToken.ThrowIfCancellationRequested();

        ScanCpu(report);
        ScanRam(report);
        ScanGpu(report);
        ScanFirmwareAndSecurity(report);
        cancellationToken.ThrowIfCancellationRequested();

        ScanStorage(report);
        ScanNetworkAdapters(report);

        return report;
    }

    private static void ScanOsInfo(HardwareReport report)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Caption, Version, OSArchitecture FROM Win32_OperatingSystem");
            using var results = searcher.Get();
            foreach (ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    var caption = obj["Caption"]?.ToString()?.Trim() ?? "Windows";
                    var version = obj["Version"]?.ToString()?.Trim() ?? "";
                    var arch = obj["OSArchitecture"]?.ToString()?.Trim() ?? "";
                    report.CurrentOs = $"{caption} ({version} {arch})".Trim();
                    if (arch.Contains("64", StringComparison.OrdinalIgnoreCase))
                    {
                        report.Is64BitArchitecture = true;
                    }
                    break;
                }
            }
        }
        catch
        {
            report.CurrentOs = RuntimeInformation.OSDescription;
        }
    }

    private static void ScanCpu(HardwareReport report)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, AddressWidth FROM Win32_Processor");
            using var results = searcher.Get();
            foreach (ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    report.CpuName = obj["Name"]?.ToString()?.Trim() ?? "Unknown CPU";
                    report.CpuCores += Convert.ToInt32(obj["NumberOfCores"] ?? 0);
                    report.CpuLogicalProcessors += Convert.ToInt32(obj["NumberOfLogicalProcessors"] ?? 0);
                    var clock = Convert.ToInt32(obj["MaxClockSpeed"] ?? 0);
                    if (clock > report.CpuMaxClockMhz) report.CpuMaxClockMhz = clock;
                    var width = Convert.ToInt32(obj["AddressWidth"] ?? 64);
                    if (width >= 64) report.Is64BitArchitecture = true;
                }
            }
        }
        catch
        {
            // Fallback below using Registry & Environment (works in bare WinPE without WMI)
        }

        if (string.IsNullOrWhiteSpace(report.CpuName) || report.CpuName == "Unknown CPU")
        {
            try
            {
                using var cpuKey = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                if (cpuKey != null)
                {
                    var name = cpuKey.GetValue("ProcessorNameString")?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(name)) report.CpuName = name;
                    if (report.CpuMaxClockMhz == 0 && cpuKey.GetValue("~MHz") is int mhz)
                    {
                        report.CpuMaxClockMhz = mhz;
                    }
                }
            }
            catch
            {
                // Ignore
            }
        }

        if (report.CpuLogicalProcessors <= 0) report.CpuLogicalProcessors = Environment.ProcessorCount;
        if (report.CpuCores <= 0) report.CpuCores = Environment.ProcessorCount;
    }

    private static void ScanRam(HardwareReport report)
    {
        try
        {
            var memStatus = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref memStatus))
            {
                report.TotalRamGb = Math.Round(memStatus.ullTotalPhys / (1024.0 * 1024.0 * 1024.0), 2);
                report.AvailableRamGb = Math.Round(memStatus.ullAvailPhys / (1024.0 * 1024.0 * 1024.0), 2);
                if (report.TotalRamGb > 0) return;
            }
        }
        catch
        {
            // Fallback to WMI
        }

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem");
            using var results = searcher.Get();
            foreach (ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    var totalKb = Convert.ToDouble(obj["TotalVisibleMemorySize"] ?? 0);
                    var freeKb = Convert.ToDouble(obj["FreePhysicalMemory"] ?? 0);
                    report.TotalRamGb = Math.Round(totalKb / (1024.0 * 1024.0), 2);
                    report.AvailableRamGb = Math.Round(freeKb / (1024.0 * 1024.0), 2);
                    break;
                }
            }
        }
        catch
        {
            // Keep default 0
        }
    }

    private static void ScanGpu(HardwareReport report)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            using var results = searcher.Get();
            foreach (ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    var name = obj["Name"]?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        report.Gpus.Add(name);
                    }
                }
            }
        }
        catch
        {
            // Fallback to Display Adapter registry class
        }

        if (report.Gpus.Count == 0)
        {
            try
            {
                using var displayClass = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
                if (displayClass != null)
                {
                    foreach (var subName in displayClass.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)))
                    {
                        using var adapterKey = displayClass.OpenSubKey(subName);
                        var desc = adapterKey?.GetValue("DriverDesc")?.ToString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(desc) && !report.Gpus.Contains(desc))
                        {
                            report.Gpus.Add(desc);
                        }
                    }
                }
            }
            catch
            {
                // Ignore
            }
        }
    }

    private static void ScanFirmwareAndSecurity(HardwareReport report)
    {
        // 1. UEFI vs Legacy BIOS
        try
        {
            if (GetFirmwareType(out uint fwType))
            {
                report.FirmwareMode = fwType switch
                {
                    1 => FirmwareTypeMode.LegacyBios,
                    2 => FirmwareTypeMode.Uefi,
                    _ => FirmwareTypeMode.Unknown
                };
            }
        }
        catch
        {
            report.FirmwareMode = FirmwareTypeMode.Unknown;
        }

        // 2. Secure Boot state from registry
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
            if (key != null)
            {
                var val = key.GetValue("UEFISecureBootEnabled");
                if (val != null)
                {
                    report.SecureBootEnabled = Convert.ToInt32(val) == 1;
                }
            }
            else if (report.FirmwareMode == FirmwareTypeMode.LegacyBios)
            {
                report.SecureBootEnabled = false;
            }
        }
        catch
        {
            report.SecureBootEnabled = null;
        }

        // 3. TPM Version via WMI Security namespace (requires Admin for full info)
        try
        {
            var scope = new ManagementScope(@"\\.\root\CIMV2\Security\MicrosoftTpm");
            scope.Connect();
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT SpecVersion, IsEnabled_InitialValue, IsActivated_InitialValue FROM Win32_Tpm"));
            using var results = searcher.Get();
            foreach (ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    report.TpmPresent = true;
                    report.TpmEnabled = Convert.ToBoolean(obj["IsEnabled_InitialValue"] ?? true);
                    var spec = obj["SpecVersion"]?.ToString() ?? "";
                    if (spec.StartsWith("2.0", StringComparison.OrdinalIgnoreCase))
                    {
                        report.TpmVersion = "2.0";
                    }
                    else if (spec.StartsWith("1.2", StringComparison.OrdinalIgnoreCase))
                    {
                        report.TpmVersion = "1.2";
                    }
                    else if (!string.IsNullOrWhiteSpace(spec))
                    {
                        report.TpmVersion = spec.Split(',')[0].Trim();
                    }
                    break;
                }
            }
        }
        catch
        {
            // Fallback 1: Check ACPI\MSFT0101 (standard TPM 2.0 device key in registry - works without Admin/WMI)
            try
            {
                using var acpiTpm2 = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\ACPI\MSFT0101");
                if (acpiTpm2 != null && acpiTpm2.SubKeyCount > 0)
                {
                    report.TpmPresent = true;
                    report.TpmEnabled = true;
                    report.TpmVersion = "2.0";
                    return;
                }
            }
            catch
            {
                // Continue fallback
            }

            // Fallback 2: Check PnP device via WMI
            try
            {
                using var pnp = new ManagementObjectSearcher("SELECT Name FROM Win32_PnPEntity WHERE Name LIKE '%Trusted Platform Module%'");
                using var pnpResults = pnp.Get();
                foreach (ManagementBaseObject obj in pnpResults)
                {
                    using (obj)
                    {
                        var name = obj["Name"]?.ToString() ?? "";
                        report.TpmPresent = true;
                        report.TpmEnabled = true;
                        report.TpmVersion = name.Contains("2.0") ? "2.0" : (name.Contains("1.2") ? "1.2" : "Present");
                        break;
                    }
                }
            }
            catch
            {
                report.TpmVersion = "None";
            }
        }
    }

    private static void ScanStorage(HardwareReport report)
    {
        var mediaTypesByNumber = new Dictionary<int, (string MediaType, string BusType)>();

        // Query MSFT_PhysicalDisk for SSD vs HDD and BusType (NVMe/SATA)
        try
        {
            var storageScope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            storageScope.Connect();

            using var physSearcher = new ManagementObjectSearcher(storageScope, new ObjectQuery("SELECT DeviceId, MediaType, BusType FROM MSFT_PhysicalDisk"));
            using (var physResults = physSearcher.Get())
            foreach (ManagementBaseObject obj in physResults)
            {
                using (obj)
                {
                    if (!int.TryParse(obj["DeviceId"]?.ToString(), out int id)) continue;
                    var mediaCode = Convert.ToUInt16(obj["MediaType"] ?? 0);
                    var busCode = Convert.ToUInt16(obj["BusType"] ?? 0);

                    var mediaStr = mediaCode switch
                    {
                        3 => "HDD",
                        4 => "SSD",
                        5 => "SCM",
                        _ => "Unknown"
                    };
                    var busStr = busCode switch
                    {
                        7 => "USB",
                        11 => "SATA",
                        17 => "NVMe",
                        _ => $"Bus({busCode})"
                    };
                    if (busStr == "NVMe" && mediaStr == "Unknown") mediaStr = "SSD";
                    mediaTypesByNumber[id] = (mediaStr, busStr);
                }
            }

            using var diskSearcher = new ManagementObjectSearcher(storageScope, new ObjectQuery("SELECT Number, FriendlyName, Size, PartitionStyle, IsBoot, IsSystem, BusType FROM MSFT_Disk"));
            using (var diskResults = diskSearcher.Get())
            foreach (ManagementBaseObject obj in diskResults)
            {
                using (obj)
                {
                    var busCode = Convert.ToUInt16(obj["BusType"] ?? 0);
                    if (busCode == 7) continue; // Skip USB removable disks when evaluating internal target OS storage

                    var num = Convert.ToInt32(obj["Number"] ?? 0);
                    var sizeBytes = Convert.ToDouble(obj["Size"] ?? 0);
                    var partCode = Convert.ToUInt16(obj["PartitionStyle"] ?? 0);
                    var partStyle = partCode switch
                    {
                        1 => "MBR",
                        2 => "GPT",
                        _ => "RAW"
                    };

                    var (mediaType, busType) = mediaTypesByNumber.TryGetValue(num, out var m)
                        ? m
                        : ("Unknown", busCode == 17 ? "NVMe" : "Internal");

                    report.Disks.Add(new DiskInfo
                    {
                        DiskNumber = num,
                        Model = obj["FriendlyName"]?.ToString()?.Trim() ?? $"Disk {num}",
                        SizeGb = Math.Round(sizeBytes / (1024.0 * 1024.0 * 1024.0), 1),
                        MediaType = mediaType,
                        BusType = busType,
                        PartitionStyle = partStyle,
                        IsSystemDisk = Convert.ToBoolean(obj["IsBoot"] ?? false) || Convert.ToBoolean(obj["IsSystem"] ?? false)
                    });
                }
            }
        }
        catch
        {
            // Fallback to Win32_DiskDrive
            try
            {
                using var searcher = new ManagementObjectSearcher("SELECT Index, Model, Size, InterfaceType FROM Win32_DiskDrive");
                using var results = searcher.Get();
                foreach (ManagementBaseObject obj in results)
                {
                    using (obj)
                    {
                        var iface = obj["InterfaceType"]?.ToString() ?? "";
                        if (iface.Equals("USB", StringComparison.OrdinalIgnoreCase)) continue;
                        var sizeBytes = Convert.ToDouble(obj["Size"] ?? 0);
                        report.Disks.Add(new DiskInfo
                        {
                            DiskNumber = Convert.ToInt32(obj["Index"] ?? 0),
                            Model = obj["Model"]?.ToString()?.Trim() ?? "Disk",
                            SizeGb = Math.Round(sizeBytes / (1024.0 * 1024.0 * 1024.0), 1),
                            MediaType = "Unknown",
                            BusType = iface,
                            PartitionStyle = "Unknown"
                        });
                    }
                }
            }
            catch
            {
                // Ignore
            }
        }

        // Logical Volumes
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
                report.Volumes.Add(new VolumeInfo
                {
                    DriveLetter = drive.Name,
                    Label = drive.VolumeLabel,
                    FileSystem = drive.DriveFormat,
                    TotalGb = Math.Round(drive.TotalSize / (1024.0 * 1024.0 * 1024.0), 1),
                    FreeGb = Math.Round(drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 1)
                });
            }
            catch
            {
                // Ignore
            }
        }

        // Fallback if WMI storage queries were restricted (e.g. bare WinPE)
        if (report.Disks.Count == 0 && report.Volumes.Count > 0)
        {
            double totalFixedGb = Math.Round(report.Volumes.Sum(v => v.TotalGb), 1);
            report.Disks.Add(new DiskInfo
            {
                DiskNumber = 0,
                Model = $"Internal Storage ({report.Volumes.Count} phân vùng)",
                SizeGb = totalFixedGb,
                MediaType = "SSD/Internal",
                PartitionStyle = report.FirmwareMode == FirmwareTypeMode.Uefi ? "GPT" : "MBR",
                IsSystemDisk = true
            });
        }
    }

    private static void ScanNetworkAdapters(HardwareReport report)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, PNPDeviceID, NetEnabled, Status FROM Win32_NetworkAdapter WHERE PhysicalAdapter = True");
            using var results = searcher.Get();
            foreach (ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    var name = obj["Name"]?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    report.NetworkAdapters.Add(new NetworkAdapterHardware
                    {
                        Name = name,
                        PnpDeviceId = obj["PNPDeviceID"]?.ToString() ?? "",
                        IsEnabled = Convert.ToBoolean(obj["NetEnabled"] ?? false),
                        Status = obj["Status"]?.ToString() ?? "Unknown"
                    });
                }
            }
        }
        catch
        {
            // Ignore
        }
    }
}
