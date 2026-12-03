using System.ComponentModel;

namespace OsUsbToolkit.Core.Models;

public class BackupSourceItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; set; } = string.Empty;
    public string SourcePath { get; set; } = string.Empty;
    public string Category { get; set; } = "UserData";

    private bool _isSelected = true;
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }

    public long EstimatedBytes { get; set; }
    public int EstimatedFiles { get; set; }
    public bool Exists => Directory.Exists(SourcePath) || File.Exists(SourcePath);

    public string SizeFormatted => FormatBytes(EstimatedBytes);
    public string FilesFormatted => $"{EstimatedFiles:N0} tệp";

    public static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        if (bytes >= 1024L) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes} B";
    }
}

public class BackupFileEntry
{
    public string Category { get; set; } = string.Empty;
    public string OriginalPath { get; set; } = string.Empty;
    public string RelativeBackupPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}

public class BackupManifest
{
    public string BackupId { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string SourceMachineName { get; set; } = Environment.MachineName;
    public string SourceUserName { get; set; } = Environment.UserName;
    public long TotalBytes { get; set; }
    public int TotalFiles { get; set; }
    public int SkippedFiles { get; set; }
    public bool IncludesWifiProfiles { get; set; }
    public bool IncludesExportedDrivers { get; set; }
    public List<BackupFileEntry> Files { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public class BackupProgress
{
    public string CurrentFile { get; set; } = string.Empty;
    public int ProcessedFiles { get; set; }
    public int TotalFiles { get; set; }
    public long ProcessedBytes { get; set; }
    public long TotalBytes { get; set; }
    public string StatusMessage { get; set; } = string.Empty;

    public double Percentage => TotalBytes > 0
        ? Math.Min(100.0, (ProcessedBytes * 100.0) / TotalBytes)
        : (TotalFiles > 0 ? Math.Min(100.0, (ProcessedFiles * 100.0) / TotalFiles) : 0);
}
