using System.Text.Json.Serialization;

namespace OsUsbToolkit.Core.Models;

public enum IsoDownloadKind
{
    DirectIso,
    DirectoryResolve,
    MicrosoftPortal,
    MicrosoftTool
}

public class IsoDownloadCatalogItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public OsCategory Category { get; set; } = OsCategory.Linux;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("architecture")]
    public string Architecture { get; set; } = "x64";

    [JsonPropertyName("estimatedSizeGb")]
    public double EstimatedSizeGb { get; set; }

    [JsonPropertyName("downloadKind")]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public IsoDownloadKind DownloadKind { get; set; } = IsoDownloadKind.DirectIso;

    [JsonPropertyName("downloadUrl")]
    public string DownloadUrl { get; set; } = string.Empty;

    [JsonPropertyName("directoryIndexUrl")]
    public string DirectoryIndexUrl { get; set; } = string.Empty;

    [JsonPropertyName("isoFilenamePattern")]
    public string IsoFilenamePattern { get; set; } = string.Empty;

    [JsonPropertyName("checksumFileUrl")]
    public string ChecksumFileUrl { get; set; } = string.Empty;

    [JsonPropertyName("officialPageUrl")]
    public string OfficialPageUrl { get; set; } = string.Empty;

    [JsonPropertyName("suggestedFileName")]
    public string SuggestedFileName { get; set; } = string.Empty;

    [JsonPropertyName("localFilePattern")]
    public string LocalFilePattern { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    public string SizeLabel => EstimatedSizeGb > 0 ? $"~{EstimatedSizeGb:F1} GB" : "Tùy phiên bản";

    public string MethodBadge => DownloadKind switch
    {
        IsoDownloadKind.DirectIso => "Tải trực tiếp vào USB",
        IsoDownloadKind.DirectoryResolve => "Tự chọn bản mới nhất & Tải",
        IsoDownloadKind.MicrosoftPortal => "Cổng chính chủ Microsoft",
        IsoDownloadKind.MicrosoftTool => "Media Creation Tool chính chủ",
        _ => "Tải trực tiếp"
    };
}

public class IsoDownloadProgress
{
    public string Stage { get; set; } = string.Empty;
    public string StatusMessage { get; set; } = string.Empty;
    public long BytesDownloaded { get; set; }
    public long TotalBytes { get; set; }
    public double SpeedMbPerSec { get; set; }
    public double? EtaSeconds { get; set; }

    public double Percentage => TotalBytes > 0
        ? Math.Min(100.0, (BytesDownloaded * 100.0) / TotalBytes)
        : 0;
}

public enum LocalIsoStatus
{
    NotChecked,
    NotFound,
    PartialDownload,
    Exists
}

public class LocalIsoMatch
{
    public LocalIsoStatus Status { get; set; } = LocalIsoStatus.NotFound;
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public DateTime? LastModified { get; set; }

    public bool Exists => Status == LocalIsoStatus.Exists;
    public bool IsPartial => Status == LocalIsoStatus.PartialDownload;

    public double SizeGb => FileSizeBytes / (1024.0 * 1024.0 * 1024.0);
    public double SizeMb => FileSizeBytes / (1024.0 * 1024.0);

    public string SizeDisplay => FileSizeBytes >= 1024L * 1024 * 1024
        ? $"{SizeGb:F2} GB"
        : $"{SizeMb:F1} MB";
}

public class IsoDownloadResult
{
    public bool Success { get; set; }
    public bool AlreadyExisted { get; set; }
    public string SavedFilePath { get; set; } = string.Empty;
    public string ResolvedUrl { get; set; } = string.Empty;
    public string ActualSha256 { get; set; } = string.Empty;
    public string? ExpectedSha256 { get; set; }
    public bool? ChecksumVerified { get; set; }
    public string Message { get; set; } = string.Empty;
}
