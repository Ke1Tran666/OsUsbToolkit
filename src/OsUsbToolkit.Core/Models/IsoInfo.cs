namespace OsUsbToolkit.Core.Models;

public enum OsCategory
{
    Windows,
    Linux,
    Rescue,
    Other
}

public class IsoInfo
{
    public string FileName { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public string RelativeVentoyPath { get; set; } = string.Empty; // e.g. /ISO/Windows/Win11.iso
    public OsCategory Category { get; set; } = OsCategory.Other;
    public string DetectedLabel { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public DateTime LastModified { get; set; }
    public bool UseAutoUnattend { get; set; } = true;
    public bool UseWin11Bypass { get; set; }

    public double SizeGb => SizeBytes / (1024.0 * 1024.0 * 1024.0);
    public string SizeFormatted => SizeGb >= 1.0
        ? $"{SizeGb:F2} GB"
        : $"{SizeBytes / (1024.0 * 1024.0):F0} MB";
}

public class UsbDriveInfo
{
    public int DiskNumber { get; set; }
    public string DriveLetter { get; set; } = string.Empty; // e.g. "E:\"
    public string VolumeLabel { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string FileSystem { get; set; } = string.Empty;
    public long TotalBytes { get; set; }
    public long FreeBytes { get; set; }
    public bool HasVentoy { get; set; }
    public bool HasToolkitInitialized { get; set; }
    public string SerialNumber { get; set; } = string.Empty;

    public double TotalGb => TotalBytes / (1024.0 * 1024.0 * 1024.0);
    public double FreeGb => FreeBytes / (1024.0 * 1024.0 * 1024.0);

    public string DisplayName =>
        $"{DriveLetter} [{(string.IsNullOrWhiteSpace(VolumeLabel) ? "USB Drive" : VolumeLabel)}] - {Model} ({TotalGb:F1} GB, trống {FreeGb:F1} GB)"
        + (HasVentoy ? " [Ventoy]" : "");
}
