using System.Text.Json.Serialization;

namespace OsUsbToolkit.Core.Models;

public class OsProfile
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("family")]
    public string Family { get; set; } = "Windows"; // Windows or Linux

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("minCpuCores")]
    public int MinCpuCores { get; set; } = 2;

    [JsonPropertyName("minCpuMhz")]
    public int MinCpuMhz { get; set; } = 1000;

    [JsonPropertyName("requires64Bit")]
    public bool Requires64Bit { get; set; } = true;

    [JsonPropertyName("minRamGb")]
    public double MinRamGb { get; set; } = 4.0;

    [JsonPropertyName("recommendedRamGb")]
    public double RecommendedRamGb { get; set; } = 8.0;

    [JsonPropertyName("minStorageGb")]
    public double MinStorageGb { get; set; } = 32.0;

    [JsonPropertyName("preferSsd")]
    public bool PreferSsd { get; set; }

    [JsonPropertyName("requiresUefi")]
    public bool RequiresUefi { get; set; }

    [JsonPropertyName("requiresSecureBoot")]
    public bool RequiresSecureBoot { get; set; }

    [JsonPropertyName("minTpmVersion")]
    public string MinTpmVersion { get; set; } = "None"; // "None", "1.2", "2.0"

    [JsonPropertyName("allowsBypass")]
    public bool AllowsBypass { get; set; }

    [JsonPropertyName("priorityWeight")]
    public int PriorityWeight { get; set; } = 50;
}
