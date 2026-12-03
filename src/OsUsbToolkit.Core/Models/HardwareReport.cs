namespace OsUsbToolkit.Core.Models;

public enum FirmwareTypeMode
{
    Unknown,
    LegacyBios,
    Uefi
}

public class DiskInfo
{
    public int DiskNumber { get; set; }
    public string Model { get; set; } = string.Empty;
    public double SizeGb { get; set; }
    public string MediaType { get; set; } = "Unknown"; // SSD, HDD, NVMe, Unknown
    public string PartitionStyle { get; set; } = "Unknown"; // GPT, MBR, RAW
    public string BusType { get; set; } = string.Empty;
    public bool IsSystemDisk { get; set; }

    public string Summary => $"Disk {DiskNumber}: {Model} ({SizeGb:F0} GB | {MediaType} | {PartitionStyle})";
}

public class VolumeInfo
{
    public string DriveLetter { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string FileSystem { get; set; } = string.Empty;
    public double TotalGb { get; set; }
    public double FreeGb { get; set; }
}

public class NetworkAdapterHardware
{
    public string Name { get; set; } = string.Empty;
    public string PnpDeviceId { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    public string Status { get; set; } = string.Empty;
}

public class HardwareReport
{
    public DateTime ScannedAtUtc { get; set; } = DateTime.UtcNow;
    public string MachineName { get; set; } = Environment.MachineName;
    public string CurrentOs { get; set; } = string.Empty;

    // CPU
    public string CpuName { get; set; } = "Unknown CPU";
    public int CpuCores { get; set; }
    public int CpuLogicalProcessors { get; set; }
    public int CpuMaxClockMhz { get; set; }
    public bool Is64BitArchitecture { get; set; } = Environment.Is64BitOperatingSystem;

    // RAM
    public double TotalRamGb { get; set; }
    public double AvailableRamGb { get; set; }

    // GPU
    public List<string> Gpus { get; set; } = new();

    // Firmware & Security
    public FirmwareTypeMode FirmwareMode { get; set; } = FirmwareTypeMode.Unknown;
    public bool? SecureBootEnabled { get; set; }
    public string TpmVersion { get; set; } = "None"; // "2.0", "1.2", "None", "Unknown"
    public bool TpmPresent { get; set; }
    public bool TpmEnabled { get; set; }

    // Storage
    public List<DiskInfo> Disks { get; set; } = new();
    public List<VolumeInfo> Volumes { get; set; } = new();

    // Network
    public List<NetworkAdapterHardware> NetworkAdapters { get; set; } = new();

    public bool HasSsd => Disks.Any(d =>
        d.MediaType.Contains("SSD", StringComparison.OrdinalIgnoreCase) ||
        d.BusType.Contains("NVMe", StringComparison.OrdinalIgnoreCase));

    public double LargestDiskGb => Disks.Count > 0 ? Disks.Max(d => d.SizeGb) : 0;

    public string PrimaryPartitionStyle =>
        Disks.FirstOrDefault(d => d.IsSystemDisk)?.PartitionStyle
        ?? Disks.FirstOrDefault()?.PartitionStyle
        ?? "Unknown";

    public string GpuSummary => Gpus.Count > 0 ? string.Join(" / ", Gpus) : "Chưa nhận diện GPU";
}
