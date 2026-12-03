using System.Text.Json.Serialization;

namespace OsUsbToolkit.Core.Models;

public class VentoyConfig
{
    [JsonPropertyName("control")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Dictionary<string, string>>? Control { get; set; }

    [JsonPropertyName("menu_alias")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<VentoyMenuAlias>? MenuAlias { get; set; }

    [JsonPropertyName("auto_install")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<VentoyAutoInstallEntry>? AutoInstall { get; set; }

    [JsonPropertyName("injection")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<VentoyInjectionEntry>? Injection { get; set; }
}

public class VentoyMenuAlias
{
    [JsonPropertyName("image")]
    public string Image { get; set; } = string.Empty;

    [JsonPropertyName("alias")]
    public string Alias { get; set; } = string.Empty;
}

public class VentoyAutoInstallEntry
{
    [JsonPropertyName("image")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Image { get; set; }

    [JsonPropertyName("parent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Parent { get; set; }

    [JsonPropertyName("template")]
    public object Template { get; set; } = string.Empty; // string or List<string>

    [JsonPropertyName("autosel")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AutoSel { get; set; }
}

public class VentoyInjectionEntry
{
    [JsonPropertyName("image")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Image { get; set; }

    [JsonPropertyName("parent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Parent { get; set; }

    [JsonPropertyName("archive")]
    public string Archive { get; set; } = string.Empty;
}
