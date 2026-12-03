using System.Text.Json.Serialization;

namespace OsUsbToolkit.Core.Models;

public enum SoftwareInstallMode
{
    Hybrid,
    OnlineOnly,
    OfflineOnly
}

public class SoftwareItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("wingetId")]
    public string WingetId { get; set; } = string.Empty;

    [JsonPropertyName("offlineRelativePath")]
    public string OfflineRelativePath { get; set; } = string.Empty;

    [JsonPropertyName("silentArgs")]
    public string SilentArgs { get; set; } = "/S";

    [JsonPropertyName("isDefaultSelected")]
    public bool IsDefaultSelected { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("detectDisplayNames")]
    public List<string> DetectDisplayNames { get; set; } = new();

    [JsonPropertyName("detectPaths")]
    public List<string> DetectPaths { get; set; } = new();
}

public class InstalledAppDetection
{
    public bool IsInstalled { get; set; }
    public string? DetectedVersion { get; set; }
    public string? MatchedBy { get; set; }
}

public class SoftwareInstallResult
{
    public SoftwareItem Item { get; set; } = new();
    public bool Success { get; set; }
    public string MethodUsed { get; set; } = string.Empty; // WinGet / Offline / Skipped
    public string Message { get; set; } = string.Empty;
}
