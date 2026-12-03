namespace OsUsbToolkit.Core.Models;

public class DriverDeviceInfo
{
    public string Name { get; set; } = string.Empty;
    public string DeviceClass { get; set; } = string.Empty;
    public string PnpDeviceId { get; set; } = string.Empty;
    public string Manufacturer { get; set; } = string.Empty;
    public uint ConfigManagerErrorCode { get; set; }
    public string Status { get; set; } = string.Empty;

    public bool HasProblem => ConfigManagerErrorCode != 0;

    public string ProblemDescription => ConfigManagerErrorCode switch
    {
        0 => "Hoạt động bình thường",
        1 => "Chưa cấu hình đúng (Code 1)",
        10 => "Thiết bị không thể khởi động (Code 10)",
        18 => "Cần cài lại driver (Code 18)",
        22 => "Thiết bị đang bị vô hiệu hóa (Code 22)",
        28 => "Thiếu driver (Code 28)",
        31 => "Thiết bị không hoạt động bình thường (Code 31)",
        43 => "Thiết bị báo lỗi phần cứng/driver (Code 43)",
        _ => $"Lỗi thiết bị (Code {ConfigManagerErrorCode})"
    };
}

public class DriverInstallSummary
{
    public bool InternetAvailable { get; set; }
    public int OfflineDriversInstalled { get; set; }
    public int WindowsUpdateDriversInstalled { get; set; }
    public bool SdioExecuted { get; set; }
    public bool RebootRequired { get; set; }
    public List<string> Logs { get; set; } = new();
}
